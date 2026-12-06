using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FlightRecPlugin;
using SimDataManager;

/// <summary>
/// Section 35 (06/12/2026) : statut « en vol » envoyé au site (api_update_status.php).
/// Cas réel : des avions restent « en vol » sur le site (F-HGCO, F-GNEO, F-GZCN libérés à la main
/// le 06/12) parce que le flying=0 de fin de vol n'est jamais arrivé. Le site ne remet en_vol à 0
/// que sur ce message.
/// Faux site local (aucune requête vers le vrai site), avions et indicatifs fictifs (F-TST*, TST*).
/// Membres nouveaux atteints par réflexion : le fichier compile aussi sur l'ancien code (rouge avant vert).
/// </summary>
static class StatutVolTests
{
    const BindingFlags I = BindingFlags.NonPublic | BindingFlags.Instance;

    /// <summary>
    /// Faux site : une connexion = un fil (une réponse lente ne bloque pas la suivante).
    /// <c>Reponse(n)</c> donne le code HTTP et le délai de la n-ième requête (0 = première).
    /// </summary>
    sealed class FauxSite : IDisposable
    {
        readonly TcpListener _l = new TcpListener(IPAddress.Loopback, 0);
        public readonly List<string> Corps = new List<string>();
        public Func<int, (int code, int delaiMs)> Reponse = n => (200, 0);
        public int Port => ((IPEndPoint)_l.LocalEndpoint).Port;
        int _n = -1;
        volatile bool _fin;
        public FauxSite()
        {
            _l.Start();
            new Thread(Boucle) { IsBackground = true }.Start();
        }
        public int Nb { get { lock (Corps) return Corps.Count; } }
        public string Dernier { get { lock (Corps) return Corps.Count == 0 ? null : Corps[Corps.Count - 1]; } }
        void Boucle()
        {
            while (!_fin)
            {
                TcpClient c;
                try { c = _l.AcceptTcpClient(); } catch { return; }
                new Thread(() => Servir(c)) { IsBackground = true }.Start();
            }
        }
        void Servir(TcpClient c)
        {
            try
            {
                using (c)
                using (var s = c.GetStream())
                {
                    s.ReadTimeout = 3000;
                    var buf = new byte[65536]; int n = 0;
                    while (true)
                    {
                        int r = s.Read(buf, n, buf.Length - n); if (r <= 0) return; n += r;
                        string txt = Encoding.UTF8.GetString(buf, 0, n);
                        int h = txt.IndexOf("\r\n\r\n");
                        if (h < 0) continue;
                        int len = 0;
                        foreach (var ligne in txt.Substring(0, h).Split("\r\n"))
                            if (ligne.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                                len = int.Parse(ligne.Substring(15).Trim());
                        if (n >= h + 4 + len)
                        {
                            lock (Corps) Corps.Add(txt.Substring(h + 4));
                            break;
                        }
                    }
                    var (code, delai) = Reponse(Interlocked.Increment(ref _n));
                    if (delai > 0) Thread.Sleep(delai);
                    var rep = Encoding.ASCII.GetBytes("HTTP/1.1 " + code + " X\r\nContent-Type: text/plain\r\nContent-Length: 2\r\nConnection: close\r\n\r\nOK");
                    s.Write(rep, 0, rep.Length);
                }
            }
            catch { }
        }
        public void Dispose() { _fin = true; try { _l.Stop(); } catch { } }
    }

    static string Champ(string corps, string nom)
    {
        if (corps == null) return null;
        foreach (var kv in corps.Split('&'))
            if (kv.StartsWith(nom + "=")) return WebUtility.UrlDecode(kv.Substring(nom.Length + 1));
        return null;
    }

    static int Port()
    {
        var env = Environment.GetEnvironmentVariable("SIMBRIDGE_TEST_PORT");
        return int.TryParse(env, out var p) ? p + 4 : 49199;
    }

    static Dictionary<string, string> Valeurs(int flying, string immat = "F-TSTA") => new Dictionary<string, string>
    {
        ["callsign"] = "TST0001", ["plane"] = immat, ["departure_icao"] = "LFPO",
        ["flying"] = flying.ToString(), ["arrival_icao"] = "LFPG", ["latitude"] = "48.7", ["longitude"] = "2.3"
    };

    /// <summary>Délai entre deux essais réduit pour les tests (champ absent sur l'ancien code : ignoré).</summary>
    static void DelaiCourt()
    {
        var f = typeof(simData).GetField("_statusRetryDelay", BindingFlags.NonPublic | BindingFlags.Static);
        f?.SetValue(null, TimeSpan.FromMilliseconds(50));
    }

