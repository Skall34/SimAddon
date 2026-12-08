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
/// Section 36 (08/12/2026) : état des avions affiché dans la liste de l'ACARS.
/// Cas réel (JF, vol SKY0707 F-HYBN du 08/12) : après un vol sur réservation, l'avion reste gris
/// (« réservé ») et sa sélection est refusée (« selected plane is null »). Cause : la mission choisie
/// remplit la liste avec des copies lues sur le site ; la fin de réservation et le rafraîchissement
/// de la flotte ne mettent à jour que data.avions, jamais ces copies.
/// Faux site local, avions et indicatifs fictifs (F-TST*, TST*). Membres nouveaux atteints par
/// réflexion : le fichier compile aussi sur l'ancien code (rouge avant vert).
/// </summary>
static class FlotteAffichageTests
{
    const BindingFlags I = BindingFlags.NonPublic | BindingFlags.Instance;

    /// <summary>Faux site : même corps (JSON) à chaque requête, après un délai optionnel.</summary>
    sealed class FauxSiteJson : IDisposable
    {
        readonly TcpListener _l = new TcpListener(IPAddress.Loopback, 0);
        public volatile string Corps = "{}";
        public volatile int DelaiMs = 0;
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
                    Interlocked.Increment(ref Nb);
                    if (DelaiMs > 0) Thread.Sleep(DelaiMs);
                    var corps = Encoding.UTF8.GetBytes(Corps);
                    var rep = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " + corps.Length + "\r\nConnection: close\r\n\r\n");
                    s.Write(rep, 0, rep.Length);
                    s.Write(corps, 0, corps.Length);
                }
            }
            catch { }
        }
        public void Dispose() { _fin = true; try { _l.Stop(); } catch { } }
    }

    static string Flotte(params (string immat, int enVol, int reservee, string par)[] avions) =>
        "{\"success\":true,\"immats\":[" + string.Join(",", avions.Select(a =>
            "{\"immat\":\"" + a.immat + "\",\"categorie\":\"Monomoteur\",\"fleet_type\":\"DHC6\",\"etat\":\"100\",\"en_vol\":\"" + a.enVol +
            "\",\"reservee\":\"" + a.reservee + "\",\"reserved_by\":\"" + a.par + "\",\"status\":\"0\",\"controle_a_faire\":\"0\"}")) + "]}";

    static simData NouveauSimData(FauxSiteJson site)
    {
        var sd = new simData("http://127.0.0.1:" + site.Port, Port());
        typeof(simData).GetField("sessionToken", I).SetValue(sd, "jeton-test");
        return sd;
    }

    static int Port()
    {
        var env = Environment.GetEnvironmentVariable("SIMBRIDGE_TEST_PORT");
        return int.TryParse(env, out var p) ? p + 5 : 49200;
    }

    static bool Attendre(Func<bool> cond, int ms)
    {
        var limite = DateTime.Now.AddMilliseconds(ms);
        while (DateTime.Now < limite) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(10); }
        return cond();
    }

    /// <summary>
    /// Vrai FlightRecCtrl, avions F-TSTA et F-TSTB dans data.avions (état de départ : disponibles),
    /// puis filtrage de la liste par mission (FiltrerAvionsParMissionAsync), le site répondant
    /// <paramref name="flotteSite"/>. <paramref name="suite"/> reçoit le contrôle, la liste et data.
    /// </summary>
    static (bool ok, string detail) ParcoursMission(string flotteSite, Func<FlightRecCtrl, ComboBox, simData, (bool, string)> suite)
    {
        Form f = null;
        try
        {
            using (var site = new FauxSiteJson { Corps = flotteSite })
            {
                var ctrl = new FlightRecCtrl();
                var sd = NouveauSimData(site);
                sd.avions.Add(new Avion { Immat = "F-TSTA", Type = "Monomoteur", Status = Avion.PlaneStatus.Disponible });
                sd.avions.Add(new Avion { Immat = "F-TSTB", Type = "Monomoteur", Status = Avion.PlaneStatus.Disponible });
                typeof(FlightRecCtrl).GetField("data", I).SetValue(ctrl, sd);
                f = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000), ShowInTaskbar = false, Size = new Size(800, 700) };
                f.Controls.Add(ctrl);
                f.Show();
                Application.DoEvents();
                var cb = (ComboBox)typeof(FlightRecCtrl).GetField("cbImmat", I).GetValue(ctrl);
                var h = (EventHandler)Delegate.CreateDelegate(typeof(EventHandler), ctrl, "CbImmat_SelectedIndexChanged");
                cb.SelectedIndexChanged -= h;
                var t = (Task)typeof(FlightRecCtrl).GetMethod("FiltrerAvionsParMissionAsync", I).Invoke(ctrl, new object[] { "Lignes Regulieres" });
                if (!Attendre(() => t.IsCompleted, 5000)) return (false, "filtrage non terminé");
                if (cb.Items.Count != 2) return (false, "liste : " + cb.Items.Count + " avions");
                var r = suite(ctrl, cb, sd);
                try { ctrl.Dispose(); } catch { }
                return r;
            }
        }
        finally
        {
            try { f?.Close(); f?.Dispose(); } catch { }
        }
    }

    static Avion DansLaListe(ComboBox cb, string immat) => cb.Items.Cast<Avion>().First(a => a.Immat == immat);

    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("== 36. Liste des avions de l'ACARS : l'état affiché suit la fin de réservation et le rafraîchissement ==");

        void Cas(string code, string libelle, Func<(bool ok, string detail)> f)
        {
            try { var r = f(); check(r.ok, code + " " + libelle + " [" + r.detail + "]"); }
            catch (Exception ex) { check(false, code + " " + libelle + " (exception " + (ex.InnerException ?? ex).Message + ")"); }
        }

        // a. Le cas de JF : avion réservé lu avec la mission, vol enregistré, réservation terminée.
        Cas("36a", "après la fin de la réservation, l'avion de la liste filtrée redevient disponible et sélectionnable", () =>
            ParcoursMission(Flotte(("F-TSTA", 0, 1, "TST0001"), ("F-TSTB", 0, 0, "")), (ctrl, cb, sd) =>
            {
                var avant = DansLaListe(cb, "F-TSTA").Status;
                sd.CompleteReservation("TST0001", new Reservation { Immat = "F-TSTA", DepartureIcao = "LFPO", ArrivalIcao = "LFPG" });
                var a = DansLaListe(cb, "F-TSTA");
                bool selectionnable = a.IsSelectable("TST0001", ReservationMgr.ReservationStatus.Unknown);
                return (avant == Avion.PlaneStatus.Reserved && a.Status == Avion.PlaneStatus.Disponible && selectionnable,
                        "avant=" + avant + ", après=" + a.Status + ", sélectionnable=" + selectionnable);
            }));

        // b. Les avions de la liste filtrée sont ceux de data.avions (sinon aucune mise à jour ne les atteint).
        Cas("36b", "liste filtrée par mission : mêmes objets que la flotte de SimAddon", () =>
            ParcoursMission(Flotte(("F-TSTA", 0, 0, ""), ("F-TSTB", 0, 0, "")), (ctrl, cb, sd) =>
            {
                bool memes = cb.Items.Cast<Avion>().All(a => sd.avions.Any(x => ReferenceEquals(x, a)));
                return (memes, "mêmes objets=" + memes);
            }));

        // c. L'état lu avec la mission (plus récent) est repris dans la flotte.
        Cas("36c", "état lu avec la mission repris dans la flotte (avion en vol chez un autre : réservé)", () =>
            ParcoursMission(Flotte(("F-TSTA", 0, 0, ""), ("F-TSTB", 1, 0, "")), (ctrl, cb, sd) =>
            {
                var b = sd.avions.First(a => a.Immat == "F-TSTB");
                return (b.Status == Avion.PlaneStatus.Reserved && b.EnVol == 1, "F-TSTB dans la flotte : " + b.Status + ", en_vol=" + b.EnVol);
            }));

        // d. Rafraîchissement de la flotte : on peut attendre sa fin (pour redessiner la liste ensuite).
        Cas("36d", "rafraîchissement de la flotte attendu jusqu'au bout : statut à jour à la fin", () =>
        {
            using (var site = new FauxSiteJson { Corps = Flotte(("F-TSTA", 0, 0, "")) })
            {
                var sd = NouveauSimData(site);
                sd.avions.Add(new Avion { Immat = "F-TSTA", Type = "Monomoteur", Reserved = 1, Status = Avion.PlaneStatus.Reserved });
                object r = typeof(simData).GetMethod("UpdatePlaneFromSheet").Invoke(sd, null);
                if (!(r is Task t)) return (false, "UpdatePlaneFromSheet ne rend pas de Task (on ne peut pas attendre sa fin)");
                if (!t.Wait(5000)) return (false, "non terminé");
                var a = sd.avions[0];
                return (a.Status == Avion.PlaneStatus.Disponible, "statut=" + a.Status);
            }
        });

        // e. Le verrou tient pendant toute la lecture (avant : relâché avant la réponse du site).
        Cas("36e", "rafraîchissement en cours : un second appel est écarté, le verrou est relâché à la fin", () =>
        {
            using (var site = new FauxSiteJson { Corps = Flotte(("F-TSTA", 0, 0, "")), DelaiMs = 400 })
            {
                var sd = NouveauSimData(site);
                sd.avions.Add(new Avion { Immat = "F-TSTA", Type = "Monomoteur" });
                var verrou = typeof(simData).GetField("updateInProgress", BindingFlags.NonPublic | BindingFlags.Static);
                object r = Task.Run(() => typeof(simData).GetMethod("UpdatePlaneFromSheet").Invoke(sd, null)).Result;
                Attendre(() => site.Nb >= 1, 2000);
                bool pendant = (bool)verrou.GetValue(null);
                if (r is Task t) t.Wait(5000); else Attendre(() => false, 800);
                bool apres = (bool)verrou.GetValue(null);
                verrou.SetValue(null, false); // ne pas bloquer la suite si rouge
                return (pendant && !apres, "verrou pendant=" + pendant + ", après=" + apres);
            }
        });
    }
}
