// Sonde de gel de l'interface (12/12/2026) : logique (DetecteurGel, ChronoTick) et essai de bout
// en bout sur une vraie boucle de messages WinForms, avec de vrais gels (attente, calcul, hors étape)
// et un vrai dump par createdump.
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using SimDataManager.Diagnostic;

static class SondeGelTests
{
    static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("== 37. Sonde de gel de l'interface ==");
        Detecteur(check);
        Chrono(check);
        BoutEnBout(check);
    }

    static void Detecteur(Action<bool, string> check)
    {
        var d = new DetecteurGel();
        check(d.EnAttente(S(0.5)).Count == 0, "SG1 : 0,5 s d'attente, pas de capture");
        check(d.EnAttente(S(1.0)).SequenceEqual(new[] { 0 }) && d.EnGel, "SG2 : capture 0 à 1 s, gel commencé");
        check(d.EnAttente(S(3.2)).SequenceEqual(new[] { 1 }), "SG3 : capture 1 à 3 s");
        check(d.EnAttente(S(12)).SequenceEqual(new[] { 2, 3 }), "SG4 : captures 2 (5 s) et 3 (10 s) rattrapées ensemble");
        check(DetecteurGel.SeuilCapture(4) == S(25) && DetecteurGel.SeuilCapture(5) == S(40), "SG5 : ensuite toutes les 15 s");
        check(d.Traite(S(12.3)) == S(12.3) && !d.EnGel, "SG6 : fin du gel, durée = latence");
        check(d.EnAttente(S(1.0)).SequenceEqual(new[] { 0 }), "SG7 : un nouveau gel recommence ses captures à 0");
        d.Traite(S(1.5));

        check(d.Traite(S(1.2)) == S(1.2), "SG8 : gel de 1,2 s vu seulement à la fin (pas de capture) : compté");
        check(d.Traite(TimeSpan.FromMilliseconds(400)) == null && d.NbHoquets == 1, "SG9 : 400 ms = hoquet, pas un gel");
        check(d.Traite(TimeSpan.FromMilliseconds(100)) == null && d.NbHoquets == 1, "SG10 : 100 ms ignoré");

        var t0 = new DateTime(2026, 12, 12, 21, 0, 0);
        var r = new DetecteurGel();
        check(r.ResumeHoquets(t0) == null, "SG11 : premier appel = point de départ");
        r.Traite(TimeSpan.FromMilliseconds(300)); r.Traite(TimeSpan.FromMilliseconds(700));
        check(r.ResumeHoquets(t0.AddMinutes(5)) == null, "SG12 : pas de résumé avant 10 min");
        string res = r.ResumeHoquets(t0.AddMinutes(10));
        check(res != null && res.Contains(": 2 ") && res.Contains("700 ms"), "SG13 : résumé (nombre et pire hoquet) : " + res);
        check(r.ResumeHoquets(t0.AddMinutes(20)) == null, "SG14 : rien à dire sans hoquet");

        check(DetecteurGel.Interpreter(95).Contains("CALCULAIT") && DetecteurGel.Interpreter(3).Contains("ATTENDAIT")
              && DetecteurGel.Interpreter(50).Contains("calculait et attendait"), "SG15 : lecture du temps processeur");
    }

    static void Chrono(Action<bool, string> check)
    {
        long temps = 0;
        var c = new ChronoTick(() => temps, 1000);   // 1 unité = 1 ms
        c.Commencer();
        c.Etape("Lecture"); temps += 30;
        c.Etape("Onglet Meteo"); temps += 5;
        check(EtapesInterface.Courante()?.StartsWith("Onglet Meteo") == true, "SG16 : étape courante visible par la sonde");
        check(c.Terminer() == null && EtapesInterface.Courante() == null, "SG17 : tick rapide = aucune ligne, plus d'étape courante");

        c.Commencer();
        c.Etape("Page d'accueil"); temps += 10;
        c.Etape("Lecture du simulateur"); temps += 500;
        c.Etape("Onglet Meteo"); temps += 90;
        string l = c.Terminer();
        check(l == "Tick lent (600 ms) : Lecture du simulateur 500 ms, Onglet Meteo 90 ms",
              "SG18 : tick lent (500 ms et plus), étapes de 20 ms et plus, la plus lente d'abord : " + l);

        // Passage imbriqué (dialogue ouvert pendant un passage, qui relance la boucle de messages).
        c.Commencer();
        c.Etape("Onglet ACARS"); temps += 100;
        c.Commencer();                       // passage imbriqué : ni mesuré ni écrit
        c.Etape("Etat de connexion"); temps += 5;
        check(c.Terminer() == null, "SG30 : le passage imbriqué n'écrit rien");
        check(EtapesInterface.Courante()?.StartsWith("Onglet ACARS") == true,
              "SG31 : l'étape du passage extérieur reste visible pendant et après l'imbriqué");
        temps += 600;
        string li = c.Terminer();
        check(li != null && li.Contains("Onglet ACARS 705 ms") && EtapesInterface.Courante() == null,
              "SG32 : le passage extérieur garde sa mesure : " + li);
    }

    // ------------------------------------------------------------------ bout en bout

    sealed class Interface : IDisposable
    {
        public Form Fenetre;
        public SondeGel Sonde;
        public readonly ConcurrentQueue<string> LogPrincipal = new();
        readonly Thread _thread;

        public Interface(string dossier, bool dumps, int captureDuDump = 3)
        {
            var pret = new ManualResetEventSlim();
            _thread = new Thread(() =>
            {
                Fenetre = new Form { ShowInTaskbar = false, Opacity = 0, Width = 50, Height = 50 };
                Fenetre.Shown += (s, e) =>
                {
                    Sonde = new SondeGel(dossier, m => LogPrincipal.Enqueue(m), dumps, "essai",
                                         Path.Combine(dossier, "gels"), captureDuDump);
                    pret.Set();
                };
                Application.Run(Fenetre);
            });
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.IsBackground = true;
            _thread.Start();
            if (!pret.Wait(10000)) throw new Exception("la fenêtre d'essai ne s'est pas ouverte");
        }

        public void Geler(string etape, double secondes, bool calcul)
        {
            Fenetre.Invoke(() =>
            {
                if (etape != null) EtapesInterface.Debut(etape);
                var sw = Stopwatch.StartNew();
                if (calcul) { while (sw.Elapsed.TotalSeconds < secondes) { } }
                else Thread.Sleep(TimeSpan.FromSeconds(secondes));
                EtapesInterface.Fin();
            });
            Thread.Sleep(500);   // laisse la sonde écrire la fin du gel
        }

        public void Dispose()
        {
            try { Fenetre.Invoke(() => { Sonde?.Dispose(); Fenetre.Close(); }); } catch { }
            _thread.Join(5000);
        }
    }

    static void BoutEnBout(Action<bool, string> check)
    {
        string dossier = Path.Combine(Path.GetTempPath(), "simaddon-sonde-" + Guid.NewGuid().ToString("N"));
        try
        {
            string[] lignes;
            using (var ui = new Interface(dossier, dumps: false))
            {
                ui.Geler("Etape essai attente", 1.6, calcul: false);
                ui.Geler("Etape essai calcul", 1.6, calcul: true);
                ui.Geler(null, 1.4, calcul: false);
                ui.Geler("Etape essai hoquet", 0.4, calcul: false);
                lignes = File.ReadAllLines(ui.Sonde.CheminJournal);
                var principal = ui.LogPrincipal.ToArray();

                check(lignes[0].Contains("Sonde de gel active") && lignes[0].Contains("createdump présent"),
                      "SG19 : en-tête du journal, createdump trouvé : " + lignes[0]);
                var fins = lignes.Where(x => x.Contains("FIN DU GEL")).ToArray();
                check(fins.Length == 3, $"SG20 : trois gels, le hoquet de 400 ms n'en est pas un ({fins.Length})");
                check(lignes.Any(x => x.Contains("GEL en cours depuis 1,") && x.Contains("Etape essai attente")),
                      "SG21 : capture pendant le gel, avec l'étape en cours");
                string fa = fins.FirstOrDefault(x => x.Contains("Etape essai attente")) ?? "";
                check(fa.Contains("FIN DU GEL : 1,") && fa.Contains("ATTENDAIT"), "SG22 : gel par attente reconnu : " + fa);
                string fc = fins.FirstOrDefault(x => x.Contains("Etape essai calcul")) ?? "";
                check(fc.Contains("CALCULAIT"), "SG23 : gel par calcul reconnu : " + fc);
                check(fins.Any(x => x.Contains("hors des étapes mesurées")), "SG24 : gel hors de TimerMain_Tick signalé comme tel");
                check(principal.Count(x => x.StartsWith("Gel de l'interface")) == 3
                      && principal.Any(x => x.Contains("Etape essai attente") && x.Contains("sonde_gels.log")),
                      "SG25 : résumé de chaque gel dans SimAddon.log : " + principal.FirstOrDefault());
                check(!lignes.Any(x => x.Contains("DUMP")), "SG26 : pas de dump quand ils sont désactivés");
            }

            // Vrai dump, déclenché ici dès la première capture (1 s) pour garder le test court
            // (dans SimAddon : 10 s). Gel de 3,3 s pour avoir aussi la capture de 3 s.
            using (var ui = new Interface(dossier, dumps: true, captureDuDump: 0))
            {
                ui.Geler("Etape essai dump", 3.3, calcul: false);
                Thread.Sleep(500);
                ui.Geler("Etape essai second gel", 1.4, calcul: false);
                lignes = File.ReadAllLines(ui.Sonde.CheminJournal);
                var dumps = Directory.Exists(ui.Sonde.DossierDumps)
                    ? new DirectoryInfo(ui.Sonde.DossierDumps).GetFiles("*.dmp") : Array.Empty<FileInfo>();
                string ld = lignes.FirstOrDefault(x => x.Contains("DUMP")) ?? "(aucune ligne DUMP)";
                check(ld.Contains("DUMP écrit") && dumps.Length == 1 && dumps[0].Length > 10 * 1048576,
                      $"SG27 : un dump écrit pendant le gel ({dumps.Sum(f => f.Length) / 1048576} Mo) : {ld}");
                check(lignes.Count(x => x.Contains("DUMP")) == 1, "SG28 : un seul dump par session");
                string fd = lignes.FirstOrDefault(x => x.Contains("FIN DU GEL") && x.Contains("Etape essai dump")) ?? "";
                check(fd.Contains("de dump") && !fd.Contains("ATTENDAIT"),
                      "SG33 : la fin du gel signale le temps du dump au lieu d'une lecture CPU faussée : " + fd);
                string l3 = lignes.FirstOrDefault(x => x.Contains("GEL en cours depuis 3,")) ?? "(aucune capture à 3 s)";
                check(l3.Contains("Mo") && l3.Contains("threads") && (l3.Contains("répond") || l3.Contains("aucun simulateur")),
                      "SG29 : capture de 3 s avec mémoire, threads et état du simulateur : " + l3);
            }
        }
        finally
        {
            try { Directory.Delete(dossier, true); } catch { }
        }

        // Fichier témoin : les dumps sont coupés sans recompiler.
        string d2 = Path.Combine(Path.GetTempPath(), "simaddon-sonde-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(d2);
            File.WriteAllText(Path.Combine(d2, SondeGel.FichierSansDump), "");
            using var ui = new Interface(d2, dumps: true, captureDuDump: 0);
            ui.Geler("Etape essai sans dump", 1.4, calcul: false);
            var l2 = File.ReadAllLines(ui.Sonde.CheminJournal);
            check(l2[0].Contains("dumps désactivés") && !l2.Any(x => x.Contains("DUMP"))
                  && !Directory.Exists(Path.Combine(d2, "gels")),
                  "SG34 : sonde_sans_dump.txt coupe les dumps : " + l2[0]);
        }
        finally
        {
            try { Directory.Delete(d2, true); } catch { }
        }
    }
}
