using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using FlightRecPlugin;
using SimAddonPlugin;
using SimDataManager;
using Banc = ReservationMissionTests.Banc;
using FauxSite = ReservationMissionTests.FauxSite;

/// <summary>
/// Section 47 (testeur, 22/12/2026, préparation de la 6.1.4) : le vol « normal » des pilotes, celui qui marchait
/// en 6.1.3 et ne doit pas bouger : sans réservation, sans vol de contrôle, sans aéroport de dégagement, avec les
/// trames SimBridge (X-Plane). Rejoue le parcours de bout en bout dans le vrai FlightRecCtrl (banc de la
/// section 46, faux site local qui garde le corps des requêtes) : statuts en vol envoyés au site, état de l'ACARS,
/// fenêtre d'envoi, envoi réel, vol suivant, site injoignable, flotte vide, rafraîchissement de la flotte,
/// fermeture de l'ACARS. Avions fictifs F-TST*, indicatif TST0001.
/// Membres privés atteints par réflexion : le fichier compile et se joue aussi sur le code du tag 6.1.3
/// (caractérisation : ce qui marchait doit toujours marcher).
/// </summary>
static class VolNormalNonRegressionTests
{
    const BindingFlags I = BindingFlags.NonPublic | BindingFlags.Instance;

    /// <summary>Aucune réservation pour ce pilote (api_check_reservation : reserved=false).</summary>
    static readonly Action<FauxSite> SansResa = s =>
        s.Reponse = c => c.Contains("api_check_reservation") ? "{\"status\":\"ok\",\"reserved\":false}" : null;

    static Dictionary<string, string> Champs(string corps)
    {
        var d = new Dictionary<string, string>();
        foreach (var p in corps.Split('&')) { int i = p.IndexOf('='); if (i > 0) d[p.Substring(0, i)] = p.Substring(i + 1); }
        return d;
    }
    /// <summary>Statuts reçus par api_update_status.php, dans l'ordre.</summary>
    static List<Dictionary<string, string>> Statuts(Banc b) => b.Site.Recus("api_update_status").Select(Champs).ToList();
    static string Serie(Banc b) => string.Join("", Statuts(b).Select(s => s["flying"]));

    static T Dans<T>(SaveFlightDialog d, string nom) => (T)typeof(SaveFlightDialog).GetField(nom, I).GetValue(d);
    static void Attendre(int ms) => ReservationMissionTests.Attendre(() => false, ms);

    /// <summary>Vol de LFPO vers EDDB avec la mission choisie, comme un pilote sans réservation.</summary>
    static void VolNormal(Banc b, Action enVol = null, string mission = "Convoyage")
    {
        b.Reservation();                       // la vérification du tick 0 ne trouve rien : aucune question
        Attendre(400);                         // liste des missions du type d'avion (réponse du site)
        if (mission != null) { b.ChoisirMission(mission); Attendre(300); }
        b.Voler(52.36, 13.50, enVol);
        Associer(b);
    }

    /// <summary>Avion du simulateur déjà associé à F-TSTA (sinon la fenêtre d'envoi pose sa question d'association, comme au 1er vol d'un nouvel avion).</summary>
    static void Associer(Banc b) => LocalPlanesDB.SetPlane(b.Champ<Label>("lbLibelleAvion").Text, "F-TSTA");

    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("== 47. Vol normal (sans réservation, sans contrôle, sans dégagement) : non-régression 6.1.4 ==");

        // Une exception d'un « async void » (mise à jour de la flotte, statut en vol) arrive ici : aucune ne doit passer.
        int exceptions = 0; string premiere = "";
        ThreadExceptionEventHandler h = (s, e) => { Interlocked.Increment(ref exceptions); if (premiere == "") premiere = e.Exception.GetType().Name + " " + e.Exception.Message; };
        Application.ThreadException += h;

