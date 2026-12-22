using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FlightRecPlugin;
using FSUIPC;
using SimAddonPlugin;
using SimDataManager;

/// <summary>
/// Section 46 (19/12/2026) : la réservation acceptée pose la mission « Lignes Régulières » et
/// l'avion, quelles que soient les listes affichées à ce moment-là.
/// Cas réel (SKY0707, F-HYBN LFPO-EDDB) : un monomoteur avait été choisi dans la liste des avions
/// juste avant la fenêtre de réservation. La liste des missions ne contenait plus que celles des
/// monomoteurs, sans « Lignes Régulières » : la mission est restée vide et verrouillée pendant tout
/// le vol, et le vol ne pouvait pas être envoyé (« Please select a mission », combo grisée).
/// Vrai FlightRecCtrl initialisé par init(), faux site local qui filtre comme
/// api_getMissions.php?type= et api_getFlotte.php?mission=. Avions fictifs (F-TST*).
/// Membres privés atteints par réflexion : le fichier compile aussi sur l'ancien code.
/// </summary>
static class ReservationMissionTests
{
    const BindingFlags I = BindingFlags.NonPublic | BindingFlags.Instance;
    const string LR = "Lignes Regulieres";

    /// <summary>Port UDP libre : chaque banc a son propre pont SimBridge (jamais 49180, celui d'un vrai X-Plane).</summary>
    static int PortLibre()
    {
        using (var u = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) return ((IPEndPoint)u.Client.LocalEndPoint).Port;
    }

    /// <summary>Faux site : réponse et délai selon le chemin demandé ; garde les requêtes reçues.</summary>
    internal sealed class FauxSite : IDisposable
    {
        readonly TcpListener _l = new TcpListener(IPAddress.Loopback, 0);
        readonly List<string> _recues = new List<string>();
        readonly List<string> _corps = new List<string>();
        public Func<string, int> Delai = _ => 0;
        // Ajouts du testeur (22/12/2026, section 47) : code HTTP et corps imposés par chemin, corps reçus.
        public Func<string, int> Code = _ => 200;
        public Func<string, string> Reponse = _ => null; // corps de remplacement (null = celui de Corps())
        /// <summary>Corps (champs du formulaire) reçus pour les requêtes dont le chemin contient <paramref name="morceau"/>, dans l'ordre d'arrivée.</summary>
        public List<string> Recus(string morceau)
        {
            lock (_recues) return _corps.Where(c => c.Substring(0, c.IndexOf('\n')).Contains(morceau)).Select(c => c.Substring(c.IndexOf('\n') + 1)).ToList();
        }
        public bool LigneReguliereConnue = true;
        public bool SansAvionReserve = false; // F-TSTL absent de api_getFlotte (retiré, inactif...)
        public int Controle = 0; // controle_a_faire de l'avion réservé
        volatile bool _fin;
        public int Port => ((IPEndPoint)_l.LocalEndpoint).Port;
        public int Nb(string morceau) { lock (_recues) return _recues.Count(r => r.Contains(morceau)); }

        public FauxSite()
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

        // Missions : libellé, active, est_controle, types_autorises (comme la table MISSIONS)
        static readonly (string lib, int active, int controle, string types)[] LesMissions =
        {
            ("Alaska", 1, 0, "Monomoteur"),
            ("Convoyage", 1, 0, "*"),
            (LR, 2, 0, "Bimoteur,Liner"),
            ("Long Courrier", 1, 0, "Liner"),
            ("Mission De Controle", 1, 1, "*"),
        };
        // Flotte : immat, type, modèle, réservée par
        static readonly (string immat, string type, string modele, string reserve)[] LesAvions =
        {
            ("F-TSTA", "Liner", "Airbus A330", ""),
            ("F-TSTL", "Liner", "Airbus A321", "TST0001"),
            ("F-TSTU", "Monomoteur", "Aeroprakt A22L2", ""),
        };

        static bool Permis(string types, string type) => types == "*" || types.Split(',').Contains(type);

        public List<(string lib, int active, int controle, string types)> Missions(string type) =>
            LesMissions.Where(m => (LigneReguliereConnue || m.lib != LR) && (type == null || Permis(m.types, type))).ToList();

        string Corps(string chemin)
        {
            string Param(string nom)
            {
                int q = chemin.IndexOf('?'); if (q < 0) return null;
                foreach (var kv in chemin.Substring(q + 1).Split('&'))
                    if (kv.StartsWith(nom + "=")) return WebUtility.UrlDecode(kv.Substring(nom.Length + 1));
                return null;
            }
            if (chemin.Contains("api_getMissions"))
                return "{\"success\":true,\"missions\":[" + string.Join(",", Missions(Param("type")).Select(m =>
                    "{\"libelle\":\"" + m.lib + "\",\"active\":\"" + m.active + "\",\"est_controle\":\"" + m.controle + "\",\"types_autorises\":\"" + m.types + "\"}")) + "]}";
            if (chemin.Contains("api_getFlotte"))
            {
                string mission = Param("mission");
                var types = mission == null ? "*" : LesMissions.First(m => m.lib == mission).types;
                return "{\"success\":true,\"immats\":[" + string.Join(",", LesAvions.Where(a => Permis(types, a.type) && !(SansAvionReserve && a.immat == "F-TSTL")).Select(a =>
                    "{\"immat\":\"" + a.immat + "\",\"categorie\":\"" + a.type + "\",\"fleet_type\":\"" + a.modele + "\",\"etat\":\"100\",\"en_vol\":\"0\",\"reservee\":\"" +
                    (a.reserve == "" ? "0" : "1") + "\",\"reserved_by\":\"" + a.reserve + "\",\"status\":\"0\",\"controle_a_faire\":\"" + (a.immat == "F-TSTL" ? Controle : 0) + "\"}")) + "]}";
            }
            if (chemin.Contains("api_check_reservation"))
                return "{\"status\":\"ok\",\"reserved\":true,\"reservation\":{\"immat\":\"F-TSTL\",\"icao_dep\":\"LFPO\",\"icao_arr\":\"EDDB\"}}";
            if (chemin.Contains("api_import_vol_direct")) return "{\"status\":\"success\",\"message\":\"ok\"}";
            return "{\"status\":\"ok\"}";
        }

