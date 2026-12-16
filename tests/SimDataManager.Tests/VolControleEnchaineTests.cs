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
/// Section 44 (16/12/2026) : vol suivant sur l'avion qui vient de faire son vol de contrôle.
/// Cas réel (log de SKY2802, F-ONCR) : vol de contrôle accepté par le site (controle_a_faire = 0
/// côté site), « Reset flight », deuxième vol sur le même avion : la mission de contrôle était
/// toujours choisie et le site a refusé le vol (« Mission de contrôle non autorisée »).
/// Causes : le flag n'était jamais relu (ni après l'envoi, ni par le rafraîchissement de la
/// flotte), et la remise à zéro ne vidait pas la mission (cbMission.Text = "" sur une DropDownList).
/// Avions fictifs (F-TST*). Membres nouveaux atteints par réflexion : le fichier compile aussi
/// sur l'ancien code (rouge avant vert).
/// </summary>
static class VolControleEnchaineTests
{
    const BindingFlags I = BindingFlags.NonPublic | BindingFlags.Instance;

    static List<Mission> Missions() => new List<Mission>
    {
        new Mission { Libelle = "Convoyage", Active = 1, EstControle = 0, TypesAutorises = "*" },
        new Mission { Libelle = "Lignes Régulières", Active = 2, EstControle = 0, TypesAutorises = "*" },
        new Mission { Libelle = "Loisir", Active = 1, EstControle = 0, TypesAutorises = "*" },
        new Mission { Libelle = "Mission De Contrôle", Active = 1, EstControle = 1, TypesAutorises = "*" },
    };

    static int Port()
    {
        var env = Environment.GetEnvironmentVariable("SIMBRIDGE_TEST_PORT");
        return int.TryParse(env, out var p) ? p + 7 : 49202;
    }

