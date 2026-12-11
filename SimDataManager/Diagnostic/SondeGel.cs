#nullable enable
// Sonde de gel de l'interface (JF, 12/12/2026, gels de SimAddon en vol chez JF et Skall34).
//
// Un thread à part poste un « battement » au thread de l'interface toutes les 100 ms.
// Si le battement n'est pas traité au bout d'une seconde, l'interface est gelée : la sonde
// écrit alors dans sonde_gels.log (fichier à part, pour ne pas dépendre du Logger, qui peut
// lui-même être la cause du blocage) :
//   - l'étape de TimerMain_Tick en cours (EtapesInterface), ou « hors des étapes mesurées » ;
//   - le temps processeur pris par le thread de l'interface : calcule-t-il ou attend-il ?
//   - les pauses du ramasse-miettes (GC), la mémoire, le simulateur qui répond ou non ;
//   - un dump du processus (createdump de .NET, une fois par session, gel de 10 s ou plus),
//     à ouvrir dans Visual Studio pour voir la pile exacte de chaque thread. Le dump suspend
//     SimAddon quelques secondes ; il va dans %LOCALAPPDATA%\SimAddon\gels (2 Go libres minimum).
//     Pour l'interdire sans recompiler : créer le fichier sonde_sans_dump.txt à côté du journal.
// Elle ne modifie aucun timer et ne fait rien tant que l'interface répond.
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace SimDataManager.Diagnostic
{
    public sealed class SondeGel : IDisposable
    {
        public const string NomFichier = "sonde_gels.log";
        public const string FichierSansDump = "sonde_sans_dump.txt";
        private const long PlaceMinimaleDump = 2L * 1024 * 1024 * 1024;
        private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
        private static readonly string[] Simulateurs = { "X-Plane", "FlightSimulator", "FlightSimulator2024", "Prepar3D" };

        private readonly SynchronizationContext _ui;
        private readonly string _dossier;
        private readonly Action<string>? _logPrincipal;
        private readonly bool _dumpsAutorises;
        private readonly DetecteurGel _detecteur;
        private readonly string _dossierDumps;
        private readonly object _verrou = new();
        private readonly Thread _thread;
        private volatile bool _arret;

        private readonly IntPtr _threadUi;     // handle du thread de l'interface (temps processeur)
        private readonly int _idThreadUi;

        // Battement en cours (protégé par _verrou)
        private bool _enAttente;
        private long _posteA;                  // Stopwatch.GetTimestamp()
        private TimeSpan? _latenceTraitee;

        // Mesures au moment où le battement a été posté (début possible du gel)
        private long _cpuUiAuPost;             // 100 ns
        private TimeSpan _gcPauseAuPost;
        private int _gen2AuPost;
        private string? _etapeAuDebut;
        private bool _dumpFait;
        private TimeSpan _dureeDumpPendantGel;

        public string CheminJournal => Path.Combine(_dossier, NomFichier);
        public string DossierDumps => _dossierDumps;

        /// <summary>
        /// À appeler depuis le thread de l'interface, une fois la boucle de messages lancée
        /// (par exemple dans l'événement Shown de la fenêtre principale).
        /// </summary>
        /// <param name="dossierDumps">par défaut %LOCALAPPDATA%\SimAddon\gels (pas le profil itinérant)</param>
        /// <param name="captureDuDump">numéro de capture qui déclenche le dump (3 = 10 s de gel)</param>
        public SondeGel(string dossier, Action<string>? logPrincipal = null, bool dumpsAutorises = true,
                        string? entete = null, string? dossierDumps = null, int captureDuDump = 3)
        {
            _detecteur = new DetecteurGel { CaptureDuDump = captureDuDump };
            _dossierDumps = dossierDumps ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SimAddon", "gels");
            _ui = SynchronizationContext.Current
                  ?? throw new InvalidOperationException("SondeGel doit démarrer sur le thread de l'interface");
            _dossier = dossier;
            _logPrincipal = logPrincipal;
            _dumpsAutorises = dumpsAutorises && !File.Exists(Path.Combine(dossier, FichierSansDump));
            _idThreadUi = (int)GetCurrentThreadId();
            _threadUi = OpenThread(THREAD_QUERY_LIMITED_INFORMATION, false, (uint)_idThreadUi);
            Directory.CreateDirectory(_dossier);

            Ecrire($"=== Sonde de gel active. {entete} pid {Environment.ProcessId}, .NET {Environment.Version}, "
                 + $"createdump {(File.Exists(CheminCreatedump()) ? "présent" : "ABSENT")}, "
                 + $"dumps {(_dumpsAutorises ? "autorisés (gel de " + DetecteurGel.SeuilCapture(captureDuDump).TotalSeconds + " s, dans " + _dossierDumps + ")" : "désactivés")}, "
                 + $"thread interface {_idThreadUi}");

            _thread = new Thread(Boucle) { IsBackground = true, Name = "SondeGel", Priority = ThreadPriority.AboveNormal };
            _thread.Start();
        }

        public void Dispose()
        {
            _arret = true;
            // Si la sonde écrit un dump, on ne ferme pas le handle sous ses pieds (le processus se termine).
            if (_thread.Join(1000) && _threadUi != IntPtr.Zero) CloseHandle(_threadUi);
        }

        // ------------------------------------------------------------------ boucle

        private void Boucle()
        {
            while (!_arret)
            {
                Thread.Sleep(100);
                try { Tour(); }
                catch (Exception ex) { Ecrire("erreur de la sonde : " + ex.Message); }
            }
        }

        private void Tour()
        {
            TimeSpan? latence = null;
            TimeSpan attente = TimeSpan.Zero;
            bool poster = false;
            lock (_verrou)
            {
                if (_latenceTraitee.HasValue)
                {
                    latence = _latenceTraitee;
                    _latenceTraitee = null;
                }
                if (!_enAttente)
                {
                    _enAttente = true;
                    _posteA = Stopwatch.GetTimestamp();
                    poster = true;
                }
                else
                {
                    attente = Stopwatch.GetElapsedTime(_posteA);
                }
            }

            if (latence.HasValue) BattementTraite(latence.Value);

            if (poster)
            {
                _cpuUiAuPost = CpuThreadUi();
                _gcPauseAuPost = GC.GetTotalPauseDuration();
                _gen2AuPost = GC.CollectionCount(2);
                _ui.Post(_ =>
                {
                    lock (_verrou)
                    {
                        _latenceTraitee = Stopwatch.GetElapsedTime(_posteA);
                        _enAttente = false;
                    }
                }, null);
            }
            else
            {
                foreach (int n in _detecteur.EnAttente(attente)) Capture(n, attente);
            }

            string? resume = _detecteur.ResumeHoquets(DateTime.Now);
            if (resume != null) Ecrire(resume);
        }

        private void BattementTraite(TimeSpan latence)
        {
            TimeSpan? gel = _detecteur.Traite(latence);
            if (!gel.HasValue) return;
            var (cpu, gc, gen2) = MesuresDepuisPost(gel.Value);
            string etape = _etapeAuDebut ?? "inconnue (gel trop court pour une capture)";
            _etapeAuDebut = null;
            // Pendant un dump, tout SimAddon est suspendu : le CPU mesuré sur la durée totale est faussé.
            string lecture = _dureeDumpPendantGel > TimeSpan.Zero
                ? $"dont {S(_dureeDumpPendantGel)} de dump (CPU sous-estimé : se fier aux captures d'avant le dump)"
                : DetecteurGel.Interpreter(cpu);
            _dureeDumpPendantGel = TimeSpan.Zero;
            Ecrire($"FIN DU GEL : {S(gel.Value)} | étape : {etape} | "
                 + $"CPU interface {cpu:0} % -> {lecture} | GC {gc:0} ms, gen2 +{gen2}");
            // Résumé dans SimAddon.log, écrit par le thread de l'interface (le Logger n'est pas fait
            // pour plusieurs threads), qui est libre puisque le gel est fini.
            if (_logPrincipal != null && gel.Value >= TimeSpan.FromSeconds(1))
            {
                string resume = $"Gel de l'interface : {S(gel.Value)}, étape : {etape}, CPU interface {cpu:0} % ; "
                              + $"détail dans {NomFichier}";
                _ui.Post(_ => { try { _logPrincipal(resume); } catch { } }, null);
            }
        }

        // ------------------------------------------------------------------ captures

        private void Capture(int n, TimeSpan attente)
        {
            string etape = EtapesInterface.Courante() ?? "hors des étapes mesurées de TimerMain_Tick";
            if (n == 0) _etapeAuDebut = etape;
            var (cpu, gc, gen2) = MesuresDepuisPost(attente);
            var sb = new StringBuilder();
            sb.Append($"GEL en cours depuis {S(attente)} | étape : {etape} | CPU interface {cpu:0} % | GC {gc:0} ms, gen2 +{gen2}");

            if (n == 1)
            {
                // Une seule fois par gel : état du processus et du simulateur.
                using var p = Process.GetCurrentProcess();
                sb.Append($" | mémoire {p.WorkingSet64 / 1048576} Mo, {p.Threads.Count} threads, "
                        + $"CPU SimAddon total {p.TotalProcessorTime.TotalSeconds:0.0} s | {EtatSimulateurs()}");
            }
            Ecrire(sb.ToString());

            if (n == _detecteur.CaptureDuDump && _dumpsAutorises && !_dumpFait)
            {
                _dumpFait = true;   // une fois par session : un dump pèse plusieurs centaines de Mo
                var chrono = Stopwatch.StartNew();
                Ecrire(EcrireDump());
                _dureeDumpPendantGel = chrono.Elapsed;
            }
        }

        private (double cpuPourcent, double gcMs, int gen2) MesuresDepuisPost(TimeSpan duree)
        {
            double cpuS = (CpuThreadUi() - _cpuUiAuPost) / 1e7;
            double pct = duree.TotalSeconds > 0 ? Math.Clamp(100 * cpuS / duree.TotalSeconds, 0, 100) : 0;
            double gc = (GC.GetTotalPauseDuration() - _gcPauseAuPost).TotalMilliseconds;
            return (pct, gc, GC.CollectionCount(2) - _gen2AuPost);
        }

        private static string EtatSimulateurs()
        {
            var parts = Simulateurs.SelectMany(nom => Process.GetProcessesByName(nom).Select(p =>
            {
                try
                {
                    // Responding envoie un message à la fenêtre du simulateur (5 s maximum).
                    return $"{nom} {(p.Responding ? "répond" : "NE RÉPOND PAS")}";
                }
                catch { return $"{nom} ?"; }
                finally { p.Dispose(); }
            })).ToList();
            return parts.Count > 0 ? string.Join(", ", parts) : "aucun simulateur lancé";
        }

        // ------------------------------------------------------------------ dump

        private static string CheminCreatedump() =>
            Path.Combine(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "createdump.exe");

        private string EcrireDump()
        {
            try
            {
                Directory.CreateDirectory(DossierDumps);
                long libre = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(DossierDumps))!).AvailableFreeSpace;
                if (libre < PlaceMinimaleDump)
                    return $"DUMP non écrit : {libre / 1048576} Mo libres sur le disque (2 Go minimum)";
                // On garde les deux plus récents.
                foreach (var vieux in new DirectoryInfo(DossierDumps).GetFiles("*.dmp")
                             .OrderByDescending(f => f.LastWriteTimeUtc).Skip(1))
                    vieux.Delete();

                string fichier = Path.Combine(DossierDumps, $"gel_{DateTime.Now:yyyyMMdd_HHmmss}.dmp");
                var chrono = Stopwatch.StartNew();
                string outil = CheminCreatedump();
                if (File.Exists(outil))
                {
                    var psi = new ProcessStartInfo(outil, $"--withheap -f \"{fichier}\" {Environment.ProcessId}")
                    {
                        CreateNoWindow = true,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                    };
                    using var p = Process.Start(psi)!;
                    p.StandardOutput.ReadToEndAsync();
                    p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(120_000)) { try { p.Kill(); } catch { } }
                }
                if (!File.Exists(fichier) || new FileInfo(fichier).Length == 0)
                    EcrireMiniDump(fichier);   // secours : API Windows
                long taille = File.Exists(fichier) ? new FileInfo(fichier).Length / 1048576 : 0;
                return taille > 0
                    ? $"DUMP écrit en {chrono.Elapsed.TotalSeconds:0.0} s : {fichier} ({taille} Mo). "
                      + "À ouvrir dans Visual Studio (Déboguer en mode managé uniquement, puis Piles parallèles). "
                      + "Contient la mémoire de SimAddon (jeton et session du site, mail) : ne l'envoyer que par un canal privé, "
                      + "se déconnecter sur le site après l'envoi (le jeton ne vaut plus rien), le supprimer après analyse."
                    : "DUMP impossible (createdump et MiniDumpWriteDump ont échoué)";
            }
            catch (Exception ex)
            {
                return "DUMP impossible : " + ex.Message;
            }
        }

        // Secours seulement : Microsoft déconseille MiniDumpWriteDump sur son propre processus
        // (risque de blocage) ; createdump, processus à part, est la voie normale.
        private static void EcrireMiniDump(string fichier)
        {
            using var fs = new FileStream(fichier, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
            using var p = Process.GetCurrentProcess();
            // Équivalent d'un dump « heap » de .NET : lisible par Visual Studio pour le code managé.
            const uint type = 0x1 | 0x4 | 0x20 | 0x200 | 0x800 | 0x1000 | 0x40000;
            MiniDumpWriteDump(p.Handle, (uint)p.Id, fs.SafeFileHandle.DangerousGetHandle(), type,
                              IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        }

        // ------------------------------------------------------------------ journal

        private readonly object _verrouFichier = new();

        private void Ecrire(string ligne)
        {
            try
            {
                lock (_verrouFichier)
                {
                    var info = new FileInfo(CheminJournal);
                    if (info.Exists && info.Length > 2 * 1048576)
                        File.Copy(CheminJournal, CheminJournal + ".old", true);
                    bool remplacer = info.Exists && info.Length > 2 * 1048576;
                    using var w = new StreamWriter(CheminJournal, !remplacer, new UTF8Encoding(false));
                    w.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} | {ligne}");
                }
            }
            catch { /* la sonde ne doit jamais gêner SimAddon */ }
        }

        private static string S(TimeSpan t) => t.TotalSeconds.ToString("0.0", Fr) + " s";

        private long CpuThreadUi()
        {
            if (_threadUi == IntPtr.Zero) return 0;
            return GetThreadTimes(_threadUi, out _, out _, out long noyau, out long utilisateur) ? noyau + utilisateur : 0;
        }

        // ------------------------------------------------------------------ Windows

        private const uint THREAD_QUERY_LIMITED_INFORMATION = 0x0800;

        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenThread(uint acces, bool heriter, uint idThread);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetThreadTimes(IntPtr thread, out long creation, out long fin,
                                                  out long noyau, out long utilisateur);
        [DllImport("dbghelp.dll", SetLastError = true)]
        private static extern bool MiniDumpWriteDump(IntPtr process, uint pid, IntPtr fichier, uint type,
                                                     IntPtr exception, IntPtr fluxUtilisateur, IntPtr rappel);
    }
}