        void Servir(TcpClient c)
        {
            try
            {
                using (c)
                using (var s = c.GetStream())
                {
                    s.ReadTimeout = 3000;
                    var buf = new byte[262144]; int n = 0; string chemin, recu;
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
                        if (n >= h + 4 + len) { chemin = txt.Split(' ')[1]; recu = WebUtility.UrlDecode(txt.Substring(h + 4)); break; }
                    }
                    lock (_recues) _corps.Add(chemin + "\n" + recu);
                    int attente = Delai(chemin);
                    if (attente > 0) Thread.Sleep(attente);
                    int code = Code(chemin);
                    var corps = Encoding.UTF8.GetBytes(Reponse(chemin) ?? Corps(chemin));
                    var rep = Encoding.ASCII.GetBytes("HTTP/1.1 " + code + " X\r\nContent-Type: application/json\r\nContent-Length: " + corps.Length + "\r\nConnection: close\r\n\r\n");
                    s.Write(rep, 0, rep.Length);
                    s.Write(corps, 0, corps.Length);
                    lock (_recues) _recues.Add(chemin);
                }
            }
            catch { }
        }
        public void Dispose() { _fin = true; try { _l.Stop(); } catch { } }
    }

    internal static bool Attendre(Func<bool> cond, int ms)
    {
        var limite = DateTime.Now.AddMilliseconds(ms);
        while (DateTime.Now < limite) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(10); }
        return cond();
    }

    /// <summary>
    /// Réglages du plugin changés en mémoire, puis remis. Un vol accepté appelle Settings.Save() :
    /// on remet donc aussi sur le disque les valeurs d'origine (fichier du programme de test).
    /// </summary>
    sealed class Reglages : IDisposable
    {
        readonly System.Configuration.ApplicationSettingsBase _s;
        readonly Dictionary<string, object> _avant = new Dictionary<string, object>();
        public Reglages(Dictionary<string, object> valeurs)
        {
            _s = (System.Configuration.ApplicationSettingsBase)typeof(FlightRecCtrl).Assembly.GetType("FlightRecPlugin.Properties.Settings")
                .GetProperty("Default", BindingFlags.Public | BindingFlags.Static).GetValue(null);
            foreach (var nom in new[] { "lastSimPlane" }.Concat(valeurs.Keys)) _avant[nom] = _s[nom];
            foreach (var kv in valeurs) _s[kv.Key] = kv.Value;
        }
        public void Dispose()
        {
            foreach (var kv in _avant) _s[kv.Key] = kv.Value;
            _s.Save();
        }
    }

    /// <summary>Vrai FlightRecCtrl lancé comme dans SimAddon : données du site, puis init().</summary>
    internal sealed class Banc : IDisposable
    {
        public readonly FauxSite Site = new FauxSite();
        public readonly FlightRecCtrl Ctrl; public readonly ComboBox CbMission, CbImmat; public readonly simData Data;
        public readonly string Carnet;
        public DialogResult Reponse = DialogResult.Yes;       // réponse du pilote aux questions
        public Action PendantLaQuestion;                      // ce qui arrive pendant que la fenêtre est ouverte
        public readonly List<string> Messages = new List<string>();
        readonly Form _f; readonly Reglages _reglages; readonly string _tmp;
        readonly SynchronizationContext _contexteAvant = SynchronizationContext.Current;
        readonly int _portPont; readonly UdpClient _xplane = new UdpClient();
        int _compteur = 0;

        public Banc(Action<FauxSite> site = null, bool chargerFlotte = true)
        {
            site?.Invoke(Site);
            _tmp = Path.Combine(Path.GetTempPath(), "simaddon-tests-46-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tmp);
            Carnet = Path.Combine(_tmp, "carnet.json");
            LocalPlanesDB.SetStorageFolderForTests(_tmp);
            _reglages = new Reglages(new Dictionary<string, object> { ["callsign"] = "TST0001", ["lastImmat"] = "F-TSTA", ["LocalFlightbookFile"] = Carnet });
            string url = "http://127.0.0.1:" + Site.Port;
            _portPont = PortLibre();
            Data = new simData(url, _portPont);
            typeof(simData).GetField("sessionToken", I).SetValue(Data, "jeton-test");
            Ctrl = new FlightRecCtrl();
            Ctrl.OnShowMsgbox += (s, texte, titre, boutons) =>
            {
                Messages.Add(titre + " : " + texte);
                var a = PendantLaQuestion; PendantLaQuestion = null; a?.Invoke();
                return boutons == MessageBoxButtons.OK ? DialogResult.OK : Reponse;
            };
            CbMission = Champ<ComboBox>("cbMission");
            CbImmat = Champ<ComboBox>("cbImmat");
            Champ<TextBox>("tbCallsign").Text = "TST0001";
            _f = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000), ShowInTaskbar = false, Size = new Size(800, 700) };
            _f.Controls.Add(Ctrl);
            _f.Show();
            Ui();
            var avions = chargerFlotte ? Task.Run(() => Avion.FetchAvionsFromSheet(new System.Net.Http.HttpClient(), url, "jeton-test")).Result : new List<Avion>();
            var missions = Task.Run(() => Mission.FetchMissionsFromSheet(new System.Net.Http.HttpClient(), url, "jeton-test")).Result;
            Data.avions.AddRange(avions);
            Data.missions.AddRange(missions);
            Data.aeroports.Add(new Aeroport { ident = "LFPO", name = "Orly", latitude_deg = 48.72, longitude_deg = 2.37 });
            Data.aeroports.Add(new Aeroport { ident = "EDDB", name = "Berlin", latitude_deg = 52.36, longitude_deg = 13.50 });
            Data.aeroports.Add(new Aeroport { ident = "EDDH", name = "Hamburg", latitude_deg = 53.63, longitude_deg = 9.99 });
            simData d = Data;
            Ctrl.init(ref d);
            Champ<System.Windows.Forms.Timer>("engineStopTimer").Interval = 50; // 5 s en vrai
            Application.DoEvents();
        }

        public T Champ<T>(string nom) => (T)typeof(FlightRecCtrl).GetField(nom, I).GetValue(Ctrl);
        public void Poser(string nom, object v) => typeof(FlightRecCtrl).GetField(nom, I).SetValue(Ctrl, v);
        /// <summary>Contexte de l'interface : DoEvents() le retire, les suites des await doivent y revenir.</summary>
        public void Ui() => SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());

        public string Immat => (CbImmat.SelectedItem as Avion)?.Immat ?? "";
        public bool MissionDansListe(string lib) => CbMission.Items.Cast<Mission>().Any(m => m.Libelle == lib);
        public bool AvionDansListe(string immat) => CbImmat.Items.OfType<Avion>().Any(a => a.Immat == immat);
        public string Etat => "mission='" + CbMission.Text + "' modifiable=" + CbMission.Enabled + " (" + CbMission.Items.Count + " en liste), avion=" + Immat
            + " modifiable=" + CbImmat.Enabled + " (" + CbImmat.Items.Count + " en liste)";

        /// <summary>Le pilote choisit un avion dans la liste.</summary>
        public void ChoisirAvion(string immat)
        {
            Ui();
            CbImmat.SelectedItem = CbImmat.Items.OfType<Avion>().First(a => a.Immat == immat);
        }
        public void ChoisirMission(string lib)
        {
            Ui();
            CbMission.SelectedItem = CbMission.Items.Cast<Mission>().First(m => m.Libelle == lib);
        }
        /// <summary>
        /// Trame SimBridge (X-Plane) reçue par simData : début et fin de vol y lisent position, carburant
        /// et heure. Sans simulateur, getStartOfFlightData() lève une exception FSUIPC et le début du vol
        /// n'est pas vraiment joué.
        /// </summary>
        void Trame(bool moteur, bool sol, double lat, double lon)
        {
            string N(double d) => d.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture);
            byte[] t = Encoding.UTF8.GetBytes("{\"type\":\"simbridge\",\"v\":2,\"ts_ms\":" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + ",\"lat\":" + N(lat) + ",\"lon\":" + N(lon)
                + ",\"on_ground\":" + (sol ? 1 : 0) + ",\"ias_kt\":" + (sol ? 0 : 250) + ",\"num_engines\":1,\"eng_running\":[" + (moteur ? 1 : 0) + "],\"eng_n1_pct\":[0.0],\"eng_ff_kg_s\":[0.0],"
                + "\"fuel_total_kg\":" + (7487 - _compteur) + ",\"payload_kg\":1080,\"aircraft_type\":\"AVION-TEST\"}");
            long avant = Data.BridgeFramesReceived;
            _xplane.Send(t, t.Length, new IPEndPoint(IPAddress.Loopback, _portPont));
            if (!Attendre(() => Data.BridgeFramesReceived > avant, 2000)) throw new Exception("trame SimBridge non reçue");
        }
        /// <summary>Une mise à jour du simulateur (updateSituation), comme le timer de SimAddon.</summary>
        public void Tick(bool moteur, bool sol, double lat, double lon)
        {
            Trame(moteur, sol, lat, lon);
            Ui();
            var pos = new PositionSnapshot();
            pos.Location.Latitude = lat; pos.Location.Longitude = lon;
            Ctrl.updateSituation(new situation
            {
                counter = _compteur, readyToFly = true, isAtLeastOneEngineFiring = moteur, onGround = (short)(sol ? 1 : 0),
                currentFuel = 7487 - _compteur, position = pos
            });
            _compteur++;
        }
        /// <summary>Réservation trouvée au parking de LFPO (tick n° 0 : « every 50 updates »).</summary>
        public void Reservation()
        {
            _compteur = 0;
            Poser("localAirport", Data.aeroports[0]);
            Tick(false, true, 48.72, 2.37);
            Attendre(() => false, 400); // réponses du site et suites des await
        }
        /// <summary>Démarrage, décollage, atterrissage, arrêt des moteurs (confirmé par le minuteur).</summary>
        public void Voler(double latArrivee, double lonArrivee, Action enVol = null)
        {
            _compteur = 1;
            Poser("startDisabled", 0);
            Tick(true, true, 48.72, 2.37);
            Tick(true, true, 48.72, 2.37);
            Tick(true, false, 49.0, 3.0);
            enVol?.Invoke(); // ce que le test fait en plein vol (section 47)
            Poser("_airborn", DateTime.Now.AddMinutes(-90)); // rebond ignoré sous 30 s
            Tick(true, true, latArrivee, lonArrivee);
            Tick(false, true, latArrivee, lonArrivee);
            Attendre(() => Champ<bool>("stopEngineConfirmed"), 3000);
            Tick(false, true, latArrivee, lonArrivee);
            Attendre(() => false, 300);
        }
        public void CompteurA(int n) { _compteur = n; }
        public string EtatVol => Ctrl.FlightStateKey;

        /// <summary>
        /// Vrai saveFlight() : <paramref name="etapes"/> sont jouées dans la fenêtre d'envoi (modale),
        /// une toutes les 400 ms, puis la fenêtre est fermée avec <paramref name="reponse"/>.
        /// </summary>
        public bool Envoyer(DialogResult reponse, params Action<SaveFlightDialog>[] etapes)
        {
            bool vue = false; int i = 0;
            Exception erreur = null;
            var minuteur = new System.Windows.Forms.Timer { Interval = 400 };
            minuteur.Tick += (s, e) =>
            {
                var d = Application.OpenForms.OfType<SaveFlightDialog>().FirstOrDefault();
                if (d == null) return;
                vue = true;
                try { if (i < etapes.Length) { etapes[i++](d); return; } }
                catch (Exception ex) { erreur = ex; }
                minuteur.Stop();
                d.DialogResult = reponse;
            };
            minuteur.Start();
            Ui();
            var t = (Task<bool>)typeof(FlightRecCtrl).GetMethod("saveFlight", I).Invoke(Ctrl, null);
            Attendre(() => t.IsCompleted, 10000);
            minuteur.Stop(); minuteur.Dispose();
            Attendre(() => false, 300);
            if (erreur != null) throw erreur;
            return vue;
        }

        public void Dispose()
        {
            try { Champ<System.Windows.Forms.Timer>("timerUpdateStaticValues").Stop(); Champ<System.Windows.Forms.Timer>("timerUpdateFleetStatus").Stop(); Champ<System.Windows.Forms.Timer>("updatePlaneStatusTimer").Stop(); } catch { }
            try { _f.Close(); _f.Dispose(); } catch { }
            _reglages.Dispose();
            _xplane.Dispose();
            Site.Dispose();
            try { Directory.Delete(_tmp, true); } catch { }
            SynchronizationContext.SetSynchronizationContext(_contexteAvant);
        }
    }

    static ComboBox Combo(SaveFlightDialog d, string nom) => (ComboBox)typeof(SaveFlightDialog).GetField(nom, I).GetValue(d);

    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("== 46. Réservation acceptée : mission et avion posés quelles que soient les listes affichées (F-HYBN, 19/12/2026) ==");

        void Cas(string code, string libelle, Func<Banc, (bool ok, string detail)> f, Action<FauxSite> site = null)
        {
            try { using (var b = new Banc(site)) { var r = f(b); check(r.ok, code + " " + libelle + " [" + r.detail + "]"); } }
            catch (Exception ex) { check(false, code + " " + libelle + " (exception " + (ex.InnerException ?? ex).Message + ")"); }
        }

        // a. Témoin : sans rien toucher avant la réservation (vol de 14 h 32, réussi).
        Cas("46a", "réservation acceptée sans avoir touché aux listes : Lignes Régulières posée et verrouillée", b =>
        {
            b.Reservation();
            return (b.CbMission.Text == LR && !b.CbMission.Enabled && b.Immat == "F-TSTL" && !b.CbImmat.Enabled && b.Site.Nb("api_consume_reservation") == 1, b.Etat);
        });

        // b. Le cas de JF : un monomoteur choisi avant, liste des missions réduite à celles des monomoteurs.
        Cas("46b", "monomoteur choisi avant la réservation : Lignes Régulières quand même posée et verrouillée", b =>
        {
            b.ChoisirAvion("F-TSTU");
            if (!Attendre(() => !b.MissionDansListe(LR), 3000)) return (false, "liste non filtrée par le site simulé : " + b.Etat);
            b.Reservation();
            return (b.CbMission.Text == LR && !b.CbMission.Enabled && b.Immat == "F-TSTL", b.Etat);
        });

        // c. Même cas, réponse du site arrivée pendant la question (l'ordre exact du log) ...
        Cas("46c", "réponse du filtre des missions reçue pendant la question : Lignes Régulières posée", b =>
        {
            b.PendantLaQuestion = () => { b.ChoisirAvion("F-TSTU"); Attendre(() => !b.MissionDansListe(LR), 3000); };
            b.Reservation();
            return (b.CbMission.Text == LR && !b.CbMission.Enabled && b.Immat == "F-TSTL", b.Etat);
        });
        // d. ... ou après l'acceptation : une réponse en retard ne doit pas effacer la mission.
        Cas("46d", "réponse du filtre des missions reçue après l'acceptation : mission gardée", b =>
        {
            b.ChoisirAvion("F-TSTU");
            b.Reservation();
            Attendre(() => b.Site.Nb("type=Monomoteur") > 0, 3000);
            Attendre(() => false, 300);
            return (b.CbMission.Text == LR && !b.CbMission.Enabled && b.Immat == "F-TSTL", b.Etat);
        }, s => s.Delai = c => c.Contains("type=Monomoteur") ? 900 : 0);

        // e. Le vol complet de JF, du parking à la fenêtre d'envoi.
        Cas("46e", "vol complet après ce cas : mission gardée à l'arrêt des moteurs, dans le carnet local et dans la fenêtre d'envoi", b =>
        {
            b.ChoisirAvion("F-TSTU");
            Attendre(() => !b.MissionDansListe(LR), 3000);
            b.Reservation();
            b.Voler(52.36, 13.50);
            string apresArret = b.CbMission.Text, carnet = File.Exists(b.Carnet) ? File.ReadAllText(b.Carnet) : "(pas de carnet)";
            string fenetre = null; bool verrou = false;
            bool vue = b.Envoyer(DialogResult.Cancel, d => { fenetre = d.Mission + "/" + d.Immat; verrou = !Combo(d, "cbMission").Enabled && !Combo(d, "cbImmat").Enabled; });
            return (b.EtatVol == "ended" && apresArret == LR && carnet.Contains("\"mission\":\"" + LR + "\"")
                && carnet.Contains("\"departureICAO\":\"LFPO\"") && carnet.Contains("\"arrivalICAO\":\"EDDB\"") && vue && fenetre == LR + "/F-TSTL" && verrou && b.CbMission.Text == LR,
                "état=" + b.EtatVol + ", après arrêt='" + apresArret + "', carnet " + (carnet.Contains("\"mission\":\"" + LR + "\"") ? "ok" : "sans mission") + ", fenêtre='" + fenetre + "' verrouillée=" + verrou);
        });

        // f-g. Symétrique : une mission choisie avant réduit la liste des avions, sans l'avion réservé.
        Cas("46f", "mission Alaska choisie avant (liste des avions sans l'avion réservé) : avion et mission posés, réservation consommée", b =>
        {
            b.ChoisirMission("Alaska");
            if (!Attendre(() => !b.AvionDansListe("F-TSTL"), 3000)) return (false, "liste non filtrée par le site simulé : " + b.Etat);
            b.Reservation();
            return (b.Immat == "F-TSTL" && !b.CbImmat.Enabled && b.CbMission.Text == LR && !b.CbMission.Enabled && b.Site.Nb("api_consume_reservation") == 1,
                b.Etat + ", consommée=" + b.Site.Nb("api_consume_reservation"));
        });
        Cas("46g", "réponse du filtre des avions reçue après l'acceptation : avion réservé gardé", b =>
        {
            b.ChoisirMission("Alaska");
            b.Reservation();
            Attendre(() => b.Site.Nb("mission=Alaska") > 0, 3000);
            Attendre(() => false, 300);
            return (b.Immat == "F-TSTL" && b.CbMission.Text == LR && !b.CbMission.Enabled, b.Etat);
        }, s => s.Delai = c => c.Contains("mission=Alaska") ? 900 : 0);

        // h. Une mission vide n'est jamais verrouillée.
        Cas("46h", "Lignes Régulières absente du site : mission vide mais modifiable (jamais vide et verrouillée)", b =>
        {
            b.Reservation();
            return (b.CbMission.Text == "" && b.CbMission.Enabled && b.Immat == "F-TSTL", b.Etat);
        }, s => s.LigneReguliereConnue = false);

        // i. Déroutement : la mission est retirée exprès (CheckBeforeSave), le pilote en choisit une autre.
        Cas("46i", "vol régulier dérouté : mission à choisir dans la fenêtre d'envoi, modifiable, avion du vol gardé", b =>
        {
            b.Reservation();
            b.Voler(53.63, 9.99);
            string vide = null, choisie = null; bool modifiable = false, encore = false;
            bool vue = b.Envoyer(DialogResult.Cancel,
                d => { vide = d.Mission; modifiable = Combo(d, "cbMission").Enabled; b.Ui(); Combo(d, "cbMission").SelectedItem = "Alaska"; },
                d => { encore = Combo(d, "cbMission").Enabled; b.Ui(); Combo(d, "cbMission").SelectedItem = "Convoyage"; },
                d => { choisie = d.Mission + "/" + d.Immat + "/" + Combo(d, "cbImmat").Enabled; });
            return (vue && vide == "" && modifiable && encore && choisie == "Convoyage/F-TSTL/False",
                "ouverte=" + vue + ", mission à l'ouverture='" + vide + "' modifiable=" + modifiable + ", après un 1er choix modifiable=" + encore + ", choix final='" + choisie + "'");
        });

        // j. Vol sur réservation envoyé : vol suivant sans mission imposée, listes complètes.
        Cas("46j", "vol sur réservation accepté par le site : mission vidée, modifiable, listes complètes", b =>
        {
            b.ChoisirAvion("F-TSTU");
            Attendre(() => !b.MissionDansListe(LR), 3000);
            b.Reservation();
            b.Voler(52.36, 13.50);
            b.Envoyer(DialogResult.OK);
            return (b.CbMission.Text == "" && b.CbMission.Enabled && b.CbMission.Items.Count == 5 && b.CbImmat.Items.OfType<Avion>().Count() == 3 && b.CbImmat.Enabled
                    && b.Site.Nb("api_complete_reservation") == 1, b.Etat);
        });

        // k-n. Non-régression : sans réservation, les deux filtres marchent comme avant.
        Cas("46k", "sans réservation, changement d'avion : missions filtrées par type, mission encore permise gardée", b =>
        {
            b.ChoisirMission("Convoyage");
            Attendre(() => b.Site.Nb("mission=Convoyage") > 0, 3000);
            Attendre(() => false, 200);
            b.ChoisirAvion("F-TSTU");
            Attendre(() => !b.MissionDansListe("Long Courrier"), 3000);
            return (!b.MissionDansListe(LR) && b.MissionDansListe("Alaska") && b.CbMission.Text == "Convoyage" && b.CbMission.Enabled, b.Etat);
        });
        Cas("46l", "sans réservation, choix d'une mission : avions filtrés", b =>
        {
            b.ChoisirMission("Alaska");
            Attendre(() => !b.AvionDansListe("F-TSTA"), 3000);
            return (b.AvionDansListe("F-TSTU") && !b.AvionDansListe("F-TSTA") && b.CbMission.Text == "Alaska", b.Etat);
        });
        Cas("46m", "deux avions choisis coup sur coup, réponse du premier en retard : missions du deuxième", b =>
        {
            b.ChoisirAvion("F-TSTU");
            b.ChoisirAvion("F-TSTA");
            Attendre(() => b.Site.Nb("type=Monomoteur") > 0, 3000);
            Attendre(() => false, 300);
            return (b.Immat == "F-TSTA" && b.MissionDansListe("Long Courrier") && !b.MissionDansListe("Alaska"), b.Etat);
        }, s => s.Delai = c => c.Contains("type=Monomoteur") ? 700 : 0);
        Cas("46n", "réservation refusée par le pilote : rien d'imposé, combos modifiables", b =>
        {
            b.Reponse = DialogResult.No;
            b.ChoisirAvion("F-TSTU");
            Attendre(() => !b.MissionDansListe(LR), 3000);
            b.Reservation();
            return (b.CbMission.Text == "" && b.CbMission.Enabled && b.CbImmat.Enabled && b.Immat == "F-TSTU" && b.Site.Nb("api_consume_reservation") == 0, b.Etat);
        });

        // o. Avion réservé passé en contrôle entre-temps : la mission de contrôle reste (exigée par le site).
        Cas("46o", "avion réservé en attente de contrôle : mission de contrôle gardée et bloquée", b =>
        {
            b.Reservation();
            return (b.CbMission.Text == "Mission De Controle" && !b.CbMission.Enabled && b.Immat == "F-TSTL", b.Etat);
        }, s => s.Controle = 1);

        // ---- Ajouts du testeur (19/12/2026) : cas voisins ----
        void Reset(Banc b) { b.Ui(); typeof(FlightRecCtrl).GetMethod("resetFlight", I).Invoke(b.Ctrl, new object[] { true }); Attendre(() => false, 300); }

        Cas("46p", "réservation détectée en TAXIING (moteurs déjà allumés, monomoteur choisi avant) : avion et mission posés", b =>
        {
            b.ChoisirAvion("F-TSTU");
            Attendre(() => !b.MissionDansListe(LR), 3000);
            b.Poser("localAirport", b.Data.aeroports[0]); b.Poser("startDisabled", 0); b.CompteurA(1);
            // état du vol posé directement : le moteur tourne déjà, le vol est en TAXIING sans réservation vue
            var tEtat = typeof(FlightRecCtrl).GetField("currentState", I).FieldType;
            b.Poser("currentState", Enum.Parse(tEtat, "TAXIING")); b.Poser("atLeastOneEngineFiring", true);
            b.Tick(true, true, 48.72, 2.37); b.Tick(true, true, 48.72, 2.37);
            Attendre(() => false, 500);
            return (b.CbMission.Text == LR && !b.CbMission.Enabled && b.Immat == "F-TSTL" && b.Site.Nb("api_check_reservation") >= 1, "état=" + b.EtatVol + " " + b.Etat + " check=" + b.Site.Nb("api_check_reservation"));
        });
        Cas("46q", "reset SANS annuler la réservation : réservation gardée, avion et mission toujours F-TSTL / Lignes Régulières", b =>
        {
            b.ChoisirAvion("F-TSTU"); Attendre(() => !b.MissionDansListe(LR), 3000);
            b.Reservation(); b.Voler(52.36, 13.50);
            b.Reponse = DialogResult.No; Reset(b);
            return (b.CbMission.Text == LR && b.Immat == "F-TSTL" && b.Site.Nb("api_complete_reservation") == 0, b.Etat + " complete=" + b.Site.Nb("api_complete_reservation"));
        });
        Cas("46r", "reset AVEC annulation : réservation terminée, mission vide, combos modifiables et listes complètes", b =>
        {
            b.ChoisirAvion("F-TSTU"); Attendre(() => !b.MissionDansListe(LR), 3000);
            b.Reservation(); b.Voler(52.36, 13.50);
            b.Reponse = DialogResult.Yes; Reset(b);
            return (b.CbMission.Text == "" && b.CbMission.Enabled && b.CbImmat.Enabled && b.CbMission.Items.Count == 5 && b.CbImmat.Items.Count == 3 && b.Site.Nb("api_complete_reservation") == 1, b.Etat + " complete=" + b.Site.Nb("api_complete_reservation"));
        });
        Cas("46s", "deuxième vol sans envoi du premier (vrai redémarrage moteur, vol complet) : avion et mission toujours posés", b =>
        {
            b.ChoisirAvion("F-TSTU"); Attendre(() => !b.MissionDansListe(LR), 3000);
            b.Reservation(); b.Voler(52.36, 13.50);
            string fin1 = b.EtatVol;
            b.Poser("startDisabled", 0); // détection coupée 10 s après l'arrêt des moteurs
            b.Tick(true, true, 52.36, 13.50);
            string depart2 = b.EtatVol + "/" + b.CbMission.Text + "/" + b.Immat;
            b.Voler(48.72, 2.37);
            return (fin1 == "ended" && depart2 == "taxiing/" + LR + "/F-TSTL" && b.EtatVol == "ended" && b.CbMission.Text == LR && b.Immat == "F-TSTL",
                "fin du 1er=" + fin1 + ", départ du 2e=" + depart2 + ", fin du 2e=" + b.EtatVol + " " + b.Etat);
        });
        Cas("46t", "avion réservé absent de la flotte chargée : pas d'exception, mission posée (pas verrouillée vide)", b =>
        {
            b.Reservation();
            return (b.CbMission.Text == LR, b.Etat + " messages=" + b.Messages.Count);
        }, s => s.SansAvionReserve = true);
        Cas("46u", "deux missions choisies coup sur coup, réponse de la première en retard : avions de la deuxième", b =>
        {
            b.ChoisirMission("Alaska");
            b.ChoisirMission("Long Courrier");
            Attendre(() => b.Site.Nb("mission=Alaska") > 0, 3000); Attendre(() => false, 300);
            return (b.CbMission.Text == "Long Courrier" && b.AvionDansListe("F-TSTA") && !b.AvionDansListe("F-TSTU"), b.Etat);
        }, s => s.Delai = c => c.Contains("mission=Alaska") ? 700 : 0);

        // v. Dépannage : vol resté sans mission dans le carnet local, renvoyé par « Push to server ».
        Cas("46v", "vol sans mission renvoyé depuis le Flightbook : Lignes Régulières à choisir, vol envoyé puis retiré du carnet", b =>
        {
            File.WriteAllText(b.Carnet, System.Text.Json.JsonSerializer.Serialize(new List<Flight> { new Flight {
                immatriculation = "F-TSTL", departureICAO = "LFPO", arrivalICAO = "EDDB", departureFuel = 7487, arrivalFuel = 3174, mission = "", noteDuVol = 9,
                commentaire = "essai", payload = 28976, SimPlane = "AVION-TEST", departureTime = new DateTime(2026, 12, 19, 21, 3, 54), arrivalTime = new DateTime(2026, 12, 19, 22, 44, 7),
                GPSData = new List<GPSPoint>(), FlightParamsData = new List<FLightParamsSample>() } }));
            LocalPlanesDB.SetPlane("AVION-TEST", "F-TSTL");
            using (var carnet = new LocalFlightbookForm(b.Ctrl, b.Data) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000), ShowInTaskbar = false })
            {
                carnet.loadFlightbook(b.Carnet);
                carnet.Show();
                var liste = (ListView)typeof(LocalFlightbookForm).GetField("listView1", I).GetValue(carnet);
                liste.Items[0].Selected = true;
                string avant = null, apres = null; bool modifiable = false; int etape = 0;
                var t = new System.Windows.Forms.Timer { Interval = 500 };
                t.Tick += (s, e) =>
                {
                    var d = Application.OpenForms.OfType<SaveFlightDialog>().FirstOrDefault();
                    if (d == null) return;
                    b.Ui();
                    switch (etape++)
                    {
                        case 0: avant = d.Mission; modifiable = Combo(d, "cbMission").Enabled; Combo(d, "cbMission").SelectedItem = LR; break;
                        case 1: apres = d.Mission + "/" + d.Immat; ((Button)typeof(SaveFlightDialog).GetField("btnSave", I).GetValue(d)).PerformClick(); break;
                        case 6: t.Stop(); d.DialogResult = DialogResult.Cancel; break; // refus : ne pas rester bloqué
                    }
                };
                t.Start();
                b.Ui();
                typeof(LocalFlightbookForm).GetMethod("pushToServerToolStripMenuItem_Click", I).Invoke(carnet, new object[] { null, EventArgs.Empty });
                t.Stop(); t.Dispose();
                int restants = liste.Items.Count;
                return (avant == "" && modifiable && apres == LR + "/F-TSTL" && b.Site.Nb("api_import_vol_direct") == 1 && restants == 0,
                    "mission à l'ouverture='" + avant + "' modifiable=" + modifiable + ", choix='" + apres + "', envois=" + b.Site.Nb("api_import_vol_direct") + ", restants=" + restants + ", messages=" + string.Join(" | ", b.Messages));
            }
        });

        // ---- Demandes de JF du 19/12/2026 : avion verrouillé après l'arrêt des moteurs, flotte rechargée ----

        Cas("46w", "réservation : avion toujours verrouillé après l'arrêt des moteurs, et après un reset sans annulation", b =>
        {
            b.Reservation(); b.Voler(52.36, 13.50);
            string arret = b.EtatVol + "/" + b.Immat + "/" + b.CbImmat.Enabled;
            b.Reponse = DialogResult.No; Reset(b);
            return (arret == "ended/F-TSTL/False" && b.Immat == "F-TSTL" && !b.CbImmat.Enabled, "après l'arrêt=" + arret + ", après reset : " + b.Etat);
        });
        Cas("46x", "sans réservation : avion modifiable après l'arrêt des moteurs, comme avant", b =>
        {
            b.Reponse = DialogResult.No; // réservation refusée
            b.Reservation();
            b.Voler(52.36, 13.50);
            return (b.EtatVol == "ended" && b.Immat == "F-TSTA" && b.CbImmat.Enabled, "état=" + b.EtatVol + " " + b.Etat);
        });
        Cas("46y", "avion réservé ajouté sur le site après le lancement : flotte rechargée, avion posé, vol complet enregistré", b =>
        {
            int avant = b.Data.avions.Count;
            b.Site.SansAvionReserve = false;
            b.Reservation();
            Attendre(() => b.Immat == "F-TSTL", 3000);
            string pose = b.Etat; bool ok = b.Immat == "F-TSTL" && !b.CbImmat.Enabled && b.CbMission.Text == LR && !b.CbMission.Enabled && b.Site.Nb("api_consume_reservation") == 1;
            b.Voler(52.36, 13.50);
            string carnet = File.Exists(b.Carnet) ? File.ReadAllText(b.Carnet) : "";
            return (avant == 2 && ok && b.Data.avions.Count == 3 && b.EtatVol == "ended" && carnet.Contains("\"immatriculation\":\"F-TSTL\""),
                pose + ", flotte " + avant + " -> " + b.Data.avions.Count + ", consommée=" + b.Site.Nb("api_consume_reservation") + ", état=" + b.EtatVol + ", carnet " + (carnet.Contains("F-TSTL") ? "ok" : "sans l'avion"));
        }, s => s.SansAvionReserve = true);
        Cas("46z", "moteurs démarrés pendant le rechargement de la flotte : avion et mission posés, vol en cours, une seule question", b =>
        {
            b.Site.SansAvionReserve = false;
            b.Site.Delai = c => c.Contains("api_getFlotte") ? 900 : 0;
            b.Reservation();
            bool pasEncore = b.Immat != "F-TSTL";
            b.Poser("startDisabled", 0);
            for (int i = 0; i < 60; i++) b.Tick(true, true, 48.72, 2.37); // dont un tick n° 50 : nouvelle vérification ignorée
            Attendre(() => b.Immat == "F-TSTL", 4000);
            b.Tick(true, true, 48.72, 2.37);
            int questions = b.Messages.Count(m => m.StartsWith("Reservation found"));
            return (pasEncore && b.EtatVol == "taxiing" && b.Immat == "F-TSTL" && !b.CbImmat.Enabled && b.CbMission.Text == LR && !b.CbMission.Enabled && questions == 1,
                "rechargement en cours au démarrage=" + pasEncore + ", état=" + b.EtatVol + " " + b.Etat + ", questions=" + questions);
        }, s => s.SansAvionReserve = true);
        Cas("46aa", "avion réservé toujours introuvable après rechargement : avion à choisir, jamais vide et verrouillé, un seul rechargement", b =>
        {
            b.Reservation();
            Attendre(() => b.CbMission.Text == LR, 3000);
            string pose = b.Etat; bool ok = b.Immat == "" && b.CbImmat.Enabled;
            for (int i = 0; i < 120; i++) b.Tick(false, true, 48.72, 2.37);
            Attendre(() => false, 300);
            typeof(FlightRecCtrl).GetMethod("engineStopTimer_Tick", I).Invoke(b.Ctrl, new object[] { null, EventArgs.Empty });
            return (ok && b.CbImmat.Enabled && b.Site.Nb("api_getFlotte") == 2, pose + ", lectures de la flotte=" + b.Site.Nb("api_getFlotte") + " (lancement + 1)");
        }, s => s.SansAvionReserve = true);
        Cas("46ab", "avion réservé déjà connu : flotte pas rechargée", b =>
        {
            b.Reservation();
            return (b.Immat == "F-TSTL" && b.Site.Nb("api_getFlotte") == 1, "lectures de la flotte=" + b.Site.Nb("api_getFlotte") + " (lancement)");
        });
    }
}
