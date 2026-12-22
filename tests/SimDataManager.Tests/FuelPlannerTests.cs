// Tests de l'onglet Fuel (FuelPlannerPlugin) et des infobulles des boutons de la fenêtre.
// Valeurs de référence produites par skywings-fuel-planner (Python, 02/12/2026) puis figées ici :
// la CI n'a pas Python, et l'onglet doit donner le même chiffre que l'outil autonome.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using FuelPlannerPlugin;
using SimAddonPlugin;

static class FuelPlannerTests
{
    static Action<bool, string> Check;

    // Échantillon du fuel-planner (data/sample_fuel_stats.json) : format de l'API, ancien nom "prix_litre".
    internal const string SampleJson = @"{
  ""generated_at"": ""2026-02-10T12:00:00+01:00"",
  ""units"": {""fuel"": ""kg"", ""distance"": ""NM""},
  ""prix_litre"": 0.88,
  ""fleet_types"": [
    {""id"": 1, ""label"": ""Cessna 172 SP"", ""type"": ""Monomoteur"", ""nb_appareils"": 4,
     ""nb_vols"": 812, ""total_nm"": 96540.2, ""total_fuel_kg"": 18450.8, ""total_hours"": 620.5,
     ""conso_kg_per_nm"": 0.1911, ""conso_kg_per_h"": 29.75},
    {""id"": 2, ""label"": ""PA-28 Warrior"", ""type"": ""Monomoteur"", ""nb_appareils"": 2,
     ""nb_vols"": 340, ""total_nm"": 41200.0, ""total_fuel_kg"": 8650.0, ""total_hours"": 301.2,
     ""conso_kg_per_nm"": 0.2099, ""conso_kg_per_h"": 28.71},
    {""id"": 5, ""label"": ""DC-3"", ""type"": ""Bimoteur"", ""nb_appareils"": 2,
     ""nb_vols"": 96, ""total_nm"": 28800.5, ""total_fuel_kg"": 17280.3, ""total_hours"": 172.4,
     ""conso_kg_per_nm"": 0.6, ""conso_kg_per_h"": 100.23},
    {""id"": 9, ""label"": ""A320neo"", ""type"": ""Liner"", ""nb_appareils"": 3,
     ""nb_vols"": 210, ""total_nm"": 189500.0, ""total_fuel_kg"": 945000.0, ""total_hours"": 420.0,
     ""conso_kg_per_nm"": 4.9868, ""conso_kg_per_h"": 2250.0},
    {""id"": 12, ""label"": ""Planeur ASK21"", ""type"": ""Monomoteur"", ""nb_appareils"": 1,
     ""nb_vols"": 0, ""total_nm"": 0.0, ""total_fuel_kg"": 0.0, ""total_hours"": 0.0,
     ""conso_kg_per_nm"": null, ""conso_kg_per_h"": null}
  ],
  ""global"": {
    ""nb_vols"": 1458, ""total_nm"": 355040.7, ""total_fuel_kg"": 989381.1, ""total_hours"": 1514.1,
    ""conso_kg_per_nm"": 2.7867, ""conso_kg_per_h"": 653.52
  }
}";

    // Format exact de la prod depuis le 28/11/2026 (fuel_stats_build_response) : prix_kg ET prix_litre.
    const string ProdJson = @"{""generated_at"":""2026-12-02T10:00:00+01:00"",""units"":{""fuel"":""kg"",""distance"":""NM""},""prix_kg"":0.95,""prix_litre"":0.95,""fleet_types"":[{""id"":3,""label"":""H125"",""type"":""Helico"",""nb_appareils"":1,""nb_vols"":4,""total_nm"":320.5,""total_fuel_kg"":410.2,""total_hours"":2.9,""conso_kg_per_nm"":1.2799,""conso_kg_per_h"":141.45},{""id"":4,""label"":""Cessna 172"",""type"":""Monomoteur"",""nb_appareils"":2,""nb_vols"":0,""total_nm"":0,""total_fuel_kg"":0,""total_hours"":0,""conso_kg_per_nm"":null,""conso_kg_per_h"":null}],""global"":{""nb_vols"":4,""total_fuel_kg"":410.2,""total_nm"":320.5,""total_hours"":2.9,""conso_kg_per_nm"":1.2799,""conso_kg_per_h"":141.45}}";

    static bool Near(double a, double b, double eps = 1e-6) => Math.Abs(a - b) <= eps;

    static bool Throws<T>(Action a) where T : Exception
    {
        try { a(); return false; }
        catch (T) { return true; }
        catch { return false; }
    }

    public static void Run(Action<bool, string> check)
    {
        Check = check;
        CalcTests();
        UnitsTests();
        ParseTests();
        CacheTests();
        StateTests();
        RunInSta(CtrlTests);
        InstallationTests();
        BoutonsFenetreTests();
    }

    // ---------------------------------------------------------------- calcul (parité Python)
    static void CalcTests()
    {
        Console.WriteLine("== 16. Fuel : calculs identiques au fuel-planner Python ==");
        Check(Near(FuelCalc.HaversineNm(0, 0, 0, 1), 60.04, 0.005), "1 degré de longitude à l'équateur ≈ 60,04 NM");
        Check(FuelCalc.HaversineNm(45, 4, 45, 4) == 0.0, "même point : 0 NM");
        Check(Near(FuelCalc.HaversineNm(49.0097, 2.5479, 43.4393, 5.2214), 352.3439903271743, 1e-9), "LFPG-LFML = valeur Python (352,344 NM)");
        Check(Near(FuelCalc.HaversineNm(49.0097, 2.5479, 40.6398, -73.7789), 3149.9106574697753, 1e-9), "LFPG-KJFK = valeur Python (3149,91 NM)");
        Check(Near(FuelCalc.HaversineNm(43.4393, 5.2214, 49.0097, 2.5479), FuelCalc.HaversineNm(49.0097, 2.5479, 43.4393, 5.2214), 1e-9), "distance symétrique");
        Check(Near(FuelCalc.HaversineNm(0, 0, 0, 180), Math.PI * FuelCalc.EarthRadiusNm, 0.1), "antipodes : demi-tour de la Terre, pas de NaN");

        var r = FuelCalc.FuelNeeded(100, 0.2, 30, 30);
        Check(r.TripKg == 20.0 && r.ReserveKg == 15.0 && r.TotalKg == 35.0 && r.TotalKgCeil == 35, "100 NM x 0,2 + 30 min x 30 kg/h = 20 + 15 = 35 kg");
        r = FuelCalc.FuelNeeded(100, 0.202, 30, 30);
        Check(r.TotalKg == 35.2 && r.TotalKgCeil == 36, "le total à embarquer est arrondi au kg supérieur (35,2 -> 36)");
        r = FuelCalc.FuelNeeded(100, 0.2, null, 30);
        Check(r.ReserveKg == 0.0 && r.TotalKg == 20.0, "sans conso horaire : réserve 0");
        r = FuelCalc.FuelNeeded(100, 0.2, double.NaN, 30);
        Check(r.ReserveKg == 0.0 && r.ConsoKgPerH == null, "conso horaire NaN : réserve 0, pas de NaN affiché");
        r = FuelCalc.FuelNeeded(50, 0.2, 30, 0);
        Check(r.ReserveKg == 0.0 && r.TotalKg == 10.0, "réserve 0 min acceptée");

        foreach (double d in new[] { 0.0, -5.0, double.NaN, double.PositiveInfinity })
            Check(Throws<ArgumentException>(() => FuelCalc.FuelNeeded(d, 0.2, 30, 30)), "distance invalide refusée : " + d);
        foreach (double? c in new double?[] { null, 0.0, -1.0, double.NaN, double.PositiveInfinity })
            Check(Throws<ArgumentException>(() => FuelCalc.FuelNeeded(100, c, 30, 30)), "conso invalide refusée : " + (c?.ToString() ?? "null"));
        foreach (double m in new[] { -1.0, double.NaN, double.NegativeInfinity })
            Check(Throws<ArgumentException>(() => FuelCalc.FuelNeeded(100, 0.2, 30, m)), "réserve invalide refusée : " + m);

        var stats = FuelStats.Parse(SampleJson);
        var c172 = stats.FindByLabel("Cessna 172 SP");
        var own = FuelCalc.SelectConso(stats, c172);
        Check(own != null && own.KgPerNm == 0.1911 && own.KgPerH == 29.75 && !own.GlobalFallback && own.NbVols == 812, "conso propre du type d'avion");
        var glider = FuelCalc.SelectConso(stats, stats.FindByLabel("Planeur ASK21"));
        Check(glider != null && glider.GlobalFallback && glider.KgPerNm == 2.7867 && glider.NbVols == 1458, "type sans vols : moyenne de la flotte");
        var none = FuelCalc.SelectConso(stats, null);
        Check(none != null && none.GlobalFallback, "type inconnu (null) : moyenne de la flotte");
        Check(FuelCalc.SelectConso(new FuelStats(), null) == null, "ni type ni moyenne : null (pas d'exception)");
        Check(FuelCalc.SelectConso(null, null) == null, "pas de données du tout : null");

        Check(FuelCalc.EstimatedCost(FuelCalc.FuelNeeded(123.4, 0.1911, 29.75, 30), 0.88) == 33.88, "coût = kg x prix du kg (valeur Python 33,88)");
        // arrondi Python (round) : demi au pair sur la valeur exacte du double ; valeurs de référence données par Python
        Check(FuelCalc.PyRound(26.05, 1) == 26.1, "PyRound(26,05 ; 1) = 26,1 comme Python (Math.Round donne 26,0)");
        Check(FuelCalc.PyRound(2.675, 2) == 2.67, "PyRound(2,675 ; 2) = 2,67 comme Python (2,675 vaut 2,67499... en binaire)");
        Check(FuelCalc.PyRound(0.125, 2) == 0.12 && FuelCalc.PyRound(0.375, 2) == 0.38, "demi exact : au pair (0,125 -> 0,12 ; 0,375 -> 0,38)");
        Check(FuelCalc.PyRound(2.5, 0) == 2.0 && FuelCalc.PyRound(3.5, 0) == 4.0 && FuelCalc.PyRound(-2.5, 0) == -2.0, "unités : 2,5 -> 2 ; 3,5 -> 4 ; -2,5 -> -2");
        Check(FuelCalc.PyRound(1e-320, 2) == 0.0 && FuelCalc.PyRound(1.7e308, 2) == 1.7e308 && double.IsNaN(FuelCalc.PyRound(double.NaN, 1)), "valeurs extrêmes (sous-normal, très grand, NaN) : pas d'exception");
        Check(FuelCalc.PyRound(4677.625, 2) == 4677.62 && FuelCalc.PyRound(3060.895, 2) == 3060.89, "cas du testeur : 4677,625 -> 4677,62 ; 3060,895 -> 3060,89 (Python)");
        var r26 = FuelCalc.FuelNeeded(20, 1.3025, null, 0);
        Check(r26.TotalKg == 26.1 && FuelCalc.EstimatedCost(r26, 1.0) == 26.1, "20 NM x 1,3025 = 26,05 kg -> 26,1 kg comme Python");
        Check(FuelCalc.EstimatedCost(r, null) == null && FuelCalc.EstimatedCost(r, 0) == null && FuelCalc.EstimatedCost(r, double.NaN) == null, "sans prix : pas de coût");
    }

    // ---------------------------------------------------------------- unités
    static void UnitsTests()
    {
        Console.WriteLine("== 17. Fuel : unités (calcul en kg, conversion à l'affichage) ==");
        Check(FuelUnits.ConvertFromKg(42.5, FuelUnits.Kg) == 42.5, "kg : inchangé");
        Check(FuelUnits.ConvertFromKg(42.5, FuelUnits.Kg, 0.5) == 42.5, "kg : la densité ne compte pas");
        Check(Near(FuelUnits.ConvertFromKg(1, FuelUnits.Lbs), 2.2046226218, 1e-9), "1 kg = 2,2046 lbs");
        Check(Near(FuelUnits.ConvertFromKg(0.45359237, FuelUnits.Lbs), 1.0, 1e-12), "0,45359237 kg = 1 lb exactement");
        Check(Near(FuelUnits.ConvertFromKg(42.5, FuelUnits.Lbs, -3), 42.5 * FuelUnits.LbsPerKg), "lbs : la densité ne compte pas (masse)");
        Check(Near(FuelUnits.ConvertFromKg(72, FuelUnits.Liters, 0.72), 100.0), "72 kg d'Avgas = 100 L");
        Check(Near(FuelUnits.ConvertFromKg(80, FuelUnits.Liters, 0.80), 100.0), "80 kg de Jet A1 = 100 L");
        Check(Near(FuelUnits.ConvertFromKg(FuelUnits.LitersPerGalUs, FuelUnits.GalUs, 1.0), 1.0, 1e-12), "gallon US");
        Check(Near(FuelUnits.ConvertFromKg(FuelUnits.LitersPerGalImp, FuelUnits.GalImp, 1.0), 1.0, 1e-12), "gallon impérial");
        Check(Throws<ArgumentException>(() => FuelUnits.ConvertFromKg(1, "tonnes")), "unité inconnue refusée");
        Check(Throws<ArgumentException>(() => FuelUnits.ConvertFromKg(1, null)), "unité null refusée");
        foreach (double d in new[] { 0.0, -0.8, double.NaN })
            Check(Throws<ArgumentException>(() => FuelUnits.ConvertFromKg(1, FuelUnits.Liters, d)), "densité invalide refusée pour les litres : " + d);
        Check(FuelUnits.Suffix(FuelUnits.GalUs) == "gal US" && FuelUnits.Suffix(FuelUnits.Lbs) == "lbs" && FuelUnits.Suffix(FuelUnits.Kg) == "kg", "suffixes affichés");
        Check(FuelUnits.All.Count == 5 && FuelUnits.All.Select(u => u.Code).Distinct().Count() == 5, "5 unités, sans doublon");
        Check(FuelUnits.NeedsDensity(FuelUnits.Liters) && !FuelUnits.NeedsDensity(FuelUnits.Kg) && !FuelUnits.NeedsDensity(FuelUnits.Lbs), "densité utile seulement pour les volumes");
        foreach (var cat in new[] { "Liner", "LINER", " jet ", "Helico", "hélico", "Turboprop" })
            Check(FuelUnits.DefaultDensity(cat) == FuelUnits.JetA1DensityKgPerL, "turbine (Jet A1 0,80) : '" + cat + "'");
        foreach (var cat in new[] { "Monomoteur", "Bimoteur", "", null, "Planeur" })
            Check(FuelUnits.DefaultDensity(cat) == FuelUnits.AvgasDensityKgPerL, "pistons (Avgas 0,72) : '" + (cat ?? "null") + "'");
    }

    // ---------------------------------------------------------------- lecture de la réponse du site
    static void ParseTests()
    {
        Console.WriteLine("== 18. Fuel : lecture de la réponse de api_fuel_stats.php ==");
        var s = FuelStats.Parse(SampleJson);
        Check(s.FleetTypes.Count == 5, "5 types d'avion lus");
        Check(s.PrixKg == 0.88, "ancien nom 'prix_litre' accepté comme prix du kg");
        Check(s.Global != null && s.Global.ConsoKgPerNm == 2.7867 && s.Global.NbVols == 1458, "moyenne globale lue");
        Check(s.FindByLabel("Planeur ASK21").ConsoKgPerNm == null, "conso null reste null");
        Check(s.FindByLabel("A320neo").Category == "Liner" && s.FindByLabel("A320neo").DefaultDensity == 0.80, "catégorie et densité par défaut");

        var p = FuelStats.Parse(ProdJson);
        Check(p.PrixKg == 0.95 && p.FleetTypes.Count == 2 && p.FindByLabel("H125").ConsoKgPerH == 141.45, "format actuel de la prod (prix_kg et prix_litre) lu");
        Check(FuelStats.Parse(ProdJson.Replace("\"prix_kg\":0.95", "\"prix_kg\":1.10")).PrixKg == 1.10, "prix_kg prioritaire sur l'ancien prix_litre");

        Check(s.FindByLabel("  a320NEO ") != null, "libellé retrouvé sans tenir compte de la casse ni des espaces");
        Check(s.FindByLabel("A320") == null, "pas de correspondance partielle (A320 ≠ A320neo)");
        Check(s.FindByLabel(null) == null && s.FindByLabel("") == null && s.FindByLabel("   ") == null, "libellé vide : rien");

        Check(Throws<FuelStatsException>(() => FuelStats.Parse(SampleJson.Replace("\"fuel\": \"kg\"", "\"fuel\": \"L\""))), "API encore en litres : refusée");
        Check(Throws<FuelStatsException>(() => FuelStats.Parse(SampleJson.Replace("\"units\": {\"fuel\": \"kg\", \"distance\": \"NM\"},", ""))), "unité absente : refusée");
        Check(Throws<FuelStatsException>(() => FuelStats.Parse("{\"error\":\"Erreur lors du calcul des statistiques carburant.\"}")), "réponse d'erreur du site (HTTP 500) : refusée");
        Check(Throws<FuelStatsException>(() => FuelStats.Parse(SampleJson.Substring(0, SampleJson.Length / 2))), "JSON tronqué : refusé");
        Check(Throws<FuelStatsException>(() => FuelStats.Parse("<html>502 Bad Gateway</html>")), "page HTML d'erreur : refusée");
        Check(Throws<FuelStatsException>(() => FuelStats.Parse("")) && Throws<FuelStatsException>(() => FuelStats.Parse(null)), "réponse vide : refusée");
        Check(Throws<FuelStatsException>(() => FuelStats.Parse("{\"units\":{\"fuel\":\"kg\"}}")), "fleet_types absent : refusé");
        Check(Throws<FuelStatsException>(() => FuelStats.Parse("[1,2,3]")), "tableau au lieu d'objet : refusé");

        var odd = FuelStats.Parse("{\"units\":{\"fuel\":\"kg\"},\"fleet_types\":[{\"id\":\"7\",\"label\":\"\",\"type\":null,\"nb_vols\":\"3\",\"conso_kg_per_nm\":\"0.25\",\"conso_kg_per_h\":\"NaN\"},{\"label\":\"sans id\"},42],\"global\":null}");
        var f7 = odd.FleetTypes.SingleOrDefault();
        Check(f7 != null && f7.Id == 7 && f7.Label == "Fleet #7" && f7.NbVols == 3 && f7.ConsoKgPerNm == 0.25, "nombres en texte acceptés, libellé vide remplacé, entrées sans id ignorées");
        Check(f7 != null && f7.ConsoKgPerH == null, "\"NaN\" en texte : traité comme inconnu");
        Check(odd.Global == null && odd.PrixKg == null, "global et prix absents : null, pas d'exception");
        var huge = FuelStats.Parse("{\"units\":{\"fuel\":\"kg\"},\"fleet_types\":[{\"id\":1,\"label\":\"X\",\"nb_vols\":5,\"conso_kg_per_nm\":1e300,\"conso_kg_per_h\":-3}],\"global\":{\"nb_vols\":5,\"conso_kg_per_nm\":0.3,\"conso_kg_per_h\":200000}}");
        Check(huge.FleetTypes[0].ConsoKgPerNm == null && huge.FleetTypes[0].ConsoKgPerH == null && huge.Global.ConsoKgPerH == null && huge.Global.ConsoKgPerNm == 0.3,
              "consommations absurdes (1e300, négative, 200 000 kg/h) : ignorées");
        var hs = new FuelPlannerState(); hs.SetAircraft("X", huge); hs.SetManualDistance(100);
        var hr = hs.Compute(huge);
        Check(hr.Ok && hr.Choice.GlobalFallback && hr.TotalCeil == 30, "consommation absurde : moyenne de la flotte, pas de total négatif");
        string longErr = new string('x', 10000);
        try { FuelStats.Parse("{\"error\":\"" + longErr + "\"}"); Check(false, "erreur longue refusée"); }
        catch (FuelStatsException ex) { Check(ex.Message.Length < FuelStats.MaxErrorLength + 60, "message d'erreur du site tronqué (" + ex.Message.Length + " caractères)"); }
    }

    // ---------------------------------------------------------------- copie locale
    sealed class FakeSite
    {
        public int Calls;
        public string Body = SampleJson;
        public Exception Error;
        public string LastUrl;
        public Task<string> Download(string url, CancellationToken ct)
        {
            Calls++;
            LastUrl = url;
            if (Error != null) return Task.FromException<string>(Error);
            return Task.FromResult(Body);
        }
    }

    sealed class FakeClock
    {
        public DateTime Now = new DateTime(2026, 12, 2, 18, 0, 0, DateTimeKind.Utc);
        public DateTime Get() => Now;
    }

    static string NewTempDir()
    {
        string d = Path.Combine(Path.GetTempPath(), "simaddon-fuel-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    static T Wait<T>(Task<T> t) => t.GetAwaiter().GetResult();

    static void CacheTests()
    {
        Console.WriteLine("== 19. Fuel : copie locale (peu d'échanges avec le site) ==");
        Check(FuelStatsCache.BuildApiUrl("https://skywings.ovh/") == "https://skywings.ovh/api/api_fuel_stats.php", "adresse du site avec '/' final : pas de double '/'");
        Check(FuelStatsCache.BuildApiUrl(" http://localhost:8080 ") == "http://localhost:8080/api/api_fuel_stats.php", "adresse locale de test respectée");
        Check(FuelStatsCache.BuildApiUrl(null) == "https://skywings.ovh/api/api_fuel_stats.php" && FuelStatsCache.BuildApiUrl("") == "https://skywings.ovh/api/api_fuel_stats.php", "adresse vide : site de prod par défaut");

        string dir = NewTempDir();
        try
        {
            var site = new FakeSite();
            var clock = new FakeClock();
            var cache = new FuelStatsCache(dir, "https://skywings.ovh/", site.Download, clock.Get);
            Check(site.Calls == 0 && cache.RequestCount == 0, "créer la copie n'appelle pas le site");
            Check(!cache.LoadFromDisk() && site.Calls == 0, "pas de fichier : rien chargé, aucune requête");

            Check(Wait(cache.EnsureFreshAsync()) && site.Calls == 1, "première ouverture : une requête");
            Check(site.LastUrl == "https://skywings.ovh/api/api_fuel_stats.php", "requête sur la bonne adresse");
            Check(File.Exists(cache.FilePath) && cache.Stats != null && cache.Stats.FleetTypes.Count == 5, "fichier local écrit, données disponibles");
            Check(!File.Exists(cache.FilePath + ".tmp"), "pas de fichier temporaire laissé");
            Check(!Wait(cache.EnsureFreshAsync()) && site.Calls == 1, "réouverture immédiate : aucune requête");

            clock.Now = clock.Now.AddHours(23).AddMinutes(59);
            var cache2 = new FuelStatsCache(dir, "https://skywings.ovh", site.Download, clock.Get);
            Check(!Wait(cache2.EnsureFreshAsync()) && site.Calls == 1 && cache2.Stats?.FleetTypes.Count == 5, "redémarrage de SimAddon 23 h 59 plus tard : fichier relu, aucune requête");

            clock.Now = clock.Now.AddMinutes(1);
            Check(Wait(cache2.EnsureFreshAsync()) && site.Calls == 2, "24 h après : une nouvelle requête");

            // site en panne : la copie reste, le fichier n'est pas touché
            byte[] before = File.ReadAllBytes(cache2.FilePath);
            clock.Now = clock.Now.AddHours(30);
            site.Error = new System.Net.Http.HttpRequestException("site down");
            Check(!Wait(cache2.EnsureFreshAsync()) && site.Calls == 3, "copie périmée + site en panne : une tentative");
            Check(cache2.Stats != null && cache2.Stats.FleetTypes.Count == 5 && cache2.IsStale, "site en panne : l'ancienne copie reste utilisable");
            Check(cache2.LastError != null && cache2.LastError.Contains("site down"), "l'erreur est gardée pour l'affichage");
            Check(File.ReadAllBytes(cache2.FilePath).SequenceEqual(before), "site en panne : fichier local intact");

            clock.Now = clock.Now.AddMinutes(59);
            Check(!Wait(cache2.EnsureFreshAsync()) && site.Calls == 3, "après un échec : pas de nouvel essai automatique avant une heure");
            clock.Now = clock.Now.AddMinutes(2);
            Check(Wait(cache2.EnsureFreshAsync()) == false && site.Calls == 4, "une heure après l'échec : un nouvel essai");

            // réponses invalides : jamais d'écrasement
            foreach (var bad in new[] {
                SampleJson.Replace("\"fuel\": \"kg\"", "\"fuel\": \"L\""),
                SampleJson.Substring(0, 200),
                "{\"error\":\"Erreur lors du calcul des statistiques carburant.\"}",
                "<html>maintenance</html>",
                "" })
            {
                site.Error = null;
                site.Body = bad;
                clock.Now = clock.Now.AddHours(2);
                int callsBefore = site.Calls;
                bool ok = Wait(cache2.EnsureFreshAsync());
                Check(!ok && site.Calls == callsBefore + 1 && File.ReadAllBytes(cache2.FilePath).SequenceEqual(before)
                      && cache2.Stats?.FleetTypes.Count == 5,
                      "réponse invalide (" + Regex.Replace(bad.Length > 25 ? bad.Substring(0, 25) + "..." : bad, @"\s+", " ") + ") : copie et fichier intacts");
            }

            // la bonne réponse revient : le fichier est remplacé
            site.Body = ProdJson;
            clock.Now = clock.Now.AddHours(2);
            Check(Wait(cache2.EnsureFreshAsync()) && cache2.Stats.FindByLabel("H125") != null && cache2.LastError == null, "réponse valide : copie remplacée, erreur effacée");
            var cache3 = new FuelStatsCache(dir, "https://skywings.ovh", site.Download, clock.Get);
            Check(cache3.LoadFromDisk() && cache3.Stats.FindByLabel("H125") != null && cache3.Stats.PrixKg == 0.95, "le fichier relu contient la nouvelle réponse");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }

        // fichier abîmé, autre site, horloge reculée
        dir = NewTempDir();
        try
        {
            var site = new FakeSite();
            var clock = new FakeClock();
            File.WriteAllText(Path.Combine(dir, FuelStatsCache.FileName), "{ ceci n'est pas du json");
            var c = new FuelStatsCache(dir, "https://skywings.ovh", site.Download, clock.Get);
            Check(!c.LoadFromDisk() && c.Stats == null, "fichier local abîmé : ignoré, pas de plantage");
            Check(Wait(c.EnsureFreshAsync()) && site.Calls == 1 && new FuelStatsCache(dir, "https://skywings.ovh", site.Download, clock.Get).LoadFromDisk(), "fichier abîmé : retéléchargé et réécrit");

            var other = new FuelStatsCache(dir, "http://localhost:8080", site.Download, clock.Get);
            Check(!other.LoadFromDisk(), "fichier d'un autre site (prod vs local) : pas mélangé");
            Check(Wait(other.EnsureFreshAsync()) && site.Calls == 2 && site.LastUrl.StartsWith("http://localhost:8080/"), "autre site : requête sur cet autre site");

            var back = new FakeClock { Now = clock.Now.AddDays(-2) };
            var c2 = new FuelStatsCache(dir, "http://localhost:8080", site.Download, back.Get);
            Check(c2.LoadFromDisk() && c2.IsStale, "date du fichier dans le futur (horloge reculée) : copie considérée périmée");

            File.WriteAllText(Path.Combine(dir, FuelStatsCache.FileName), "{\"source_url\":\"http://localhost:8080/api/api_fuel_stats.php\",\"downloaded_at_utc\":\"pas une date\",\"payload\":{}}");
            Check(!new FuelStatsCache(dir, "http://localhost:8080", site.Download, clock.Get).LoadFromDisk(), "date illisible dans le fichier : ignoré");
            File.WriteAllText(Path.Combine(dir, FuelStatsCache.FileName), "{\"source_url\":\"http://localhost:8080/api/api_fuel_stats.php\",\"downloaded_at_utc\":\"2026-12-02T18:00:00.0000000Z\",\"payload\":{\"units\":{\"fuel\":\"L\"},\"fleet_types\":[]}}");
            Check(!new FuelStatsCache(dir, "http://localhost:8080", site.Download, clock.Get).LoadFromDisk(), "fichier avec des litres (ancienne API) : ignoré");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }

        // bouton manuel et type d'avion inconnu
        dir = NewTempDir();
        try
        {
            var site = new FakeSite();
            var clock = new FakeClock();
            var c = new FuelStatsCache(dir, "https://skywings.ovh", site.Download, clock.Get);
            Wait(c.EnsureFreshAsync());
            Check(!Wait(c.RefreshManualAsync()) && site.Calls == 1, "bouton Update juste après une requête : refusé (1 par minute)");
            clock.Now = clock.Now.AddSeconds(61);
            Check(Wait(c.RefreshManualAsync()) && site.Calls == 2, "bouton Update une minute après : une requête");
            Check(!Wait(c.RefreshManualAsync()) && site.Calls == 2, "double clic : une seule requête");

            Check(!Wait(c.RefreshForUnknownLabelAsync("Beech 18")) && site.Calls == 2, "type inconnu juste après une requête réussie : inutile de redemander");
            clock.Now = clock.Now.AddMinutes(5);
            Check(!Wait(c.RefreshForUnknownLabelAsync("Beech 18")) && site.Calls == 2, "même type inconnu ensuite : déjà traité, aucune requête");
            Check(!Wait(c.RefreshForUnknownLabelAsync(" BEECH 18 ")) && site.Calls == 2, "même type (casse et espaces différents) : aucune requête");
            Check(!Wait(c.RefreshForUnknownLabelAsync("A320neo")) && site.Calls == 2, "type connu : aucune requête");
            Check(!Wait(c.RefreshForUnknownLabelAsync("unknown")) && !Wait(c.RefreshForUnknownLabelAsync("")) && !Wait(c.RefreshForUnknownLabelAsync(null)) && site.Calls == 2, "libellé vide ou 'unknown' : aucune requête");
            Wait(c.RefreshForUnknownLabelAsync("Twin Otter"));
            Check(site.Calls == 3, "nouveau type inconnu : une requête");
            Check(!Wait(c.RefreshForUnknownLabelAsync("Twin Otter")) && site.Calls == 3, "le même nouveau type : une seule fois par session");
            clock.Now = clock.Now.AddMinutes(5);
            Wait(c.RefreshForUnknownLabelAsync("Caravan"));
            clock.Now = clock.Now.AddMinutes(5);
            Wait(c.RefreshForUnknownLabelAsync("Dash 8"));
            clock.Now = clock.Now.AddMinutes(5);
            Wait(c.RefreshForUnknownLabelAsync("Baron"));
            Check(site.Calls <= 2 + FuelStatsCache.MaxUnknownRefreshPerSession, "plafond de " + FuelStatsCache.MaxUnknownRefreshPerSession + " rafraîchissements « type inconnu » par session (requêtes : " + site.Calls + ")");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }

        // deux ouvertures simultanées : une seule requête
        dir = NewTempDir();
        try
        {
            int calls = 0;
            var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var c = new FuelStatsCache(dir, "https://skywings.ovh", (u, ct) => { Interlocked.Increment(ref calls); return tcs.Task; }, () => DateTime.UtcNow);
            var t1 = c.EnsureFreshAsync();
            var t2 = c.EnsureFreshAsync();
            var t3 = c.RefreshManualAsync();
            tcs.SetResult(SampleJson);
            Task.WaitAll(t1, t2, t3);
            Check(calls == 1 && t1.Result && t2.Result, "appels simultanés pendant un téléchargement : une seule requête");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }

        // dossier impossible à écrire : les données restent en mémoire
        string fileInsteadOfDir = Path.Combine(Path.GetTempPath(), "simaddon-fuel-notadir-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(fileInsteadOfDir, "x");
        try
        {
            var site = new FakeSite();
            var c = new FuelStatsCache(fileInsteadOfDir, "https://skywings.ovh", site.Download, () => DateTime.UtcNow);
            bool ok = Wait(c.EnsureFreshAsync());
            Check(ok && c.Stats != null && c.LastError != null, "fichier local impossible à écrire : données utilisables, erreur signalée, pas de plantage");
        }
        finally
        {
            try { File.Delete(fileInsteadOfDir); } catch { }
        }
    }

    // ---------------------------------------------------------------- état de l'onglet
    static readonly Dictionary<string, (double, double)> Airports = new Dictionary<string, (double, double)>(StringComparer.OrdinalIgnoreCase)
    {
        ["LFPG"] = (49.0097, 2.5479),
        ["LFML"] = (43.4393, 5.2214),
        ["KJFK"] = (40.6398, -73.7789),
    };

    static (double Lat, double Lon)? Lookup(string icao) => Airports.TryGetValue(icao, out var p) ? p : null;

    static void StateTests()
    {
        Console.WriteLine("== 20. Fuel : onglet (pré-remplissage, distance, résultat) ==");
        var stats = FuelStats.Parse(SampleJson);

        // parité de bout en bout avec le Python (avion, distance, réserve, unité -> chiffres affichés)
        var cases = new[]
        {
            ("Cessna 172 SP", 123.4, 30.0, FuelUnits.Kg,     23.6,    14.9,    38.5,    39,   33.88),
            ("A320neo",       412.0, 45.0, FuelUnits.Liters, 2568.25, 2109.38, 4677.62, 4678, 3293.05),
            ("DC-3",          250.0, 30.0, FuelUnits.GalUs,  55.04,   18.38,   73.42,   74,   176.09),
            ("Planeur ASK21", 100.0, 30.0, FuelUnits.GalImp, 85.15,   99.84,   184.96,  185,  532.75),
            ("PA-28 Warrior", 87.6,  0.0,  FuelUnits.Liters, 25.56,   0.0,     25.56,   26,   16.19),
        };
        foreach (var (label, dist, res, unit, trip, reserve, total, ceil, cost) in cases)
        {
            var st = new FuelPlannerState();
            st.SetAircraft(label, stats);
            st.SetManualDistance(dist);
            st.ReserveMin = res;
            st.SetUnit(unit);
            var r = st.Compute(stats);
            Check(r.Ok && Near(r.Trip, trip, 0.005) && Near(r.Reserve, reserve, 0.005) && Near(r.Total, total, 0.005) && r.TotalCeil == ceil && r.Cost == cost,
                  "même résultat que le Python : " + label + " " + dist + " NM " + unit + " -> " + ceil + " (obtenu " + r.TotalCeil + ")");
        }

        var s = new FuelPlannerState { AirportLookup = Lookup };
        s.SetAircraft("A320neo", stats);
        Check(s.Density == 0.80, "avion Liner : densité Jet A1 par défaut");
        s.SetDeparture(" lfpg ");
        Check(s.Departure == "LFPG" && s.DistanceNm == 0 && !s.DistanceIsComputed, "départ seul : pas de distance (destination souvent inconnue)");
        Check(!s.Compute(stats).Ok && s.Compute(stats).Message.Contains("distance"), "sans distance : message pour saisir la distance, pas de chiffre faux");
        s.SetManualDistance(300);
        Check(s.DistanceNm == 300 && !s.DistanceIsComputed && s.Compute(stats).Ok, "distance saisie à la main : calcul fait");
        s.SetArrival("ZZZZ");
        Check(s.DistanceNm == 300, "arrivée inconnue des aéroports : la distance saisie est gardée");
        s.SetArrival("LFML");
        Check(s.DistanceIsComputed && Near(s.DistanceNm, 352.3439903271743, 1e-9), "départ et arrivée connus : distance calculée");
        s.SetArrival("XXXX");
        Check(s.DistanceNm == 0 && !s.DistanceIsComputed, "arrivée changée pour un aéroport inconnu : l'ancienne distance calculée est effacée");
        s.SetArrival("");
        Check(s.DistanceNm == 0, "arrivée effacée : pas de distance fantôme");

        var crash = new FuelPlannerState { AirportLookup = icao => throw new InvalidOperationException("liste en cours de chargement") };
        crash.SetDeparture("LFPG");
        crash.SetArrival("LFML");
        Check(crash.DistanceNm == 0, "liste des aéroports indisponible : pas de plantage, pas de distance");
        var noLookup = new FuelPlannerState();
        noLookup.SetDeparture("LFPG"); noLookup.SetArrival("LFML");
        Check(noLookup.DistanceNm == 0, "pas encore d'aéroports chargés : pas de plantage");

        s.SetManualDensity(0.79);
        s.SetAircraft("Cessna 172 SP", stats);
        Check(s.Density == 0.79 && s.DensityIsManual, "densité changée par le pilote : gardée au changement d'avion");
        s.ResetDensity(stats);
        Check(s.Density == 0.72 && !s.DensityIsManual, "bouton Default : densité de l'avion (Avgas)");
        Check(Throws<ArgumentException>(() => s.SetManualDensity(0)) && s.Density == 0.72, "densité 0 refusée, ancienne valeur gardée");
        Check(Throws<ArgumentException>(() => s.SetUnit("tonnes")) && s.Unit == FuelUnits.Kg, "unité inconnue refusée");

        var t = new FuelPlannerState();
        t.SetManualDistance(100);
        Check(!t.Compute(null).Ok && t.Compute(null).Message.Contains("No fuel data"), "pas encore de données : message, pas de plantage");
        t.SetAircraft("Beech 18", stats);
        var rf = t.Compute(stats);
        Check(rf.Ok && rf.Choice.GlobalFallback && rf.Message.Contains("unknown on the site"), "avion inconnu du site : moyenne de la flotte, signalée");
        Check(t.AircraftIsUnknown(stats), "avion inconnu détecté");
        t.SetAircraft("Planeur ASK21", stats);
        rf = t.Compute(stats);
        Check(rf.Ok && rf.Choice.GlobalFallback && rf.Message.Contains("No flight yet"), "avion sans vols : moyenne de la flotte, signalée");
        Check(!t.AircraftIsUnknown(stats), "avion connu sans vols : pas « inconnu » (pas de requête)");
        foreach (var lbl in new[] { null, "", "unknown", "  " })
        {
            t.SetAircraft(lbl, stats);
            rf = t.Compute(stats);
            Check(rf.Ok && rf.Choice.GlobalFallback && !t.AircraftIsUnknown(stats), "avion sans type sur le site ('" + (lbl ?? "null") + "') : moyenne générale, pas de requête");
        }

        var b = new FuelPlannerState();
        b.SetAircraft("Cessna 172 SP", stats);
        b.SetManualDistance(123.4);
        var rb = b.Compute(stats, 50);
        Check(rb.OnBoard == 50 && rb.TotalCeil == 39 && Near(rb.Margin.Value, 11.0, 1e-9), "à bord 50 kg, total affiché 39 kg : marge +11 kg (cohérente avec l'écran)");
        rb = b.Compute(stats, 20);
        Check(rb.Margin < 0, "à bord insuffisant : marge négative");
        b.SetUnit(FuelUnits.Lbs);
        rb = b.Compute(stats, 50);
        Check(Near(rb.Total, 84.88, 0.005) && rb.TotalCeil == 85 && Near(rb.OnBoard.Value, 110.2, 1e-9) && Near(rb.Margin.Value, 25.2, 1e-9), "en livres : besoin (85 lbs), à bord (110,2 lbs) et marge (+25,2) convertis");
        Check(b.Compute(stats, null).OnBoard == null && b.Compute(stats, -1).OnBoard == null && b.Compute(stats, double.NaN).Margin == null, "à bord inconnu (pas de simulateur) : pas de marge affichée");
    }

    // ---------------------------------------------------------------- onglet réel (contrôle WinForms)
    static void RunInSta(Action body)
    {
        Exception error = null;
        var th = new Thread(() =>
        {
            try
            {
                DiagFenetres.SurveillerFil();
                System.Windows.Forms.WindowsFormsSynchronizationContext.AutoInstall = false;
                body();
            }
            catch (Exception ex) { error = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Check(error == null, "tests de l'onglet sans exception" + (error != null ? " : " + error : ""));
    }

    static SimEventArg Ev(SimEventArg.EventType t, string v) => new SimEventArg { reason = t, value = v };

    static void CtrlTests()
    {
        Console.WriteLine("== 21. Fuel : onglet chargé par SimAddon ==");
        Check(PluginTypes.EstUnPlugin(typeof(FuelPlannerCtrl)), "FuelPlannerCtrl est reconnu comme plugin par le chargeur");
        using var ctrl = new FuelPlannerCtrl();
        Check(ctrl.getName() == "Fuel", "nom de l'onglet : Fuel");
        Check(ctrl.getFlightReport(ISimAddonPluginCtrl.REPORTFORMAT.JSON) == string.Empty, "rapport de vol : vide, sans exception");

        ctrl.ManageSimEvent(null, Ev(SimEventArg.EventType.SETAIRCRAFT, "  A320neo "));
        Check(ctrl.State.Aircraft == "A320neo", "SETAIRCRAFT : avion pré-rempli (espaces retirés)");
        Check(ctrl.CurrentCache == null, "événement reçu onglet fermé : aucun accès au site");
        ctrl.ManageSimEvent(null, Ev(SimEventArg.EventType.SETAIRCRAFT, null));
        Check(ctrl.State.Aircraft == "", "SETAIRCRAFT sans type (FLEET_TYPE absent) : champ vide, pas de plantage");
        ctrl.ManageSimEvent(null, Ev(SimEventArg.EventType.SETAIRCRAFT, "unknown"));
        Check(ctrl.State.Aircraft == "", "SETAIRCRAFT 'unknown' : champ vide");
        ctrl.ManageSimEvent(null, Ev(SimEventArg.EventType.SETDEPARTURE, "LFPG"));
        ctrl.ManageSimEvent(null, Ev(SimEventArg.EventType.SETDESTINATION, "lfml"));
        Check(ctrl.State.Departure == "LFPG" && ctrl.State.Arrival == "LFML", "SETDEPARTURE / SETDESTINATION : aéroports pré-remplis");
        ctrl.ManageSimEvent(null, Ev(SimEventArg.EventType.TAKEOFF, "x"));
        ctrl.ManageSimEvent(null, null);
        Check(true, "autres événements et événement null : ignorés sans exception");
        ctrl.updateSituation(new situation());
        ctrl.updateSituation(null);
        Check(true, "updateSituation onglet non affiché : sans exception");
        ctrl.SetWindowMode(ISimAddonPluginCtrl.WindowMode.COMPACT);
        ctrl.FormClosing(null, null);
        Check(true, "SetWindowMode et FormClosing : sans exception");

        string dir = NewTempDir();
        try
        {
            var site = new FakeSite();
            var clock = new FakeClock();
            ctrl.SetCacheForTests(new FuelStatsCache(dir, "https://skywings.ovh", site.Download, clock.Get));
            ctrl.SimulateTabOpenedForTests().GetAwaiter().GetResult();
            Check(site.Calls == 1 && ctrl.CurrentCache.Stats != null, "ouverture de l'onglet : une requête");
            ctrl.SimulateTabOpenedForTests().GetAwaiter().GetResult();
            ctrl.SimulateTabOpenedForTests().GetAwaiter().GetResult();
            Check(site.Calls == 1, "onglet rouvert plusieurs fois : toujours une seule requête");

            ctrl.ManageSimEvent(null, Ev(SimEventArg.EventType.SETAIRCRAFT, "Cessna 172 SP"));
            Check(site.Calls == 1 && ctrl.State.Density == 0.72, "avion connu choisi : aucune requête, densité Avgas");
            clock.Now = clock.Now.AddMinutes(3);
            ctrl.ManageSimEvent(null, Ev(SimEventArg.EventType.SETAIRCRAFT, "Beech 18"));
            Check(site.Calls == 2, "avion inconnu choisi : un rafraîchissement");
            clock.Now = clock.Now.AddMinutes(3);
            ctrl.ManageSimEvent(null, Ev(SimEventArg.EventType.SETAIRCRAFT, "Cessna 172 SP"));
            ctrl.ManageSimEvent(null, Ev(SimEventArg.EventType.SETAIRCRAFT, "Beech 18"));
            Check(site.Calls == 2, "le même avion inconnu rechoisi : aucune nouvelle requête");

            // le pilote tape un nom lettre par lettre puis quitte le champ : pas une requête par frappe
            clock.Now = clock.Now.AddMinutes(3);
            var cb = (System.Windows.Forms.ComboBox)typeof(FuelPlannerCtrl)
                .GetField("cbAircraft", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(ctrl);
            foreach (var partial in new[] { "T", "Tw", "Twi", "Twin", "Twin O", "Twin Ot", "Twin Otter" }) cb.Text = partial;
            Check(site.Calls == 2 && ctrl.State.Aircraft == "Twin Otter", "saisie lettre par lettre : aucune requête pendant la frappe");
            typeof(System.Windows.Forms.Control).GetMethod("OnLeave", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .Invoke(cb, new object[] { EventArgs.Empty });
            Check(site.Calls == 3, "sortie du champ avec un avion inconnu : un seul rafraîchissement");
            Check(ctrl.State.Arrival == "LFML" && ctrl.State.Departure == "LFPG", "aéroports gardés pendant les changements d'avion");

            // onglet caché (autre onglet affiché) : un avion inconnu ne déclenche aucune requête
            using (var hidden = new System.Windows.Forms.Panel { Visible = false })
            {
                hidden.Controls.Add(ctrl);
                clock.Now = clock.Now.AddMinutes(5);
                int before = site.Calls;
                ctrl.ManageSimEvent(null, Ev(SimEventArg.EventType.SETAIRCRAFT, "Pilatus PC-6"));
                Check(!ctrl.Visible && site.Calls == before && ctrl.State.Aircraft == "Pilatus PC-6", "onglet caché : avion pré-rempli, aucune requête au site");
                hidden.Controls.Remove(ctrl);
            }
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    // ---------------------------------------------------------------- installation
    static string RepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "SimAddon.sln"))) d = d.Parent;
        return d?.FullName;
    }

    static void InstallationTests()
    {
        Console.WriteLine("== 22. Fuel : installation (solution, installateur, CI) ==");
        string root = RepoRoot();
        Check(root != null, "racine du dépôt trouvée");
        if (root == null) return;
        string sln = File.ReadAllText(Path.Combine(root, "SimAddon.sln"));
        var m = Regex.Match(sln, "\"FuelPlannerPlugin\", \"plugins\\\\FuelPlannerPlugin\\\\FuelPlannerPlugin.csproj\", \"(\\{[0-9A-F-]+\\})\"");
        Check(m.Success, "projet présent dans SimAddon.sln");
        if (m.Success)
        {
            string g = m.Groups[1].Value;
            foreach (var cfg in new[] { "Release|Any CPU.Build.0", "Release|x64.Build.0", "Debug|Any CPU.Build.0", "Debug|x64.Build.0" })
                Check(sln.Contains(g + "." + cfg), "compilé en " + cfg + " (sinon absent de bin/ et de l'installateur)");
        }
        string csproj = File.ReadAllText(Path.Combine(root, "plugins", "FuelPlannerPlugin", "FuelPlannerPlugin.csproj"));
        Check(csproj.Contains(@"<OutputPath>..\..\bin\plugins\8_FuelPlanner</OutputPath>"), "sortie dans bin\\plugins\\8_FuelPlanner (dossier pris par l'installateur NSIS)");
        string nsi = File.ReadAllText(Path.Combine(root, "nsis", "installer.nsi"));
        Check(nsi.Contains(@"..\bin\*.*"), "l'installateur embarque bin\\ en entier");
        Check(File.Exists(Path.Combine(root, "bin", "plugins", "8_FuelPlanner", "FuelPlannerPlugin.dll")), "FuelPlannerPlugin.dll produit par la compilation de la solution");
        foreach (var wf in new[] { "main.yml", "build_version.yml", "build_setup_manu.yml" })
            Check(File.ReadAllText(Path.Combine(root, ".github", "workflows", wf)).Contains(@"plugins/FuelPlannerPlugin/FuelPlannerPlugin.csproj --configuration Release --output publish_output\plugins\8_FuelPlanner"),
                  "CI " + wf + " : plugin publié dans le zip");
    }

    // ---------------------------------------------------------------- infobulles des boutons de la fenêtre
    static void BoutonsFenetreTests()
    {
        Console.WriteLine("== 23. Fenêtre : infobulles des boutons fermer / agrandir / réduire ==");
        string root = RepoRoot();
        if (root == null) { Check(false, "racine du dépôt trouvée"); return; }
        string designer = File.ReadAllText(Path.Combine(root, "SimAddon", "Form1.Designer.cs"));
        // police Marlett : "r" dessine la croix, "1" agrandir, "2" restaurer, "0" réduire ;
        // sans ToolTipText, l'infobulle affiche ces lettres (signalé par JF le 02/12/2026)
        var marlett = Regex.Matches(designer, @"(\w+)\.Font = new Font\(""Marlett""").Select(x => x.Groups[1].Value).ToList();
        Check(marlett.Count == 3, "3 boutons en police Marlett trouvés (" + string.Join(", ", marlett) + ")");
        var expected = new Dictionary<string, string> { ["btnClose"] = "Close", ["btnMaximize"] = "Maximize", ["btnMinimize"] = "Minimize" };
        foreach (var name in marlett)
        {
            var tip = Regex.Match(designer, Regex.Escape(name) + @"\.ToolTipText = ""([^""]*)""");
            Check(tip.Success && tip.Groups[1].Value.Length > 1, name + " : infobulle en clair, pas la lettre Marlett");
            if (expected.TryGetValue(name, out var want)) Check(tip.Groups[1].Value == want, name + " : infobulle « " + want + " »");
        }
        string form = File.ReadAllText(Path.Combine(root, "SimAddon", "Form1.cs"));
        var handler = Regex.Match(form, @"void btnMaximize_Click\(.*?\n        \}", RegexOptions.Singleline).Value;
        Check(handler.Contains("ToolTipText = \"Restore\"") && handler.Contains("ToolTipText = \"Maximize\""), "agrandir / restaurer : l'infobulle suit l'état de la fenêtre");
        // JF (03/12) : « SimAddon » écrit dans la barre, comme un titre de fenêtre, à gauche de la LED et des boutons
        var titre = Regex.Match(form, @"new ToolStripLabel\s*\{[^}]*Text = ""SimAddon""[^}]*\}", RegexOptions.Singleline).Value;
        Check(titre.Contains("Alignment = ToolStripItemAlignment.Right"), "barre de titre : libellé « SimAddon » aligné à droite avec les boutons");
        int iLed = form.IndexOf("menuStrip1.Items.Add(ledConnectionStatus)");
        int iTitre = form.IndexOf("menuStrip1.Items.Add(lblTitle)");
        Check(iLed > 0 && iTitre > iLed, "barre de titre : « SimAddon » ajouté après la LED, donc affiché à sa gauche");
        // Testeur (03/12) : un élément de la barre reçoit le clic à la place de la barre (ToolStrip.OnMouseDown ne lève
        // MouseDown que hors des éléments) ; sans relais, cliquer sur « SimAddon » ne déplace plus la fenêtre, alors que
        // cet endroit était une zone vide qui la déplaçait (vu au banc : déplacement armé=False sur le titre, True sur HEAD).
        bool relaie = Regex.IsMatch(form, @"lblTitle\.MouseDown\s*\+=") && Regex.IsMatch(form, @"lblTitle\.MouseMove\s*\+=") && Regex.IsMatch(form, @"lblTitle\.MouseUp\s*\+=");
        Check(titre.Length == 0 || relaie, "barre de titre : un clic sur « SimAddon » déplace la fenêtre comme le reste de la barre (MouseDown, MouseMove, MouseUp relayés)");
    }
}
