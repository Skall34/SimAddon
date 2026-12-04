using System;
using System.Collections.Generic;
using System.Drawing;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using FlightRecPlugin;
using SimDataManager;

/// <summary>
/// Section 33 (testeur, 04/12/2026) : parcours réels de l'indicatif dans le vrai FlightRecCtrl,
/// jusqu'à la requête HTTP envoyée au site (api_update_status.php, capturée par un faux site local).
/// Le réglage callsign est posé EN MÉMOIRE seulement (jamais Settings.Save, jamais SaveCallSign) et
/// remis à sa valeur d'origine à la fin. Indicatifs fictifs TST*.
/// Appels par réflexion : le fichier compile aussi sur l'ancien code (rouge avant vert).
/// </summary>
static class IndicatifParcoursTests
{
    const BindingFlags I = BindingFlags.NonPublic | BindingFlags.Instance;

    /// <summary>Faux site : accepte les connexions, garde le corps des POST, répond 200 « OK ».</summary>
    sealed class FauxSite : IDisposable
    {
        readonly TcpListener _l = new TcpListener(IPAddress.Loopback, 0);
        public readonly List<string> Corps = new List<string>();
        public int Port => ((IPEndPoint)_l.LocalEndpoint).Port;
        volatile bool _fin;
        public FauxSite()
        {
            _l.Start();
            new Thread(Boucle) { IsBackground = true }.Start();
        }
        void Boucle()
        {
            while (!_fin)
            {
                try
                {
                    using (var c = _l.AcceptTcpClient())
                    using (var s = c.GetStream())
                    {
                        s.ReadTimeout = 3000;
                        var buf = new byte[65536]; int n = 0;
                        string txt = "";
                        while (true)
                        {
                            int r = s.Read(buf, n, buf.Length - n); if (r <= 0) break; n += r;
                            txt = Encoding.UTF8.GetString(buf, 0, n);
                            int h = txt.IndexOf("\r\n\r\n");
                            if (h < 0) continue;
                            int len = 0;
                            foreach (var ligne in txt.Substring(0, h).Split("\r\n"))
                                if (ligne.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                                    len = int.Parse(ligne.Substring(15).Trim());
                            if (n >= h + 4 + len) { lock (Corps) Corps.Add(txt.Substring(0, h).Split("\r\n")[0] + "|" + txt.Substring(h + 4)); break; }
                        }
                        var rep = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: 2\r\nConnection: close\r\n\r\nOK");
                        s.Write(rep, 0, rep.Length);
                    }
                }
                catch { if (_fin) return; }
            }
        }
        public void Dispose() { _fin = true; try { _l.Stop(); } catch { } }
    }

    static int Port()
    {
        var env = Environment.GetEnvironmentVariable("SIMBRIDGE_TEST_PORT");
        return int.TryParse(env, out var p) ? p + 2 : 49197;
    }

    static PropertyInfo ReglageCallsign()
    {
        Type t = typeof(FlightRecCtrl).Assembly.GetType("FlightRecPlugin.Properties.Settings");
        return t.GetProperty("callsign");
    }
    static object Reglages() =>
        typeof(FlightRecCtrl).Assembly.GetType("FlightRecPlugin.Properties.Settings")
            .GetProperty("Default", BindingFlags.Public | BindingFlags.Static).GetValue(null);