        void Cas(string code, string libelle, Func<Banc, (bool ok, string detail)> f, Action<FauxSite> site = null, bool chargerFlotte = true, bool sta = false)
        {
            string seul = Environment.GetEnvironmentVariable("SIMADDON_CAS_47"); // essai d'un seul cas : SIMADDON_CAS_47=47g
            if (!string.IsNullOrEmpty(seul) && !seul.Split(',').Contains(code)) return;
            void Joue()
            {
                int avant = exceptions;
                try
                {
                    using (var b = new Banc(site ?? SansResa, chargerFlotte))
                    {
                        var r = f(b);
                        Attendre(300);
                        bool sansException = exceptions == avant;
                        check(r.ok && sansException, code + " " + libelle + " [" + r.detail + (sansException ? "" : ", EXCEPTION NON GEREE " + premiere) + "]");
                    }
                }
                catch (Exception ex) { check(false, code + " " + libelle + " (exception " + (ex.InnerException ?? ex).Message + ")"); }
            }
            if (!sta) { Joue(); return; }
            // l'onglet Fuel (listes à saisie semi-automatique) exige un fil STA : le banc entier y est créé
            var th = new Thread(Joue); th.SetApartmentState(ApartmentState.STA); th.Start(); th.Join();
        }

        // a. Le vol complet, de bout en bout, avec le vrai envoi.
        Cas("47a", "vol normal complet : statuts 1 puis 0 avec le bon avion et le bon indicatif, ACARS à « ended », aucun popup, rien de la réservation", b =>
        {
            VolNormal(b, () => { typeof(FlightRecCtrl).GetMethod("updatePlaneStatusTimer_Tick", I).Invoke(b.Ctrl, new object[] { null, EventArgs.Empty }); Attendre(300); });
            var st = Statuts(b);
            string serie = Serie(b);
            bool statutsOk = System.Text.RegularExpressions.Regex.IsMatch(serie, "^1{2,}0$")
                && st.All(s => s["plane"] == "F-TSTA" && s["callsign"] == "TST0001") && st[0]["departure_icao"] == "LFPO";
            bool etatOk = b.EtatVol == "ended" && b.Immat == "F-TSTA" && b.CbMission.Text == "Convoyage" && b.CbMission.Enabled && b.CbImmat.Enabled;
            bool pasResa = b.Site.Nb("api_consume_reservation") == 0 && b.Site.Nb("api_complete_reservation") == 0;
            string avantEnvoi = b.Etat;
            bool stallVu = false, vue; string fenetre = "";
            vue = b.Envoyer(DialogResult.Cancel, d =>
            {
                stallVu = Dans<CheckBox>(d, "chkStall").Enabled;
                fenetre = d.Mission + "/" + d.Immat + "/mission modifiable=" + Dans<ComboBox>(d, "cbMission").Enabled + "/avion modifiable=" + Dans<ComboBox>(d, "cbImmat").Enabled;
                Dans<Button>(d, "btnSave").PerformClick();
            }, d => { }, d => { });
            var imports = b.Site.Recus("api_import_vol_direct");
            bool envoiOk = vue && imports.Count == 1 && imports[0].Contains("F-TSTA") && imports[0].Contains("Convoyage") && imports[0].Contains("TST0001")
                && !stallVu && fenetre == "Convoyage/F-TSTA/mission modifiable=True/avion modifiable=True";
            bool sansPopup = !b.Messages.Any(m => m.Contains("décrochage") || m.StartsWith("Vol de contrôle") || m.Contains("Exception") || m.Contains("Please select"));
            string apres = Serie(b);
            bool apresOk = b.EtatVol == "waiting" && System.Text.RegularExpressions.Regex.IsMatch(apres, "^1{2,}0+$");
            return (statutsOk && etatOk && pasResa && envoiOk && sansPopup && apresOk,
                "séries=" + serie + " puis " + apres + ", " + avantEnvoi + ", fenêtre=" + fenetre + " stall actif=" + stallVu + ", envois=" + imports.Count
                + ", après envoi : état=" + b.EtatVol + " " + b.Etat + ", messages=" + string.Join(" | ", b.Messages));
        });