    /// <summary>Faux site : même corps (JSON) à chaque requête.</summary>
    sealed class FauxSiteJson : IDisposable
    {
        readonly TcpListener _l = new TcpListener(IPAddress.Loopback, 0);
        public volatile string Corps = "{}";
        public int Nb;
        public int Port => ((IPEndPoint)_l.LocalEndpoint).Port;
        volatile bool _fin;
        public FauxSiteJson()
        {
            _l.Start();
            new Thread(() =>
            {
                while (!_fin)
                {
                    TcpClient c;
                    try { c = _l.AcceptTcpClient(); } catch { return; }
                    new Thread(() => Servir(c)) { IsBackground = true }.Start();
                }
            }) { IsBackground = true }.Start();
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
                        if (n >= h + 4 + len) break;
                    }
                    var corps = Encoding.UTF8.GetBytes(Corps);
                    var rep = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " + corps.Length + "\r\nConnection: close\r\n\r\n");
                    s.Write(rep, 0, rep.Length);
                    s.Write(corps, 0, corps.Length);
                    Interlocked.Increment(ref Nb);
                }
            }
            catch { }
        }
        public void Dispose() { _fin = true; try { _l.Stop(); } catch { } }
    }

    /// <summary>Flotte au format de api_getFlotte.php (controle_a_faire en chaîne, comme le site).</summary>
    static string Flotte(string immat, int controle) =>
        "{\"success\":true,\"immats\":[{\"immat\":\"" + immat + "\",\"categorie\":\"Monomoteur\",\"fleet_type\":\"DHC6\",\"etat\":\"100\",\"en_vol\":\"0\"," +
        "\"reservee\":\"0\",\"reserved_by\":\"\",\"status\":\"0\",\"controle_a_faire\":\"" + controle + "\"}]}";

    static bool Attendre(Func<bool> cond, int ms)
    {
        var limite = DateTime.Now.AddMilliseconds(ms);
        while (DateTime.Now < limite) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(10); }
        return cond();
    }

    /// <summary>
    /// Vrai FlightRecCtrl dans une fenêtre, un avion choisi, missions chargées comme au lancement.
    /// Avion en contrôle : état laissé par CbImmat_SelectedIndexChanged (liste réduite à la mission
    /// de contrôle, choisie, combo bloquée), reproduit à la main pour ne pas dépendre du réseau.
    /// </summary>
    sealed class Banc : IDisposable
    {
        public FlightRecCtrl Ctrl; public ComboBox CbMission, CbImmat; public Form F; public simData Data;
        public Avion Avion;
        readonly SynchronizationContext _contexteAvant = SynchronizationContext.Current;
        public Banc(Avion avion, string baseUrl = "https://site.invalid/")
        {
            Avion = avion;
            Ctrl = new FlightRecCtrl();
            Data = new simData(baseUrl, Port());
            typeof(simData).GetField("sessionToken", I).SetValue(Data, "jeton-test");
            Data.missions.AddRange(Missions());
            Data.avions.Add(avion);
            typeof(FlightRecCtrl).GetField("data", I).SetValue(Ctrl, Data);
            CbMission = (ComboBox)typeof(FlightRecCtrl).GetField("cbMission", I).GetValue(Ctrl);
            CbImmat = (ComboBox)typeof(FlightRecCtrl).GetField("cbImmat", I).GetValue(Ctrl);
            F = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000), ShowInTaskbar = false, Size = new Size(800, 700) };
            F.Controls.Add(Ctrl);
            F.Show();
            Ctrl.Enabled = true; // comme à la fin de init() : sinon toute combo se lit Enabled=false
            Application.DoEvents();
            var h =(EventHandler)Delegate.CreateDelegate(typeof(EventHandler), Ctrl, "CbImmat_SelectedIndexChanged");
            CbImmat.SelectedIndexChanged -= h;
            CbImmat.Items.Add(avion);
            CbImmat.SelectedItem = avion;
            CbImmat.SelectedIndexChanged += h;
            typeof(FlightRecCtrl).GetMethod("RemplirComboMissions", I).Invoke(Ctrl, null);
            typeof(FlightRecCtrl).GetMethod("ApplyMissionInitiale", I).Invoke(Ctrl, null);
            if (avion.ControleAFaire == 1)
            {
                var controle = CbMission.Items.Cast<Mission>().Where(m => m.EstControle == 1).ToArray();
                CbMission.Items.Clear();
                CbMission.Items.AddRange(controle);
                CbMission.SelectedItem = controle[0];
                CbMission.Enabled = false;
            }
            Application.DoEvents();
        }
        public Mission MissionChoisie => CbMission.SelectedItem as Mission;
        public bool EstControle => (bool)typeof(FlightRecCtrl).GetProperty("MissionCouranteEstControle", I).GetValue(Ctrl);
        public string Etat => "mission='" + CbMission.Text + "', liste=" + CbMission.Items.Count + ", modifiable=" + CbMission.Enabled + ", flag=" + Avion.ControleAFaire;

        /// <summary>Suite de saveFlight() quand le site a accepté le vol, puis remise à zéro.</summary>
        public void VolAccepte(string immat, string mission)
        {
            var m = typeof(FlightRecCtrl).GetMethod("ApresVolAccepte", I);
            m?.Invoke(Ctrl, new object[] { immat, mission }); // absent sur l'ancien code
            Reset();
        }
        public void Reset()
        {
            typeof(FlightRecCtrl).GetMethod("resetFlight", I).Invoke(Ctrl, new object[] { true });
            Application.DoEvents();
        }
        /// <summary>Tick du rafraîchissement de la flotte (au sol, moteurs arrêtés).</summary>
        public void TickFlotte()
        {
            Ctrl.onGround = true;
            typeof(FlightRecCtrl).GetField("atLeastOneEngineFiring", I).SetValue(Ctrl, false);
            // dans SimAddon, le tick tourne sur le fil de l'interface et la suite de son await y
            // revient (contexte WinForms) : même chose ici, la suite est traitée par Attendre (DoEvents)
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            typeof(FlightRecCtrl).GetMethod("timerUpdateFleetStatus_Tick", I).Invoke(Ctrl, new object[] { null, EventArgs.Empty });
        }
        public void Etape(string nom)
        {
            var t = typeof(FlightRecCtrl).GetNestedType("STATE", BindingFlags.NonPublic);
            typeof(FlightRecCtrl).GetField("currentState", I).SetValue(Ctrl, Enum.Parse(t, nom));
        }
        public void Dispose()
        {
            try { F.Close(); F.Dispose(); } catch { }
            SynchronizationContext.SetSynchronizationContext(_contexteAvant);
        }
    }

    /// <summary>Relecture de la flotte attendue en traitant les messages (pas de Wait() bloquant).</summary>
    static void Relire(simData sd)
    {
        var t = (Task)typeof(simData).GetMethod("UpdatePlaneFromSheet").Invoke(sd, null);
        Attendre(() => t.IsCompleted, 5000);
    }

    /// <summary>
    /// Vol de contrôle sur F-TSTC envoyé par le vrai saveFlight() ; la fenêtre d'envoi (modale)
    /// est fermée avec <paramref name="reponse"/> par un timer, comme le ferait le pilote ou le
    /// retour du site. Faux site local (flotte, statut en vol) ; planesdb.json dans un dossier temporaire.
    /// </summary>
    static (bool, string) EnvoiReel(DialogResult reponse, Func<Banc, (bool, string)> verifier)
    {
        string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "simaddon-tests-44-" + Guid.NewGuid().ToString("N"));
        LocalPlanesDB.SetStorageFolderForTests(tmp);
        using (var site = new FauxSiteJson { Corps = Flotte("F-TSTC", 1) })
        using (var b = new Banc(new Avion { Immat = "F-TSTC", Type = "Monomoteur", ControleAFaire = 1 }, "http://127.0.0.1:" + site.Port))
        {
            ((TextBox)typeof(FlightRecCtrl).GetField("tbCallsign", I).GetValue(b.Ctrl)).Text = "TST0001";
            bool fenetreVue = false;
            var minuteur = new System.Windows.Forms.Timer { Interval = 50 };
            minuteur.Tick += (s, e) =>
            {
                foreach (Form f in Application.OpenForms)
                    if (f is SaveFlightDialog d)
                    {
                        fenetreVue = true;
                        minuteur.Stop();
                        if (d.Mission != "Mission De Contrôle") { d.DialogResult = DialogResult.Cancel; return; }
                        d.DialogResult = reponse;
                        return;
                    }
            };
            minuteur.Start();
            var t = (Task<bool>)typeof(FlightRecCtrl).GetMethod("saveFlight", I).Invoke(b.Ctrl, null);
            Attendre(() => t.IsCompleted, 10000);
            minuteur.Stop(); minuteur.Dispose();
            Application.DoEvents();
            if (!fenetreVue) return (false, "fenêtre d'envoi jamais ouverte (" + b.Etat + ")");
            var r = verifier(b);
            return (r.Item1, r.Item2 + ", saveFlight=" + (t.IsCompleted ? t.Result.ToString() : "non terminé"));
        }
    }

    static Avion AppelControleEffectue(List<Avion> avions, string immat, string mission)
    {
        var m = typeof(Avion).GetMethod("ControleEffectue", BindingFlags.Public | BindingFlags.Static);
        if (m == null) throw new Exception("Avion.ControleEffectue absent");
        return (Avion)m.Invoke(null, new object[] { avions, immat, mission, Missions() });
    }

    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("== 44. Vol suivant sur l'avion qui vient de faire son vol de contrôle (SKY2802, F-ONCR) ==");

        void Cas(string code, string libelle, Func<(bool ok, string detail)> f)
        {
            try { var r = f(); check(r.ok, code + " " + libelle + " [" + r.detail + "]"); }
            catch (Exception ex) { check(false, code + " " + libelle + " (exception " + (ex.InnerException ?? ex).Message + ")"); }
        }

        // a-d. Règle pure : quand lever le flag localement après un vol accepté.
        Cas("44a", "vol de contrôle accepté : l'avion n'a plus de contrôle à faire", () =>
        {
            var avions = new List<Avion> { new Avion { Immat = "F-TSTC", ControleAFaire = 1 }, new Avion { Immat = "F-TSTD", ControleAFaire = 1 } };
            var r = AppelControleEffectue(avions, "F-TSTC", "Mission De Contrôle");
            return (r != null && r.Immat == "F-TSTC" && avions[0].ControleAFaire == 0 && avions[1].ControleAFaire == 1,
                    "F-TSTC=" + avions[0].ControleAFaire + ", F-TSTD (autre avion)=" + avions[1].ControleAFaire);
        });
        Cas("44b", "vol accepté avec une autre mission : flag inchangé", () =>
        {
            var avions = new List<Avion> { new Avion { Immat = "F-TSTC", ControleAFaire = 1 } };
            var r = AppelControleEffectue(avions, "F-TSTC", "Convoyage");
            return (r == null && avions[0].ControleAFaire == 1, "flag=" + avions[0].ControleAFaire);
        });
        Cas("44c", "avion sans contrôle à faire, immat inconnue ou vide : rien ne change", () =>
        {
            var avions = new List<Avion> { new Avion { Immat = "F-TSTA", ControleAFaire = 0 } };
            bool ok = AppelControleEffectue(avions, "F-TSTA", "Mission De Contrôle") == null
                   && AppelControleEffectue(avions, "F-TSTZ", "Mission De Contrôle") == null
                   && AppelControleEffectue(avions, "", "Mission De Contrôle") == null
                   && AppelControleEffectue(avions, "F-TSTA", "") == null;
            return (ok && avions[0].ControleAFaire == 0, "flag=" + avions[0].ControleAFaire);
        });

        // d-e. Relecture de la flotte : le flag suit le site, dans les deux sens.
        Cas("44d", "rafraîchissement de la flotte : flag levé par le site (vol de contrôle validé) relu", () =>
        {
            using (var site = new FauxSiteJson { Corps = Flotte("F-TSTC", 0) })
            {
                var sd = new simData("http://127.0.0.1:" + site.Port, Port());
                typeof(simData).GetField("sessionToken", I).SetValue(sd, "jeton-test");
                sd.avions.Add(new Avion { Immat = "F-TSTC", Type = "Monomoteur", ControleAFaire = 1 });
                Relire(sd);
                return (sd.avions[0].ControleAFaire == 0, "flag après relecture=" + sd.avions[0].ControleAFaire);
            }
        });
        Cas("44e", "rafraîchissement de la flotte : flag posé par le site (sortie de maintenance) relu", () =>
        {
            using (var site = new FauxSiteJson { Corps = Flotte("F-TSTC", 1) })
            {
                var sd = new simData("http://127.0.0.1:" + site.Port, Port());
                typeof(simData).GetField("sessionToken", I).SetValue(sd, "jeton-test");
                sd.avions.Add(new Avion { Immat = "F-TSTC", Type = "Monomoteur", ControleAFaire = 0 });
                Relire(sd);
                return (sd.avions[0].ControleAFaire == 1, "flag après relecture=" + sd.avions[0].ControleAFaire);
            }
        });
        Cas("44f", "avion relu avec la liste filtrée par mission : flag repris dans la flotte", () =>
        {
            var sd = new simData("https://site.invalid/", Port());
            sd.avions.Add(new Avion { Immat = "F-TSTC", ControleAFaire = 1 });
            sd.AvionsDeLaFlotte(new List<Avion> { new Avion { Immat = "F-TSTC", ControleAFaire = 0 } });
            return (sd.avions[0].ControleAFaire == 0, "flag=" + sd.avions[0].ControleAFaire);
        });

        // g. Le parcours de SKY2802, dans le vrai contrôle.
        Cas("44g", "SKY2802 : vol de contrôle accepté puis reset : plus de mission de contrôle, liste complète et modifiable", () =>
        {
            using (var b = new Banc(new Avion { Immat = "F-TSTC", Type = "Monomoteur", ControleAFaire = 1 }))
            {
                if (!b.EstControle || b.CbMission.Enabled) return (false, "départ inattendu : " + b.Etat);
                b.VolAccepte("F-TSTC", "Mission De Contrôle");
                bool ok = b.MissionChoisie == null && !b.EstControle && b.CbMission.Text == ""
                       && b.CbMission.Enabled && b.CbMission.Items.Count == Missions().Count && b.Avion.ControleAFaire == 0;
                return (ok, b.Etat);
            }
        });

        // h. Reset seul, flag déjà relu à 0 par le rafraîchissement : la mission est vidée.
        Cas("44h", "reset avec la mission de contrôle sur un avion qui n'en a plus besoin : mission vidée", () =>
        {
            using (var b = new Banc(new Avion { Immat = "F-TSTC", Type = "Monomoteur", ControleAFaire = 1 }))
            {
                b.Avion.ControleAFaire = 0; // relu sur le site
                b.Reset();
                return (b.MissionChoisie == null && !b.EstControle && b.CbMission.Enabled && b.CbMission.Items.Count == Missions().Count, b.Etat);
            }
        });

        // i. Reset d'un avion toujours en contrôle (vol de contrôle abandonné) : avant le 16/12/2026,
        // la combo redevenait modifiable, le pilote pouvait choisir une mission que le site refuse.
        Cas("44i", "reset d'un avion toujours en attente de contrôle : mission de contrôle gardée et bloquée", () =>
        {
            using (var b = new Banc(new Avion { Immat = "F-TSTC", Type = "Monomoteur", ControleAFaire = 1 }))
            {
                b.Reset();
                return (b.EstControle && !b.CbMission.Enabled, b.Etat);
            }
        });

        // j. Non-régression : avion normal, mission choisie par le pilote, reset : mission non imposée.
        Cas("44j", "reset d'un avion normal : pas de mission de contrôle, combo modifiable", () =>
        {
            using (var b = new Banc(new Avion { Immat = "F-TSTA", Type = "Monomoteur", ControleAFaire = 0 }))
            {
                b.Reset();
                return (!b.EstControle && b.CbMission.Enabled && b.CbMission.Items.Count == Missions().Count, b.Etat);
            }
        });

        // k-m. Rafraîchissement de la flotte pendant que SimAddon est ouvert.
        Cas("44k", "flag levé sur le site (vol validé ailleurs), relu au sol : mission de contrôle retirée", () =>
        {
            using (var site = new FauxSiteJson { Corps = Flotte("F-TSTC", 0) })
            using (var b = new Banc(new Avion { Immat = "F-TSTC", Type = "Monomoteur", ControleAFaire = 1 }, "http://127.0.0.1:" + site.Port))
            {
                b.Etape("WAITING");
                b.TickFlotte();
                Attendre(() => b.MissionChoisie == null && b.CbMission.Enabled, 5000);
                return (b.MissionChoisie == null && b.CbMission.Enabled && b.Avion.ControleAFaire == 0, b.Etat);
            }
        });
        Cas("44l", "flag posé sur le site (sortie de maintenance), relu au sol : mission de contrôle imposée", () =>
        {
            using (var site = new FauxSiteJson { Corps = Flotte("F-TSTC", 1) })
            using (var b = new Banc(new Avion { Immat = "F-TSTC", Type = "Monomoteur", ControleAFaire = 0 }, "http://127.0.0.1:" + site.Port))
            {
                b.Etape("WAITING");
                b.TickFlotte();
                Attendre(() => b.EstControle && !b.CbMission.Enabled, 5000);
                return (b.EstControle && !b.CbMission.Enabled && b.Avion.ControleAFaire == 1, b.Etat);
            }
        });
        // n-o. Le vrai saveFlight() (branchement de ApresVolAccepte) : la fenêtre d'envoi est fermée
        // par le test, OK = vol accepté par le site, Cancel = vol refusé par le site ou envoi annulé.
        Cas("44n", "vrai envoi (saveFlight) d'un vol de contrôle accepté : flag levé, mission retirée", () =>
            EnvoiReel(DialogResult.OK, b =>
                (b.Avion.ControleAFaire == 0 && b.MissionChoisie == null && !b.EstControle && b.CbMission.Enabled
                 && b.CbMission.Items.Count == Missions().Count, b.Etat)));
        Cas("44o", "vrai envoi refusé par le site ou annulé : flag gardé, mission de contrôle gardée et bloquée", () =>
            EnvoiReel(DialogResult.Cancel, b =>
                (b.Avion.ControleAFaire == 1 && b.EstControle && !b.CbMission.Enabled, b.Etat)));

        Cas("44m", "flag changé pendant un vol pas encore envoyé : mission inchangée", () =>
        {
            using (var site = new FauxSiteJson { Corps = Flotte("F-TSTC", 0) })
            using (var b = new Banc(new Avion { Immat = "F-TSTC", Type = "Monomoteur", ControleAFaire = 1 }, "http://127.0.0.1:" + site.Port))
            {
                b.Etape("TAXIING");
                b.TickFlotte();
                Attendre(() => b.Avion.ControleAFaire == 0, 5000);
                Attendre(() => false, 200);
                return (b.Avion.ControleAFaire == 0 && b.EstControle, b.Etat);
            }
        });
    }
}