    /// <summary>
    /// Lance un FlightRecCtrl avec le réglage <paramref name="reglage"/> (comme au démarrage : la zone
    /// de texte reçoit le réglage), puis le pilote tape <paramref name="saisie"/> (null = ne touche à rien)
    /// SANS cliquer « Apply », puis le décollage appelle UpdatePlaneStatus(1).
    /// Rend le champ callsign envoyé au site (null = aucune requête) et la couleur du voyant.
    /// </summary>
    static (string envoye, Color voyant, string texteZone) Parcours(string reglage, string saisie)
    {
        object reg = Reglages();
        var prop = ReglageCallsign();
        string origine = (string)prop.GetValue(reg);
        prop.SetValue(reg, reglage); // en mémoire seulement, jamais Save()
        Form f = null;
        try
        {
            using (var site = new FauxSite())
            {
                var ctrl = new FlightRecCtrl(); // le constructeur copie le réglage dans tbCallsign
                var sd = new simData("http://127.0.0.1:" + site.Port + "/", Port());
                var avion = new Avion { Immat = "F-TSTI", Type = "Monomoteur", ControleAFaire = 0 };
                sd.avions.Add(avion);
                typeof(FlightRecCtrl).GetField("data", I).SetValue(ctrl, sd);
                f = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000), ShowInTaskbar = false, Size = new Size(800, 700) };
                f.Controls.Add(ctrl);
                f.Show();
                Application.DoEvents();
                var cbImmat = (ComboBox)typeof(FlightRecCtrl).GetField("cbImmat", I).GetValue(ctrl);
                var h = (EventHandler)Delegate.CreateDelegate(typeof(EventHandler), ctrl, "CbImmat_SelectedIndexChanged");
                cbImmat.SelectedIndexChanged -= h;
                cbImmat.Items.Add(avion);
                cbImmat.SelectedItem = avion;
                cbImmat.SelectedIndexChanged += h;
                var tb = (TextBox)typeof(FlightRecCtrl).GetField("tbCallsign", I).GetValue(ctrl);
                if (saisie != null) tb.Text = saisie; // frappe, sans « Apply » ni Entrée

                // voyant tel que checkParameters le pose (appelé au fil des événements du vol)
                Color voyant = Color.Empty;
                try
                {
                    typeof(FlightRecCtrl).GetMethod("checkParameters", I).Invoke(ctrl, null);
                }
                catch { /* GetAircraftType sans simulateur : seul le voyant de l'indicatif nous intéresse */ }
                object led = typeof(FlightRecCtrl).GetField("ledCheckCallsign", I).GetValue(ctrl);
                voyant = (Color)led.GetType().GetProperty("Color").GetValue(led);

                typeof(FlightRecCtrl).GetMethod("UpdatePlaneStatus").Invoke(ctrl, new object[] { 1, null });
                var limite = DateTime.Now.AddSeconds(4);
                while (DateTime.Now < limite) { lock (site.Corps) if (site.Corps.Count > 0) break; Application.DoEvents(); Thread.Sleep(20); }
                // laisser finir la tâche async (updateInProgress est statique)
                var fin = DateTime.Now.AddMilliseconds(300);
                while (DateTime.Now < fin) { Application.DoEvents(); Thread.Sleep(10); }

                string envoye = null;
                lock (site.Corps)
                    foreach (var c in site.Corps)
                        if (c.Contains("api_update_status.php"))
                            foreach (var kv in c.Substring(c.IndexOf('|') + 1).Split('&'))
                                if (kv.StartsWith("callsign=")) envoye = WebUtility.UrlDecode(kv.Substring(9));
                string zone = tb.Text;
                try { ctrl.Dispose(); } catch { }
                return (envoye, voyant, zone);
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
        Console.WriteLine("== 33. Indicatif, parcours réels jusqu'à la requête au site (statut en vol) ==");

        void Cas(string code, string libelle, Func<(string envoye, Color voyant, string zone)> f, Func<(string envoye, Color voyant, string zone), bool> ok)
        {
            try
            {
                var r = f();
                check(ok(r), code + " " + libelle + " [envoyé=" + (r.envoye ?? "(rien)") + ", voyant=" + r.voyant.Name + ", zone='" + r.zone + "']");
            }
            catch (Exception ex) { check(false, code + " " + libelle + " (exception " + (ex.InnerException ?? ex).Message + ")"); }
        }

        // a. Lancement normal : réglage valide enregistré, rien touché -> statut envoyé avec cet indicatif.
        Cas("33a", "réglage TST0001, pilote ne touche à rien : statut envoyé avec TST0001",
            () => Parcours("TST0001", null), r => r.envoye == "TST0001" && r.voyant == Color.LightGreen);

        // b. Ancien réglage invalide (écrit par l'ancien SaveCallSign, qui acceptait tout) :
        //    rien d'invalide ne doit partir au site, voyant rouge.
        Cas("33b", "ancien réglage invalide « TS0001 » : aucun statut avec un indicatif invalide, voyant rouge",
            () => Parcours("TS0001", null), r => r.envoye == null && r.voyant == Color.Red);

        // c. Saisie invalide sans « Apply » (cas réel du 02/12, en fictif) : rien d'invalide ne part.
        Cas("33c", "réglage TST0001, pilote tape « ts0001 » sans Apply : pas d'indicatif invalide envoyé, voyant rouge",
            () => Parcours("TST0001", "ts0001"), r => r.envoye != "ts0001" && r.voyant == Color.Red);

        // d. Premier lancement : réglage vide, pilote tape un indicatif VALIDE sans cliquer « Apply ».
        //    Le voyant est vert ; le vol (CheckBeforeSave / SaveFlightDialog) partira avec tbCallsign.
        //    Le statut en vol doit donc partir aussi, avec le même indicatif (avant : oui).
        Cas("33d", "premier lancement, réglage vide, tape TST0002 sans Apply (voyant vert) : statut envoyé avec TST0002",
            () => Parcours("", "TST0002"), r => r.voyant == Color.LightGreen && r.envoye == "TST0002");

        // e. Changement d'indicatif sans « Apply » : statut et vol doivent porter le même indicatif
        //    (le vol part avec tbCallsign.Text ; le site exige que l'indicatif soit celui du jeton).
        Cas("33e", "réglage TST0001, tape TST0003 sans Apply (voyant vert) : statut avec TST0003, comme le vol",
            () => Parcours("TST0001", "TST0003"), r => r.voyant == Color.LightGreen && r.envoye == "TST0003");

        // f. Réglage avec espace final (possible avec l'ancien code, qui ne faisait que ToUpper).
        Cas("33f", "réglage « TST0004 » avec espace final : statut envoyé « TST0004 » sans espace",
            () => Parcours("TST0004 ", null), r => r.envoye == "TST0004");
    }
}
