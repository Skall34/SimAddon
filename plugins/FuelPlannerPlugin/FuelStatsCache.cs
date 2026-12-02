using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FuelPlannerPlugin
{
    /// <summary>
    /// Copie locale des statistiques de consommation du site, pour l'interroger le moins possible
    /// (décision de JF, 02/12/2026) :
    /// - une seule requête rapporte tous les types d'avion ;
    /// - au plus une requête automatique par 24 h, déclenchée à l'ouverture de l'onglet ;
    /// - après un échec, pas de nouvel essai automatique avant une heure ;
    /// - le site injoignable ou une réponse invalide n'effacent jamais la copie existante ;
    /// - un type d'avion inconnu de la copie provoque un seul rafraîchissement par session ;
    /// - le bouton manuel est limité à une requête par minute.
    /// Fichier : %AppData%\SimAddon\fuel_stats.json (réponse du site + date + adresse d'origine).
    /// </summary>
    public sealed class FuelStatsCache
    {
        public const string FileName = "fuel_stats.json";
        public const string ApiPath = "/api/api_fuel_stats.php";
        public const string DefaultBaseUrl = "https://skywings.ovh";
        public static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);
        public static readonly TimeSpan RetryAfterFailure = TimeSpan.FromHours(1);
        public static readonly TimeSpan ManualMinInterval = TimeSpan.FromMinutes(1);
        /// <summary>Tolérance d'horloge : une date de téléchargement plus loin dans le futur rend la copie périmée.</summary>
        public static readonly TimeSpan ClockTolerance = TimeSpan.FromMinutes(5);
        /// <summary>Plafond des rafraîchissements « type d'avion inconnu » par session, quels que soient les libellés.</summary>
        public const int MaxUnknownRefreshPerSession = 3;

        private readonly string _folder;
        private readonly Func<string, CancellationToken, Task<string>> _download;
        private readonly Func<DateTime> _utcNow;
        private readonly HashSet<string> _forcedLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly object _lock = new object();
        private Task<bool> _inFlight;
        private bool _diskLoaded;
        private DateTime? _lastAttemptUtc;
        private bool _lastAttemptFailed;

        public string ApiUrl { get; }
        public FuelStats Stats { get; private set; }
        public DateTime? DownloadedAtUtc { get; private set; }
        /// <summary>Dernière erreur (réseau, réponse invalide, fichier illisible), ou null.</summary>
        public string LastError { get; private set; }
        /// <summary>Nombre de requêtes envoyées au site depuis le démarrage.</summary>
        public int RequestCount { get; private set; }
        public string FilePath => Path.Combine(_folder, FileName);

        /// <param name="folder">Dossier du fichier local.</param>
        /// <param name="baseUrl">Adresse du site (réglage de SimAddon).</param>
        /// <param name="download">Téléchargement (url -> texte) ; injectable pour les tests.</param>
        /// <param name="utcNow">Horloge ; injectable pour les tests.</param>
        public FuelStatsCache(string folder, string baseUrl,
                              Func<string, CancellationToken, Task<string>> download = null,
                              Func<DateTime> utcNow = null)
        {
            _folder = folder ?? throw new ArgumentNullException(nameof(folder));
            ApiUrl = BuildApiUrl(baseUrl);
            _download = download ?? FuelStatsHttp.DownloadAsync;
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        public static string BuildApiUrl(string baseUrl)
        {
            string b = (baseUrl ?? "").Trim().TrimEnd('/');
            if (b.Length == 0) b = DefaultBaseUrl;
            return b + ApiPath;
        }

        /// <summary>Dossier par défaut : %AppData%\SimAddon (comme aeroports.json et le carnet de vols local).</summary>
        public static string DefaultFolder()
        {
            string appName = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name ?? "SimAddon";
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), appName);
        }

        public bool IsStale
        {
            get
            {
                if (Stats == null || DownloadedAtUtc == null) return true;
                DateTime now = _utcNow();
                if (DownloadedAtUtc.Value > now + ClockTolerance) return true;
                return now - DownloadedAtUtc.Value >= MaxAge;
            }
        }

        /// <summary>
        /// Charge le fichier local. Ignore (sans planter) un fichier absent, abîmé,
        /// ou venant d'une autre adresse de site. Renvoie vrai si des données ont été chargées.
        /// </summary>
        public bool LoadFromDisk()
        {
            _diskLoaded = true;
            try
            {
                if (!File.Exists(FilePath)) return false;
                using var doc = JsonDocument.Parse(File.ReadAllText(FilePath, Encoding.UTF8));
                var root = doc.RootElement;
                if (!root.TryGetProperty("source_url", out var src) || src.GetString() != ApiUrl) return false;
                if (!root.TryGetProperty("downloaded_at_utc", out var dl)
                    || !DateTime.TryParse(dl.GetString(), null, System.Globalization.DateTimeStyles.RoundtripKind, out var when))
                    return false;
                if (!root.TryGetProperty("payload", out var payload)) return false;
                var stats = FuelStats.FromElement(payload);
                Stats = stats;
                DownloadedAtUtc = when.ToUniversalTime();
                return true;
            }
            catch (Exception ex)
            {
                LastError = "Local fuel data unreadable: " + ex.Message;
                return false;
            }
        }

        /// <summary>
        /// À l'ouverture de l'onglet : charge le fichier local, et ne demande au site
        /// que si la copie manque ou a 24 h. Renvoie vrai si une requête a abouti.
        /// </summary>
        public Task<bool> EnsureFreshAsync(CancellationToken ct = default)
        {
            if (!_diskLoaded) LoadFromDisk();
            if (!IsStale) return Task.FromResult(false);
            if (_lastAttemptFailed && _lastAttemptUtc.HasValue && _utcNow() - _lastAttemptUtc.Value < RetryAfterFailure)
                return Task.FromResult(false);
            return DownloadAsync(ct);
        }

        /// <summary>Bouton « Update » : au plus une requête par minute.</summary>
        public Task<bool> RefreshManualAsync(CancellationToken ct = default)
        {
            if (!_diskLoaded) LoadFromDisk();
            if (_lastAttemptUtc.HasValue && _utcNow() - _lastAttemptUtc.Value < ManualMinInterval)
                return Task.FromResult(false);
            return DownloadAsync(ct);
        }

        /// <summary>
        /// Type d'avion absent de la copie (nouvel avion sur le site) : un seul rafraîchissement
        /// par libellé et par session. Rien pour un libellé vide ou "unknown".
        /// </summary>
        public Task<bool> RefreshForUnknownLabelAsync(string label, CancellationToken ct = default)
        {
            if (!_diskLoaded) LoadFromDisk();
            string key = FuelStats.Normalize(label);
            if (key.Length == 0 || key.Equals("unknown", StringComparison.OrdinalIgnoreCase)) return Task.FromResult(false);
            if (Stats?.FindByLabel(key) != null) return Task.FromResult(false);
            if (_forcedLabels.Count >= MaxUnknownRefreshPerSession) return Task.FromResult(false);
            if (!_forcedLabels.Add(key)) return Task.FromResult(false);
            // une requête vient d'aboutir : ses données ne contiennent pas ce type, inutile de redemander
            if (!_lastAttemptFailed && _lastAttemptUtc.HasValue && _utcNow() - _lastAttemptUtc.Value < ManualMinInterval)
                return Task.FromResult(false);
            return DownloadAsync(ct);
        }

        /// <summary>Une seule requête à la fois : un second appel pendant le téléchargement attend le même.</summary>
        private Task<bool> DownloadAsync(CancellationToken ct)
        {
            lock (_lock)
            {
                if (_inFlight != null && !_inFlight.IsCompleted) return _inFlight;
                _inFlight = DoDownloadAsync(ct);
                return _inFlight;
            }
        }

        private async Task<bool> DoDownloadAsync(CancellationToken ct)
        {
            DateTime now = _utcNow();
            _lastAttemptUtc = now;
            RequestCount++;
            FuelStats stats;
            string json;
            try
            {
                json = await _download(ApiUrl, ct).ConfigureAwait(true);
                stats = FuelStats.Parse(json);
            }
            catch (Exception ex)
            {
                // copie existante conservée, quel que soit son âge
                _lastAttemptFailed = true;
                LastError = ex.Message;
                return false;
            }

            _lastAttemptFailed = false;
            Stats = stats;
            DownloadedAtUtc = now;
            LastError = null;
            try
            {
                WriteFile(json, now);
            }
            catch (Exception ex)
            {
                LastError = "Fuel data could not be saved locally: " + ex.Message;
            }
            return true;
        }

        /// <summary>Écriture atomique : fichier temporaire, puis remplacement.</summary>
        private void WriteFile(string payloadJson, DateTime downloadedUtc)
        {
            Directory.CreateDirectory(_folder);
            string tmp = FilePath + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var w = new Utf8JsonWriter(fs, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                w.WriteString("source_url", ApiUrl);
                w.WriteString("downloaded_at_utc", downloadedUtc.ToString("o"));
                w.WritePropertyName("payload");
                w.WriteRawValue(payloadJson);
                w.WriteEndObject();
            }
            File.Move(tmp, FilePath, true);
        }
    }

    /// <summary>Téléchargement HTTP réel : un seul client, délai court, taille limitée.</summary>
    public static class FuelStatsHttp
    {
        private static readonly HttpClient Client = CreateClient();

        private static HttpClient CreateClient()
        {
            var c = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(10),
                MaxResponseContentBufferSize = 2 * 1024 * 1024,
            };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("SimAddon-FuelPlanner/1.0");
            c.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            return c;
        }

        public static async Task<string> DownloadAsync(string url, CancellationToken ct)
        {
            using var resp = await Client.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                throw new HttpRequestException("Site answered HTTP " + (int)resp.StatusCode + ".");
            return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
    }
}