    // Appel hors du fil de l'interface : aucun contexte de synchronisation (les sections
    // précédentes ont ouvert des fenêtres sur le fil principal).
    static Task<bool> Envoyer(simData sd, int flying, string immat = "F-TSTA") =>
        Task.Run(() => sd.UpdatePlaneStatus(flying, Valeurs(flying, immat)));

    static bool Attendre(Func<bool> cond, int ms)
    {
        var limite = DateTime.Now.AddMilliseconds(ms);
        while (DateTime.Now < limite) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(10); }
        return cond();
    }

    // ---------------------------------------------------------------- FlightRecCtrl réel

    static PropertyInfo ReglageCallsign() =>
        typeof(FlightRecCtrl).Assembly.GetType("FlightRecPlugin.Properties.Settings").GetProperty("callsign");
    static object Reglages() =>
        typeof(FlightRecCtrl).Assembly.GetType("FlightRecPlugin.Properties.Settings")
            .GetProperty("Default", BindingFlags.Public | BindingFlags.Static).GetValue(null);

    /// <summary>
    /// Vrai FlightRecCtrl, indicatif TST0001, avions F-TSTA (sélectionné) et F-TSTB.
    /// Décollage : UpdatePlaneStatus(1). Puis <paramref name="entreDeux"/> modifie l'écran
    /// (sélection, indicatif) sans déclencher les événements, puis fin de vol : UpdatePlaneStatus(0).
    /// Rend le dernier corps reçu par le site (null = aucun flying=0 reçu).
    /// </summary>
    static string ParcoursCtrl(Action<ComboBox, TextBox, Avion> entreDeux, bool decollage = true, string fin = "UpdatePlaneStatus0")
    {
        DelaiCourt();
        object reg = Reglages();
        var prop = ReglageCallsign();
        string origine = (string)prop.GetValue(reg);
        prop.SetValue(reg, "TST0001"); // en mémoire seulement, jamais Save()
        Form f = null;
        try
        {
            using (var site = new FauxSite())
            {
                var ctrl = new FlightRecCtrl();
                var sd = new simData("http://127.0.0.1:" + site.Port + "/", Port());
                var a = new Avion { Immat = "F-TSTA", Type = "Monomoteur", ControleAFaire = 0 };
                var b = new Avion { Immat = "F-TSTB", Type = "Monomoteur", ControleAFaire = 0 };
                sd.avions.Add(a); sd.avions.Add(b);
                typeof(FlightRecCtrl).GetField("data", I).SetValue(ctrl, sd);
                f = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000), ShowInTaskbar = false, Size = new Size(800, 700) };
                f.Controls.Add(ctrl);
                f.Show();
                Application.DoEvents();
                var cbImmat = (ComboBox)typeof(FlightRecCtrl).GetField("cbImmat", I).GetValue(ctrl);
                var tb = (TextBox)typeof(FlightRecCtrl).GetField("tbCallsign", I).GetValue(ctrl);
                var h = (EventHandler)Delegate.CreateDelegate(typeof(EventHandler), ctrl, "CbImmat_SelectedIndexChanged");
                cbImmat.SelectedIndexChanged -= h;
                cbImmat.Items.Add(a); cbImmat.Items.Add(b);
                cbImmat.SelectedItem = a;
                var maj = typeof(FlightRecCtrl).GetMethod("UpdatePlaneStatus");

                if (decollage)
                {
                    maj.Invoke(ctrl, new object[] { 1, null });
                    Attendre(() => site.Nb >= 1, 4000);
                    Attendre(() => false, 300); // laisser finir la suite de l'envoi (fil de l'interface)
                }
                int avant = site.Nb;
                entreDeux(cbImmat, tb, b);
                if (fin == "tick")
                    typeof(FlightRecCtrl).GetMethod("updatePlaneStatusTimer_Tick", I).Invoke(ctrl, new object[] { null, EventArgs.Empty });
                else
                    maj.Invoke(ctrl, new object[] { 0, null });
                Attendre(() => site.Nb > avant, 3000);
                Attendre(() => false, 300);
                string dernier = site.Nb > avant ? site.Dernier : null;
                try { ctrl.Dispose(); } catch { }
                return dernier;
            }
        }
        finally
        {
            prop.SetValue(reg, origine);
            try { f?.Close(); f?.Dispose(); } catch { }
        }
    }

    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("== 35. Statut « en vol » envoyé au site : la libération de l'avion (flying=0) ne doit pas se perdre ==");
        DelaiCourt();

        void Cas(string code, string libelle, Func<(bool ok, string detail)> f)
        {
            try { var r = f(); check(r.ok, code + " " + libelle + " [" + r.detail + "]"); }
            catch (Exception ex) { check(false, code + " " + libelle + " (exception " + (ex.InnerException ?? ex).Message + ")"); }
        }

        // a. Course réelle : la mise à jour périodique (flying=1, toutes les 30 s) est encore en cours
        //    quand le moteur s'arrête. Avant : le flying=0 était jeté (« already in progress »).
        Cas("35a", "flying=0 pendant un flying=1 en cours : il attend son tour et arrive au site, en dernier", () =>
        {
            using (var site = new FauxSite { Reponse = n => (200, n == 0 ? 1000 : 0) })
            {
                var sd = new simData("http://127.0.0.1:" + site.Port + "/", Port());
                var t1 = Envoyer(sd, 1);
                Attendre(() => site.Nb >= 1, 3000);
                var t0 = Envoyer(sd, 0);
                bool fini = Task.WaitAll(new Task[] { t1, t0 }, 10000);
                return (fini && t0.Result && site.Nb == 2 && Champ(site.Dernier, "flying") == "0",
                        "reçus=" + site.Nb + ", dernier flying=" + Champ(site.Dernier, "flying") + ", résultat flying=0=" + (fini ? t0.Result.ToString() : "?"));
            }
        });

        // b. Erreur du site (500) : l'envoi n'est pas un succès. Avant : true quel que soit le code.
        Cas("35b", "réponse HTTP 500 à un flying=1 : UpdatePlaneStatus rend false", () =>
        {
            using (var site = new FauxSite { Reponse = n => (500, 0) })
            {
                var sd = new simData("http://127.0.0.1:" + site.Port + "/", Port());
                var t = Envoyer(sd, 1);
                bool fini = t.Wait(10000);
                return (fini && !t.Result && site.Nb == 1, "résultat=" + (fini ? t.Result.ToString() : "?") + ", reçus=" + site.Nb);
            }
        });

        // c. Erreur passagère du site sur la libération : nouvel essai.
        Cas("35c", "flying=0 : 500 puis 200 : nouvel essai, libération réussie", () =>
        {
            using (var site = new FauxSite { Reponse = n => (n == 0 ? 500 : 200, 0) })
            {
                var sd = new simData("http://127.0.0.1:" + site.Port + "/", Port());
                var t = Envoyer(sd, 0);
                bool fini = t.Wait(10000);
                return (fini && t.Result && site.Nb == 2, "résultat=" + (fini ? t.Result.ToString() : "?") + ", reçus=" + site.Nb);
            }
        });

        // d. Erreur durable : 3 essais au plus, puis false.
        Cas("35d", "flying=0 : 500 à chaque fois : 3 essais, puis false", () =>
        {
            using (var site = new FauxSite { Reponse = n => (500, 0) })
            {
                var sd = new simData("http://127.0.0.1:" + site.Port + "/", Port());
                var t = Envoyer(sd, 0);
                bool fini = t.Wait(10000);
                return (fini && !t.Result && site.Nb == 3, "résultat=" + (fini ? t.Result.ToString() : "?") + ", reçus=" + site.Nb);
            }
        });

        // e. Jeton refusé (401, cas réel du 01/12) : réessayer ne sert à rien ; false (avant : true).
        Cas("35e", "flying=0 refusé en 401 : un seul envoi, résultat false", () =>
        {
            using (var site = new FauxSite { Reponse = n => (401, 0) })
            {
                var sd = new simData("http://127.0.0.1:" + site.Port + "/", Port());
                var t = Envoyer(sd, 0);
                bool fini = t.Wait(10000);
                return (fini && !t.Result && site.Nb == 1, "résultat=" + (fini ? t.Result.ToString() : "?") + ", reçus=" + site.Nb);
            }
        });

        // f. Non-régression : un flying=1 périodique qui tombe pendant un autre envoi est sauté
        //    (il sera renvoyé 30 s plus tard), il ne s'empile pas.
        Cas("35f", "flying=1 pendant un envoi en cours : sauté (false), un seul reçu", () =>
        {
            using (var site = new FauxSite { Reponse = n => (200, n == 0 ? 800 : 0) })
            {
                var sd = new simData("http://127.0.0.1:" + site.Port + "/", Port());
                var t1 = Envoyer(sd, 1);
                Attendre(() => site.Nb >= 1, 3000);
                var t2 = Envoyer(sd, 1);
                bool fini = Task.WaitAll(new Task[] { t1, t2 }, 10000);
                Attendre(() => false, 200);
                return (fini && t1.Result && !t2.Result && site.Nb == 1, "reçus=" + site.Nb + ", 2e=" + (fini ? t2.Result.ToString() : "?"));
            }
        });

        // g. Parcours ACARS normal : décollage puis fin de vol, même avion : libération de F-TSTA par TST0001.
        Cas("35g", "ACARS : décollage puis fin de vol sans rien changer : flying=0 pour F-TSTA, TST0001", () =>
        {
            string d = ParcoursCtrl((cb, tb, b) => { });
            return (Champ(d, "flying") == "0" && Champ(d, "plane") == "F-TSTA" && Champ(d, "callsign") == "TST0001",
                    d == null ? "rien reçu" : "plane=" + Champ(d, "plane") + ", callsign=" + Champ(d, "callsign"));
        });

        // h. Plus aucun avion sélectionné à la fin du vol (combo rechargée) : avant, rien n'était envoyé.
        Cas("35h", "ACARS : sélection vidée avant la fin du vol : flying=0 quand même pour F-TSTA", () =>
        {
            string d = ParcoursCtrl((cb, tb, b) => { cb.SelectedItem = null; });
            return (Champ(d, "flying") == "0" && Champ(d, "plane") == "F-TSTA",
                    d == null ? "rien reçu" : "plane=" + Champ(d, "plane"));
        });

        // i. Autre avion sélectionné à la fin du vol : c'est l'avion déclaré en vol qu'il faut libérer.
        Cas("35i", "ACARS : F-TSTB sélectionné avant la fin du vol : flying=0 pour F-TSTA, pas F-TSTB", () =>
        {
            string d = ParcoursCtrl((cb, tb, b) => { cb.SelectedItem = b; });
            return (Champ(d, "flying") == "0" && Champ(d, "plane") == "F-TSTA",
                    d == null ? "rien reçu" : "plane=" + Champ(d, "plane"));
        });

        // j. Indicatif devenu invalide dans la zone de texte : la libération part avec celui du décollage.
        Cas("35j", "ACARS : indicatif changé en « ts » avant la fin du vol : flying=0 avec TST0001", () =>
        {
            string d = ParcoursCtrl((cb, tb, b) => { tb.Text = "ts"; });
            return (Champ(d, "flying") == "0" && Champ(d, "callsign") == "TST0001",
                    d == null ? "rien reçu" : "callsign=" + Champ(d, "callsign"));
        });

        // k. Non-régression : sans vol déclaré, flying=0 (fermeture, reset) vise l'avion sélectionné.
        Cas("35k", "ACARS : aucun décollage, F-TSTB sélectionné : flying=0 pour F-TSTB", () =>
        {
            string d = ParcoursCtrl((cb, tb, b) => { cb.SelectedItem = b; }, decollage: false);
            return (Champ(d, "flying") == "0" && Champ(d, "plane") == "F-TSTB",
                    d == null ? "rien reçu" : "plane=" + Champ(d, "plane"));
        });

        // m. Minuteur de 30 s (ne tourne que pendant un vol) alors que le premier flying=1 n'a pas été
        //    accepté : avant, il envoyait flying=0 toutes les 30 s pendant tout le vol.
        Cas("35m", "ACARS : tick du minuteur sans flying=1 accepté avant : il envoie flying=1", () =>
        {
            string d = ParcoursCtrl((cb, tb, b) => { }, decollage: false, fin: "tick");
            return (Champ(d, "flying") == "1" && Champ(d, "plane") == "F-TSTA",
                    d == null ? "rien reçu" : "flying=" + Champ(d, "flying") + ", plane=" + Champ(d, "plane"));
        });

        // l. Liste d'avions vide au rafraîchissement de la flotte : le verrou restait pris pour toujours
        //    et plus aucun statut ne partait (avant). En dernier : sur l'ancien code, il bloque la suite.
        Cas("35l", "rafraîchissement de flotte avec liste vide, puis flying=0 : il arrive au site", () =>
        {
            using (var site = new FauxSite())
            {
                var sd = new simData("http://127.0.0.1:" + site.Port + "/", Port());
                sd.UpdatePlaneFromSheet(); // avions.Count == 0
                var t = Envoyer(sd, 0);
                bool fini = t.Wait(10000);
                return (fini && t.Result && site.Nb == 1, "résultat=" + (fini ? t.Result.ToString() : "?") + ", reçus=" + site.Nb);
            }
        });
    }
}