        // b. Deuxième vol de la séance, sans relancer SimAddon : l'avion libéré par le 1er vol se redéclare au 2e.
        Cas("47b", "deux vols de suite sans redémarrer : statuts 1 puis 0 pour chacun, deux envois", b =>
        {
            VolNormal(b);
            b.Envoyer(DialogResult.Cancel, d => Dans<Button>(d, "btnSave").PerformClick(), d => { }, d => { });
            string un = Serie(b); int imports1 = b.Site.Recus("api_import_vol_direct").Count;
            b.Voler(52.36, 13.50);
            b.Envoyer(DialogResult.Cancel, d => Dans<Button>(d, "btnSave").PerformClick(), d => { }, d => { });
            string deux = Serie(b);
            bool ok = imports1 == 1 && b.Site.Recus("api_import_vol_direct").Count == 2 && b.EtatVol == "waiting"
                && System.Text.RegularExpressions.Regex.IsMatch(deux, "^1+0+1+0+$") && Statuts(b).All(s => s["plane"] == "F-TSTA");
            return (ok, "après le 1er vol=" + un + ", après le 2e=" + deux + ", envois=" + b.Site.Recus("api_import_vol_direct").Count + ", état=" + b.EtatVol + " " + b.Etat);
        });

        // c. Un pilote sans réservation qui abandonne : « Reset flight » en vol, puis nouveau vol.
        Cas("47c", "reset du vol en cours : avion libéré (flying=0 pour F-TSTA), mission et avion gardés et modifiables, vol suivant possible", b =>
        {
            VolNormal(b, null);
            string avant = Serie(b);
            b.Ui(); typeof(FlightRecCtrl).GetMethod("resetFlight", I).Invoke(b.Ctrl, new object[] { true }); Attendre(400);
            var st = Statuts(b);
            bool libere = st.Last()["flying"] == "0" && st.Last()["plane"] == "F-TSTA";
            bool etat = b.Immat == "F-TSTA" && b.CbMission.Text == "Convoyage" && b.CbMission.Enabled && b.CbImmat.Enabled;
            return (libere && etat, "séries avant reset=" + avant + ", après=" + Serie(b) + ", " + b.Etat);
        });

        // d. Site injoignable pendant tout le vol : l'ACARS ne se bloque pas, le vol va au carnet local, la fenêtre d'envoi s'ouvre.
        Cas("47d", "site injoignable pendant le vol : aucune exception, aucun popup, ACARS « ended », vol dans le carnet local, fenêtre d'envoi ouverte, interface non bloquée", b =>
        {
            b.Reservation();
            Attendre(400);
            b.ChoisirMission("Convoyage"); Attendre(300);
            // délai entre deux essais de flying=0 raccourci (5 s en vrai) : le verrou des statuts est partagé par tout le processus
            var delai = typeof(simData).GetField("_statusRetryDelay", BindingFlags.NonPublic | BindingFlags.Static);
            object ancienDelai = delai?.GetValue(null); delai?.SetValue(null, TimeSpan.FromMilliseconds(50));
            b.Site.Dispose(); // le site ne répond plus (connexion refusée)
            var chrono = Stopwatch.StartNew();
            b.Voler(52.36, 13.50);
            long ms = chrono.ElapsedMilliseconds;
            // fin des essais de flying=0 (connexion refusée : jusqu'à ~1 s par essai sous Windows) ; le verrou est partagé par tout le processus
            var verrou = (SemaphoreSlim)typeof(simData).GetField("_statusLock", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
            if (verrou != null) ReservationMissionTests.Attendre(() => verrou.CurrentCount == 1, 10000);
            delai?.SetValue(null, ancienDelai);
            string carnet = System.IO.File.Exists(b.Carnet) ? System.IO.File.ReadAllText(b.Carnet) : "";
            bool vue = b.Envoyer(DialogResult.Cancel, d => { });
            bool ok = b.EtatVol == "ended" && carnet.Contains("\"immatriculation\":\"F-TSTA\"") && vue && !b.Messages.Any(m => m.Contains("Exception"));
            return (ok && ms < 12000, "état=" + b.EtatVol + ", carnet " + (carnet.Contains("F-TSTA") ? "ok" : "vide") + ", fenêtre=" + vue + ", durée du vol simulé=" + ms + " ms, messages=" + string.Join(" | ", b.Messages));
        });

        // e. Rafraîchissement de la flotte (toutes les 5 min, au sol moteurs arrêtés) : état relu, choix du pilote intacts ;
        //    site en erreur puis rétabli : le rafraîchissement suivant fonctionne (verrou relâché).
        Cas("47e", "rafraîchissement de la flotte : état relu, avion et mission choisis intacts ; site en erreur (500) puis rétabli : rafraîchissement suivant fait", b =>
        {
            b.Reservation(); Attendre(400);
            b.ChoisirMission("Convoyage"); Attendre(300);
            string avantChoix = b.Etat;
            string flotte(int enVolTstU) => "{\"success\":true,\"immats\":[" +
                "{\"immat\":\"F-TSTA\",\"categorie\":\"Liner\",\"fleet_type\":\"Airbus A330\",\"etat\":\"100\",\"en_vol\":\"0\",\"reservee\":\"0\",\"reserved_by\":\"\",\"status\":\"0\",\"controle_a_faire\":\"0\"}," +
                "{\"immat\":\"F-TSTU\",\"categorie\":\"Monomoteur\",\"fleet_type\":\"Aeroprakt A22L2\",\"etat\":\"100\",\"en_vol\":\"" + enVolTstU + "\",\"reservee\":\"0\",\"reserved_by\":\"\",\"status\":\"0\",\"controle_a_faire\":\"0\"}]}";
            int mode = 500; // 500 : erreur du site ; 200 : flotte relue
            b.Site.Code = c => c.Contains("api_getFlotte") && mode == 500 ? 500 : 200;
            b.Site.Reponse = c => c.Contains("api_check_reservation") ? "{\"status\":\"ok\",\"reserved\":false}"
                : (c.Contains("api_getFlotte") ? (mode == 500 ? "<html>500</html>" : flotte(1)) : null);
            var tick = typeof(FlightRecCtrl).GetMethod("timerUpdateFleetStatus_Tick", I);
            Func<Avion> tstu = () => b.Data.avions.First(a => a.Immat == "F-TSTU");
            b.Ui(); tick.Invoke(b.Ctrl, new object[] { null, EventArgs.Empty }); Attendre(800);
            int enVolApresErreur = tstu().EnVol;
            mode = 200;
            b.Ui(); tick.Invoke(b.Ctrl, new object[] { null, EventArgs.Empty });
            bool relu = ReservationMissionTests.Attendre(() => tstu().EnVol == 1, 3000);
            Attendre(200);
            bool ok = enVolApresErreur == 0 && relu && b.Etat == avantChoix && b.Immat == "F-TSTA" && b.CbMission.Text == "Convoyage" && b.Messages.Count == 0;
            return (ok, "F-TSTU en vol après l'erreur=" + enVolApresErreur + ", après le rétablissement=" + tstu().EnVol + ", " + b.Etat + ", messages=" + b.Messages.Count);
        });

        // f. Flotte vide (site injoignable au lancement) : le vol se déroule, aucune exception, aucun statut envoyé.
        Cas("47f", "flotte vide au lancement : démarrage refusé (« No plane selected »), aucune exception, aucun statut, aucune lecture de la flotte par le rafraîchissement", b =>
        {
            int lectures = b.Site.Nb("api_getFlotte");
            b.Reservation(); Attendre(400);
            b.Voler(52.36, 13.50);
            b.Ui(); typeof(FlightRecCtrl).GetMethod("timerUpdateFleetStatus_Tick", I).Invoke(b.Ctrl, new object[] { null, EventArgs.Empty }); Attendre(400);
            int apres = b.Site.Nb("api_getFlotte");
            bool sansAvion = b.Messages.Any(m => m.Contains("No plane selected")); // le démarrage des moteurs exige un avion choisi (inchangé depuis la 6.1.3)
            return (Statuts(b).Count == 0 && b.Data.avions.Count == 0 && apres == lectures && sansAvion,
                "état=" + b.EtatVol + ", statuts=" + Statuts(b).Count + ", flotte=" + b.Data.avions.Count + ", lectures de la flotte " + lectures + " -> " + apres + ", messages=" + string.Join(" | ", b.Messages));
        }, null, false);

        // g. Fermeture de l'ACARS en plein vol : l'avion est libéré avant que le programme s'arrête (Sleep de 2 s sur le fil de l'interface).
        Cas("47g", "fermeture de l'ACARS en vol : flying=0 pour F-TSTA reçu par le site pendant la fermeture", b =>
        {
            string avant = "", pendant = ""; long ms = 0; string dernier = ""; string dbg = "";
            VolNormal(b, () =>
            {
                b.Ui();
                Attendre(300);                       // le flying=1 du décollage est arrivé
                avant = Serie(b); dbg = "nb statuts=" + b.Site.Nb("api_update_status") + " état=" + b.EtatVol + " ";
                var t = Stopwatch.StartNew();
                b.Ctrl.FormClosing(null, new FormClosingEventArgs(CloseReason.WindowsShutDown, false));
                ms = t.ElapsedMilliseconds;
                pendant = Serie(b);
                dernier = Statuts(b).Count == 0 ? "(aucun statut)" : Statuts(b).Last()["plane"];
            });
            bool ok = System.Text.RegularExpressions.Regex.IsMatch(avant, "^1+$") && System.Text.RegularExpressions.Regex.IsMatch(pendant, "^1+0$") && dernier == "F-TSTA" && ms >= 1900;
            return (ok, "avant la fermeture=" + avant + ", à la sortie de FormClosing=" + pendant + " (avion " + dernier + "), durée=" + ms + " ms, " + dbg + "messages=" + string.Join(" | ", b.Messages) + " requêtes=" + b.Site.Nb("api_") + " état=" + b.EtatVol);
        });

        // h. Événements envoyés aux autres onglets pendant un vol normal : avion choisi, départ, destination, fin de vol ;
        //    l'onglet Fuel (vrai FuelPlannerCtrl branché comme le fait Form1) se remplit sans rien casser du vol.
        Cas("47h", "événements du vol normal vers l'onglet Fuel : avion choisi, départ LFPO, destination EDDB, fin de vol ; le vol n'est pas gêné", b =>
        {
            var evenements = new List<string>();
            var fuel = new FuelPlannerPlugin.FuelPlannerCtrl();
            b.Ctrl.OnSimEvent += (s, e) => { evenements.Add(e.reason + "=" + e.value); try { fuel.ManageSimEvent(s, e); } catch (Exception ex) { evenements.Add("EXCEPTION " + ex.Message); } };
            Attendre(400);
            b.ChoisirAvion("F-TSTU"); Attendre(700);
            b.ChoisirAvion("F-TSTA"); Attendre(700);
            VolNormal(b);
            b.Envoyer(DialogResult.Cancel, d => Dans<Button>(d, "btnSave").PerformClick(), d => { }, d => { });
            Attendre(300);
            string tous = string.Join(" ", evenements);
            var avions = evenements.Where(e => e.StartsWith("SETAIRCRAFT=")).ToList();
            bool ok = avions.Count >= 2 && avions[avions.Count - 1].Contains("A330") && avions.Any(a => a.Contains("A22L2"))
                && evenements.Contains("SETDEPARTURE=LFPO") && evenements.Contains("SETDESTINATION=EDDB") && evenements.Any(e => e.StartsWith("ENDOFFLIGHT"))
                && !tous.Contains("EXCEPTION") && fuel.State.Departure == "LFPO" && fuel.State.Arrival == "EDDB" && fuel.State.Alternate == ""
                && b.Site.Recus("api_import_vol_direct").Count == 1;
            return (ok, "événements=" + tous + ", onglet Fuel : " + fuel.State.Departure + " -> " + fuel.State.Arrival + " dégagement='" + fuel.State.Alternate + "'");
        }, null, true, true);

        // i. Jeton refusé par le site (401) pendant tout le vol : pas de nouvel essai sur un 4xx, aucun popup, le vol va jusqu'à la fenêtre d'envoi.
        Cas("47i", "statuts refusés par le site (401) : un seul envoi par statut, pas de nouvel essai, aucun popup, vol terminé et fenêtre d'envoi ouverte", b =>
        {
            b.Site.Code = c => c.Contains("api_update_status") ? 401 : 200;
            VolNormal(b);
            bool vue = b.Envoyer(DialogResult.Cancel, d => { });
            string serie = Serie(b);
            return (serie == "10" && b.EtatVol == "ended" && vue && b.Messages.Count == 0, "série=" + serie + ", état=" + b.EtatVol + ", fenêtre=" + vue + ", messages=" + string.Join(" | ", b.Messages));
        });

        Application.ThreadException -= h;
    }
}
