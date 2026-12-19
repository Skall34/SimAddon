using FSUIPC;
using SimAddonLogger;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

//using Microsoft.VisualBasic.ApplicationServices;

namespace SimDataManager
{
    public class LatLonPoint
    {
        public double Latitude { get; set; }
        public double Longitude { get; set; }

        public override string ToString()
        {
            string result=Latitude.ToString("0.000000") + "/" + Longitude.ToString("0.000000");
            return result;
        }
    }

    public class PositionSnapshot
    {
        //
        // Résumé :
        //     The location of the aircraft
        public LatLonPoint Location { get; set; }

        //
        // Résumé :
        //     The altitude of the aircraft
        public Double Altitude { get; set; }

        //
        // Résumé :
        //     The heading of the aircraft in degrees TRUE
        public double HeadingDegreesTrue { get; set; }

        //
        // Résumé :
        //     The pitch angle of teh aircraft in degrees
        public double PitchDegrees { get; set; }

        //
        // Résumé :
        //     The bank angle of the aircraft in degrees
        public double BankDegrees { get; set; }

        //
        // Résumé :
        //     The indicated airspeed of the aircraft in Knots
        public double IndicatedAirspeedKnots { get; set; }

        //
        // Résumé :
        //     True if the aircraft is on the ground.
        public bool IsOnGround { get; set; }

        public PositionSnapshot() { 
            Location = new LatLonPoint();
        }

        public PositionSnapshot(PositionSnapshot position)
        {
            Location = new LatLonPoint()
            {
                Latitude = position.Location.Latitude,
                Longitude = position.Location.Longitude
            };
            Altitude = position.Altitude;
            HeadingDegreesTrue = position.HeadingDegreesTrue;
            PitchDegrees = position.PitchDegrees;
            BankDegrees = position.BankDegrees;
            IndicatedAirspeedKnots = position.IndicatedAirspeedKnots;
            IsOnGround = position.IsOnGround;
        }

        public override string ToString()
        {
            return Location.ToString();
        }

    }

    public class simData
    {

        // =====================================
        // DECLARE OFFSETS YOU WANT TO USE HERE
        // =====================================
        //https://www.projectmagenta.com/all-fsuipc-offsets/
        private readonly Offset<byte> HourUTC= new Offset<byte>(0x023B);
        private readonly Offset<byte> MinUTC = new Offset<byte>(0x023C);
        private readonly Offset<byte> SecUTC= new Offset<byte>(0x23A);
        private readonly Offset<byte> DayOfYear = new Offset<byte>(0x23E);
        private readonly Offset<short> Year = new Offset<short>(0x240);

        private readonly Offset<string> startSituation = new Offset<string>(0x0024, 256);
        private readonly Offset<short> pauseIndicator = new Offset<short>(0x0264);

        private readonly Offset<short> magVariation    =  new Offset<short>(0x02A0);
        private readonly Offset<uint> airspeed         =   new Offset<uint>(0x02BC);
        private readonly Offset<int> verticalSpeed     =    new Offset<int>(0x02C8);

        private readonly Offset<int> landingVerticalSpeed = new Offset<int>(0x030C);

        private readonly Offset<short> COM1 = new Offset<short>(0x034E);
        private readonly Offset<short> COM1Stdby = new Offset<short>(0x311A);
        private Offset<byte> COM1Switch = new Offset<byte>(0x3123);

        private readonly Offset<short> squawk = new Offset<short>(0x0354);
        private readonly Offset<byte> squawkMode = new Offset<byte>(0x6D8C);

        private readonly Offset<short> onGround         = new Offset<short>(0x0366);
        private readonly Offset<byte> stallWarning       = new Offset<byte>(0x036C);
        private readonly Offset<byte> overSpeedWarning   = new Offset<byte>(0x036D);

        private readonly Offset<uint> initialized1 = new Offset<uint>(0x04D2);
        private readonly Offset<uint> initialized2 = new Offset<uint>(0x04D4);

        private readonly Offset<uint> gearRetractableFlag = new Offset<uint>(0x060C);

        private readonly Offset<uint> flapsAvailable = new Offset<uint>(0x0778);

        private readonly Offset<short> crashed          = new Offset<short>(0x0840);
        private readonly Offset<short> offRunwayCrashed = new Offset<short>(0x0848);

        private readonly Offset<short> engine1Firing = new Offset<short>(0x0894);
        private readonly Offset<short> engine2Firing = new Offset<short>(0x092C);
        private readonly Offset<short> engine3Firing = new Offset<short>(0x09C4);
        private readonly Offset<short> engine4Firing = new Offset<short>(0x0A5C);

        //fuel flows pounds / hour
        private readonly Offset<double> engine1FuelFlow = new Offset<double>(0x0918);
        private readonly Offset<double> engine2FuelFlow = new Offset<double>(0x09B0);
        private readonly Offset<double> engine3FuelFlow = new Offset<double>(0x0A48);
        private readonly Offset<double> engine4FuelFlow = new Offset<double>(0x0AE0);

        //manifold pressure in inches of mercury
        private readonly Offset<ushort> engine1ManifoldPressure = new Offset<ushort>(0x08C0);
        //RPM
        private readonly Offset<short> engine1RPM = new Offset<short>(0x0898);
        private readonly Offset<short> engine1RPMScaler = new Offset<short>(0x08C8);

        private readonly Offset<short> engineNumber = new Offset<short>(0x0AEC);

        private readonly Offset<uint> flapsPosition      = new Offset<uint>(0x0BE0);
        private readonly Offset<uint> gearPosition       = new Offset<uint>(0x0BF0);

        private readonly Offset<double> verticalAcceleration = new Offset<double>(0x3068);

        private readonly Offset<uint> avionicsMaster = new Offset<uint>(0x2E80);
        private readonly Offset<uint> batteryMaster  = new Offset<uint>(0x281C);

        private readonly Offset<string> flightNumber = new Offset<string>(0x3130, 12);
        private readonly Offset<string> tailNumber   = new Offset<string>(0x313C, 12);

        private readonly Offset<byte> readyToFLy = new Offset<byte>(0x3364);
        private readonly Offset<byte> inMenu =     new Offset<byte>(0x3365);

        private readonly Offset<string> aircraftModel = new Offset<string>(0x3500, 24);
        private readonly Offset<string> aircraftType =  new Offset<string>(0x3D00, 256);

        private readonly Offset<byte> viewMode = new Offset<byte>(0x8320);


        private PayloadServices payloadServices;
        //private readonly PlayerLocationInfo locationInfos = new PlayerLocationInfo();

        public FlightPerfs flightPerfs;
        public readonly List<Mission> missions;
        public readonly List<Avion> avions;
        public readonly List<Aeroport> aeroports;

        //private readonly string BASERURL = "https://script.google.com/macros/s/AKfycbyhK_pky8u_OUPNwtQJtpRSiWwE0gF64zHHkbbDJuY6I9-3jjegoiIIfJfV0QKcVC2IAg/exec";
        private string BASERURL;

        /// <summary>Adresse du site (réglage de SimAddon), en lecture seule pour les plugins.</summary>
        public string SiteBaseUrl => BASERURL;

        private bool _isConnectedToSim;

        // PoC SimBridge : pont UDP X-Plane (plugin SimBridge.xpl -> UDP 127.0.0.1:49180).
        // Inactif tant qu'aucune trame n'arrive (MSFS/P3D continuent de passer par FSUIPC/XUIPC).
        private readonly SimBridgeClient _bridge = new SimBridgeClient();
        private bool _bridgeStarted;

        /// <summary>Vrai si des trames SimBridge arrivent (X-Plane + plugin SimBridge.xpl installé).</summary>
        public bool IsSimBridgeActive => _bridgeStarted && _bridge.TryGetLatest(out _);

        // Connecteur sim choisi par l'utilisateur (menu "Simulator") :
        //   "auto" (défaut) = SimBridge dès que ses trames UDP arrivent, sinon FSUIPC/XUIPC
        //   "fsuipc"         = force FSUIPC (MSFS2020/2024, P3D) ou XUIPC (X-Plane)
        //   "simbridge"      = force le pont UDP SimBridge (X-Plane 12 + plugin SimBridge.xpl)
        private string _simConnector = "auto";

        public string SimConnector
        {
            get => _simConnector;
            set => _simConnector = string.IsNullOrEmpty(value) ? "auto" : value;
        }

        public void SetSimConnector(string mode) => SimConnector = mode;

        /// <summary>Source de données courante : SimBridge (UDP) si dispo, sinon FSUIPC.</summary>
        private bool UseBridge
        {
            get
            {
                if (_simConnector == "simbridge") return _bridgeStarted;
                if (_simConnector == "fsuipc") return false;
                return IsSimBridgeActive; // auto
            }
        }

        private bool TryGetBridgeFrame(out SimBridgeFrame f)
        {
            f = null;
            return UseBridge && _bridge.TryGetLatest(out f);
        }

        /// <summary>Nom de l'avion affiché dans l'UI X-Plane (acf_ui_name), via le pont SimBridge uniquement.</summary>
        public string GetAircraftUiName()
        {
            return TryGetBridgeFrame(out var f) ? f.AircraftUiName : "";
        }

        /// <summary>Moteurs en marche (1) / coupés (0), via le pont SimBridge uniquement ; null sinon (FSUIPC/XUIPC).</summary>
        public int[] GetEnginesRunning()
        {
            return TryGetBridgeFrame(out var f) ? f.EngRunning : null;
        }

        private SiteConnection SiteConnection;
        private string sessionToken;

        public bool isConnectedToSim { get {
                return (_isConnectedToSim);
            }
            //set {
            //    _isConnectedToSim = value;
            //}
        }

        /// <summary>Callsign de l'utilisateur authentifié sur le site (ex SKY0707).</summary>
        public string Callsign => SiteConnection.UserCallsign;

        private static HttpClient httpClient;

        private FlyingNetwork _flyingNetwork;

        public FlyingNetwork flyingNetwork {
            get { return _flyingNetwork; }
        }

        /// <param name="GSheetURL">URL du site.</param>
        /// <param name="bridgePort">Port UDP du pont SimBridge (défaut 49180 ; surchargeable pour les tests).</param>
        public simData(string GSheetURL, int bridgePort = SimBridgeClient.DefaultPort)
        {
            _isConnectedToSim = false;

            BASERURL = GSheetURL;

            aeroports = new List<Aeroport>();
            avions = new List<Avion>();
            missions = new List<Mission>();

            //flightPerfs = new FlightPerfs();
            SiteConnection = new SiteConnection(BASERURL);
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            ServicePointManager.DefaultConnectionLimit = 10;
            ServicePointManager.MaxServicePointIdleTime = 15000; //15s
            httpClient = new HttpClient();

            // PoC SimBridge : démarre le récepteur UDP (léger, inactif sans plugin X-Plane)
            try
            {
                _bridge.FrameReceived += OnBridgeFrame;
                _bridge.Start(bridgePort);
                _bridgeStarted = true;
            }
            catch (Exception ex)
            {
                Logger.WriteLine("SimBridgeClient non démarré : " + ex.Message);
            }
        }

        private long _bridgeFrames;
        private bool _bridgeLogged;

        /// <summary>Nombre de trames SimBridge reçues depuis le démarrage.</summary>
        public long BridgeFramesReceived => _bridgeFrames;

        /// <summary>Vrai si le pont SimBridge est la source active (mode auto ou forcé).</summary>
        public bool UsingBridge => UseBridge;

        private void OnBridgeFrame(SimBridgeFrame f)
        {
            Interlocked.Increment(ref _bridgeFrames);
            if (!_bridgeLogged)
            {
                _bridgeLogged = true;
                Logger.WriteLine("SimBridge: première trame UDP reçue (port " + SimBridgeClient.DefaultPort + ") — pont X-Plane actif, stall_warning dispo");
            }
        }

        /// <summary>Force la reconnexion au sim (utilisé quand on change de connecteur).</summary>
        public void Reconnect()
        {
            _isConnectedToSim = false;
            try { FSUIPCConnection.Close(); } catch { /* ignore */ }
        }

        public void useFlyingNetwork(string networkName)
        {
            if (networkName.Equals(FlyingNetwork.VATSIM, StringComparison.OrdinalIgnoreCase))
            {
                _flyingNetwork = new VATSIMFlyingNetwork();
            }
            else if (networkName.Equals(FlyingNetwork.IVAO, StringComparison.OrdinalIgnoreCase))
            {
                _flyingNetwork = new IVAOFlyingNetwork();
            }
            else
            {
                if (networkName.Equals(string.Empty))
                {
                    _flyingNetwork = null;
                    return;
                }
                throw new ArgumentException("Invalid network name");
            }
        }

        public async Task<string> loginToSite()
        {
            sessionToken = await SiteConnection.Login();
            Logger.WriteLine("Login result token: " + sessionToken);
            return sessionToken;
        }

        public void logoutFromSite()
        {
            SiteConnection.Logout();
            sessionToken = string.Empty;
        }

        public async Task<bool> checkSession(string token)
        {
            bool result = false;
            result = await SiteConnection.CheckSession(token);
            if (result) {
                //update the current token if session is valid
                sessionToken = token;
            }
            return result;
        }

        public bool isConnectedToSite()
        {
            return SiteConnection.Status == SiteConnection.ConnectionStatus.Connected;
        }

        public async Task<int> loadDataFromSheet()
        {
            // Lancer les tâches simultanément
            var tAirports = LoadAirportsFromSheet();
            var tData = LoadDataFromSheet();

            // Attendre les deux
            await Task.WhenAll(tAirports, tData).ConfigureAwait(false);

            // Optionnel : récupérer les résultats si besoin
            int resAirports = await tAirports;
            int resData = await tData;

            return resAirports + resData;
        }

        //get the fleet, and missions from the google sheet
        private async Task<int> LoadAirportsFromSheet()
        {
            int result = 0;

            //load the airports.
            this.aeroports.AddRange(await Aeroport.fetchAirports(BASERURL, DateTime.MinValue,sessionToken));
            //just in case, reload the statc values
            Logger.WriteLine("done loading airports database");
            //this.Cursor = Cursors.Default;
            return result;
        }

        public Reservation CheckReservation(string callsign)
        {
            Task<Reservation> result = ReservationMgr.CheckReservation(callsign, BASERURL,sessionToken);
            return result.Result;
        }

        public void ApplyReservation(string callsign, Reservation reservation)
        {
            _ = ReservationMgr.ApplyReservation(callsign, reservation, BASERURL, sessionToken);
        }

        public void CompleteReservation(string callsign, Reservation reservation)
        {
            _ = ReservationMgr.CompleteReservation(callsign, reservation, BASERURL,sessionToken);
            //mark the plane as not reserved 
            Avion avion = avions.Find(a => a.Immat == reservation.Immat);
            if (avion != null)
            {
                avion.Reserved = 0;
                avion.Status = Avion.PlaneStatus.Disponible;
            }
        }

        /// <summary>
        /// Récupère sur le site les missions compatibles avec le type de l'appareil choisi
        /// (api_getMissions.php?type=...). Renvoie null en cas d'erreur.
        /// </summary>
        public async Task<List<Mission>> FetchMissionsForTypeAsync(string planeType)
        {
            try
            {
                return await Mission.FetchMissionsFromSheet(httpClient, BASERURL, sessionToken, planeType);
            }
            catch (Exception ex)
            {
                Logger.WriteLine("FetchMissionsForTypeAsync: " + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// Récupère sur le site les avions habilités pour la mission choisie
        /// (api_getFlotte.php?mission=...). Renvoie null en cas d'erreur réseau ;
        /// une liste vide signifie qu'aucun avion n'est habilité pour cette mission.
        /// </summary>
        public async Task<List<Avion>> FetchAvionsForMissionAsync(string missionLibelle)
        {
            try
            {
                return await Avion.FetchAvionsFromSheet(httpClient, BASERURL, sessionToken, missionLibelle);
            }
            catch (Exception ex)
            {
                Logger.WriteLine("FetchAvionsForMissionAsync: " + ex.Message);
                return null;
            }
        }

        private async Task<int> LoadDataFromSheet()
        {
            int result = 0;
            List<Mission> missions = await Mission.FetchMissionsFromSheet(httpClient, BASERURL,sessionToken);           
            List<Avion> avions = await Avion.FetchAvionsFromSheet(httpClient, BASERURL,sessionToken);

            this.avions.Clear();
            this.missions.Clear();
            this.avions.AddRange(avions);
            this.missions.AddRange(missions);

            if (avions.Count == 0)
            {
                Logger.WriteLine("planes database is empty !");
            }
            if (missions.Count == 0)
            {
                Logger.WriteLine("No mission available !");
            }

            Logger.WriteLine("done loading planes and missions");
            return result;

            //this.Cursor = Cursors.Default;
        }

        private static bool updateInProgress = false;
        public async Task UpdatePlaneFromSheet()
        {
            if (updateInProgress)
            {
                Logger.WriteLine("UpdatePlaneFromSheet already in progress, skipping this call.");
                return;
            }
            // Liste vide : on sort AVANT de prendre le verrou (avant le 06/12/2026, il restait pris
            // pour toujours et bloquait aussi les statuts en vol).
            if (avions.Count == 0)
            {
                Logger.WriteLine("planes database is empty, cannot update planes status !");
                return;
            }
            updateInProgress = true;
            // Verrou tenu jusqu'à la réponse du site (avant le 08/12/2026, relâché aussitôt :
            // l'appel n'était pas attendu).
            try
            {
                await Avion.UpdateAvionsStatus(httpClient, avions, BASERURL, sessionToken);
            }
            catch (Exception ex)
            {
                Logger.WriteLine("UpdatePlaneFromSheet: " + ex.Message);
            }
            finally
            {
                updateInProgress = false;
            }
        }

        /// <summary>
        /// Avion de la flotte ; s'il n'y est pas (ajouté sur le site pendant que SimAddon tourne), la
        /// flotte est relue une fois et les avions inconnus y sont ajoutés (les autres ne changent pas :
        /// c'est le rôle de UpdatePlaneFromSheet). Rend null s'il est introuvable ou si le site ne
        /// répond pas. Avant le 19/12/2026, la réservation d'un tel avion laissait le vol sans avion.
        /// </summary>
        public async Task<Avion> TrouverAvionOuRelireFlotte(string immat)
        {
            Avion connu = avions.Find(a => a.Immat == immat);
            if (connu != null || string.IsNullOrEmpty(immat)) return connu;
            try
            {
                Logger.WriteLine("Avion " + immat + " absent de la flotte chargée : flotte relue sur le site");
                foreach (Avion lu in await Avion.FetchAvionsFromSheet(httpClient, BASERURL, sessionToken))
                {
                    if (lu.Immat != null && !avions.Exists(a => a.Immat == lu.Immat)) avions.Add(lu);
                }
                connu = avions.Find(a => a.Immat == immat);
                Logger.WriteLine("Avion " + immat + (connu != null ? " ajouté à la flotte" : " introuvable sur le site"));
            }
            catch (Exception ex)
            {
                Logger.WriteLine("TrouverAvionOuRelireFlotte: " + ex.Message);
            }
            return connu;
        }

        /// <summary>
        /// Avions lus sur le site (liste filtrée par mission) remplacés par ceux de la flotte de
        /// SimAddon, qui reprennent l'état lu. Sans cela, la liste de l'ACARS affichait des copies
        /// que ni la fin de réservation ni le rafraîchissement ne mettaient à jour : avion resté
        /// gris et non sélectionnable après un vol sur réservation (JF, 08/12/2026).
        /// </summary>
        public List<Avion> AvionsDeLaFlotte(List<Avion> lus)
        {
            var resultat = new List<Avion>();
            foreach (Avion lu in lus)
            {
                Avion connu = avions.Find(a => a.Immat == lu.Immat);
                if (connu != null)
                {
                    connu.ReprendreEtat(lu);
                    resultat.Add(connu);
                }
                else
                {
                    resultat.Add(lu);
                }
            }
            return resultat;
        }

        // Statuts en vol (api_update_status.php) : un seul envoi à la fois. Verrou propre à ces
        // statuts (avant le 06/12/2026, partagé avec UpdatePlaneFromSheet).
        private static readonly SemaphoreSlim _statusLock = new SemaphoreSlim(1, 1);
        private static TimeSpan _statusRetryDelay = TimeSpan.FromSeconds(5);
        private const int StatusMaxAttemptsFree = 3;

        /// <summary>
        /// Envoie le statut de l'avion au site. Le site ne remet l'avion « au sol » (FLOTTE.en_vol = 0)
        /// que sur flying=0 : ce message ne doit pas se perdre (06/12/2026 : avions restés « en vol »).
        /// - flying=1 (renvoyé toutes les 30 s) : sauté si un envoi est en cours, un seul essai.
        /// - flying=0 : attend la fin de l'envoi en cours, jamais sauté ; jusqu'à 3 essais si le site
        ///   est injoignable ou répond 5xx (pas sur un 4xx, jeton refusé par exemple).
        /// Rend true seulement si le site a répondu 2xx.
        /// Les suites tournent hors du fil de l'interface (ConfigureAwait(false)) : à la fermeture de
        /// SimAddon, ce fil est bloqué par un Sleep de 2 s. Limite : ce qui dépasse ces 2 s (attente
        /// d'un envoi en cours, nouvel essai à 5 s) est coupé par la fin du programme.
        /// </summary>
        public async Task<bool> UpdatePlaneStatus(int isFlying, Dictionary<string, string> planedata)
        {
            if (isFlying != 0)
            {
                if (!await _statusLock.WaitAsync(0).ConfigureAwait(false))
                {
                    Logger.WriteLine("UpdatePlaneStatus already in progress, skipping this call.");
                    return false;
                }
            }
            else
            {
                await _statusLock.WaitAsync().ConfigureAwait(false);
            }

            try
            {
                int maxAttempts = isFlying == 0 ? StatusMaxAttemptsFree : 1;
                for (int attempt = 1; ; attempt++)
                {
                    int code = await SendPlaneStatus(planedata).ConfigureAwait(false);
                    if (code >= 200 && code < 300) return true;
                    // 0 = site injoignable (exception)
                    bool retry = attempt < maxAttempts && (code == 0 || code >= 500);
                    if (!retry) return false;
                    Logger.WriteLine("UpdatePlaneStatus: new attempt " + (attempt + 1) + "/" + maxAttempts + " in " + _statusRetryDelay.TotalSeconds + " s");
                    await Task.Delay(_statusRetryDelay).ConfigureAwait(false);
                }
            }
            finally
            {
                _statusLock.Release();
            }
        }

        /// <summary>Un envoi à api_update_status.php. Rend le code HTTP, 0 si le site est injoignable.</summary>
        private async Task<int> SendPlaneStatus(Dictionary<string, string> planedata)
        {
            string phpUrl = BASERURL + "/api/api_update_status.php";
            Dictionary<string, string> dataToSend = new Dictionary<string, string>(planedata);
            dataToSend["session_token"] = sessionToken;

            var content = new FormUrlEncodedContent(dataToSend);

            try
            {
                var response = await httpClient.PostAsync(phpUrl, content).ConfigureAwait(false);

                if (response.StatusCode != System.Net.HttpStatusCode.OK)
                {
                    string responseContent = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    Logger.WriteLine("Erreur lors de l'envoi des données de vol : " + response.StatusCode);
                    // Affiche tout, même si c'est vide
                    string message = $"api_update_status return code: {response.StatusCode}\nRéponse brute:\n{responseContent}";
                    Logger.WriteLine(message);
                }
                else
                {
                    Logger.WriteLine("UpdatePlaneStatus OK");
                }

                return (int)response.StatusCode;
            }
            catch (Exception ex)
            {
                Logger.WriteLine("Exception lors de l'envoi des données de vol : " + ex.Message);
                if (ex.InnerException != null)
                {
                    Logger.WriteLine("Détail de l'erreur : " + ex.InnerException.Message);
                }
                return 0;
            }
        }

        private class FlightDataResponse
        {
            public string status{ get; set; }
            public string message { get; set; }
        }

        /// <summary>
        /// Interprète la réponse de api_import_vol_direct (S-01) : le vol n'est accepté que si
        /// le code HTTP est 2xx ET que le JSON dit "success". Les sites d'avant le 27/11/2026
        /// répondaient HTTP 200 avec status "error" pour un vol rejeté.
        /// </summary>
        public static (bool, string) InterpretFlightResponse(int httpStatus, string body)
        {
            FlightDataResponse responseData = null;
            try
            {
                if (!string.IsNullOrWhiteSpace(body))
                    responseData = System.Text.Json.JsonSerializer.Deserialize<FlightDataResponse>(body);
            }
            catch (System.Text.Json.JsonException)
            {
                responseData = null;
            }

            bool httpOk = httpStatus >= 200 && httpStatus < 300;
            if (responseData == null)
            {
                return (false, httpOk
                    ? "Unreadable answer from the site (maintenance ?). The flight is kept in the local flightbook."
                    : $"Site error (HTTP {httpStatus}). The flight is kept in the local flightbook.");
            }
            string msg = responseData.message ?? string.Empty;
            if (!httpOk || !string.Equals(responseData.status, "success", StringComparison.OrdinalIgnoreCase))
            {
                return (false, string.IsNullOrEmpty(msg) ? $"Flight rejected (HTTP {httpStatus})" : msg);
            }
            return (true, msg);
        }

        public async Task<(bool,string)> SendFlightDataToPhpAsync(Dictionary<string, string> flightData)
        {
            if (sessionToken == string.Empty)
            {
                Logger.WriteLine("SendFlightDataToPhpAsync: No valid session token, cannot send flight data.");
                return (false,"No valid session found.\n Please connect to the site (Menu file->login), and retry");
            }

            string phpUrl = BASERURL + "/api/api_import_vol_direct.php";

            Dictionary<string, string> dataToSend = new Dictionary<string, string>(flightData);
            dataToSend["session_token"] = sessionToken;

            var content = new FormUrlEncodedContent(dataToSend);

            try
            {
                var response = await httpClient.PostAsync(phpUrl, content);
                string responseContent = await response.Content.ReadAsStringAsync();

                // Affiche tout, même si c'est vide
                string message = $"Code: {response.StatusCode}\nRéponse brute:{responseContent}";
                Logger.WriteLine(message);

                // S-01 : un vol rejeté (status "error") n'est plus annoncé comme enregistré
                var (accepted, serverMessage) = InterpretFlightResponse((int)response.StatusCode, responseContent);
                Logger.WriteLine("Réponse du serveur : " + (accepted ? "accepté" : "refusé") + " : " + serverMessage);
                return (accepted, serverMessage);
            }
            catch (Exception ex)
            {
                Logger.WriteLine("Exception lors de l'envoi des données de vol : " + ex.Message);
                if (ex.InnerException != null)
                {
                    Logger.WriteLine("Détail de l'erreur : " + ex.InnerException.Message);
                }
                return (false,ex.Message);
            }
        }


        public async Task<float> GetFretOnAirport(string airportIdent)
        {
            string url = BASERURL + "/api/api_getFretByIcao.php?ICAO=" + airportIdent;
            url+= "&session_token=" + sessionToken;
            UrlDeserializer dataReader = new UrlDeserializer(httpClient,url);
            float fret = await dataReader.FetchFreightDataAsync();
            return fret;
        }


        public void OpenConnection()
        {
            try
            {
                FSUIPCConnection.Open();
                _isConnectedToSim = true;
                payloadServices = FSUIPCConnection.PayloadServices;
                FSUIPCConnection.Process();
                payloadServices.RefreshData();
                Logger.WriteLine("Connecté au sim via FSUIPC/XUIPC");
            }
            catch (Exception)
            {
                // Pas de FSUIPC/XUIPC (ex. X-Plane sans XUIPC) : si le pont SimBridge émet, on se connecte dessus.
                if (IsSimBridgeActive)
                {
                    _isConnectedToSim = true;
                    payloadServices = null;
                    Logger.WriteLine("Connecté au sim via SimBridge (UDP X-Plane)");
                }
                else
                {
                    throw;
                }
            }
        }

        public void CloseConnection()
        {
            FSUIPCConnection.Close();
        }

        public void Refresh()
        {
            // En mode SimBridge, les trames UDP arrivent en continu : rien à pomper côté FSUIPC.
            if (UseBridge) return;
            try
            {
                FSUIPCConnection.Process();
                payloadServices?.RefreshData();
            }catch(Exception)
            {
                _isConnectedToSim=false;
                throw;
            }
        }

        public DateTime GetSimDateTimeUTC()
        {
            if (TryGetBridgeFrame(out var bf))
            {
                return DateTimeOffset.FromUnixTimeMilliseconds(bf.TsMs).UtcDateTime;
            }
            DateTime result;
            if (isConnectedToSim == false)
            {
                result = DateTime.UtcNow;
            }
            else
            {
                //FSUIPC donne l'heure en UTC
                int year = Year.Value;
                int dayOfYear = DayOfYear.Value;
                int hour = HourUTC.Value;
                int minute = MinUTC.Value;
                int second = SecUTC.Value;
                try
                {
                    result = new DateTime(year, 1, 1, hour, minute, second, DateTimeKind.Utc);
                    result = result.AddDays(dayOfYear - 1);
                }
                catch (ArgumentOutOfRangeException ex)
                {
                    Logger.WriteLine($"GetSimDateTimeUTC: Invalid date/time values - Year: {year}, DayOfYear: {dayOfYear}, Hour: {hour}, Minute: {minute}, Second: {second}. Exception: {ex.Message}");
                    result = DateTime.UtcNow;
                }
            }
            return result;
        }

        public string GetStartSituation()
        {
            return startSituation.Value;
        }

        public bool IsPaused()
        {
            if (TryGetBridgeFrame(out var f)) return f.Paused != 0;
            return (pauseIndicator.Value != 0);
        }

        public bool GetReadyToFly()
        {
            // Pont SimBridge : le plugin X-Plane n'émet que quand un vol est chargé (flight loop actif),
            // donc "trame reçue" = avion chargé = prêt. Ne PAS tester AvionicsOn : au parking froid
            // l'avionics est OFF et on afficherait "Not Yet Available" à tort.
            if (TryGetBridgeFrame(out var f)) return true;
            return ((readyToFLy.Value == 0)&&(inMenu.Value == 0)&&(viewMode.Value < 4));
        }

        public double GetFuelWeight()
        {
            if (TryGetBridgeFrame(out var f)) return Math.Floor(f.FuelTotalKg);
            double result = 0;
            if (null != payloadServices)
            {
                result = Math.Floor(payloadServices.FuelWeightKgs);
            }
            return result;
        }

        public double GetPlaneWeight()
        {
            if (TryGetBridgeFrame(out var f)) return f.PlaneWeightKg;
            double result = 0;
            if (null != payloadServices)
            {
                result = payloadServices.GrossWeightKgs;
            }
            return result;
        }

        public void SetFuelWheight(double newFuelWeight)
        {
            if (null != payloadServices)
            {
                payloadServices.LoadFuelKgs(newFuelWeight, true);
                payloadServices.WriteChanges();
            }
        }

        public double GetMaxFuel()
        {
            if (null != payloadServices)
            {
                return payloadServices.FuelCapacityKgs;
            }
            else
            {
                return 0;
            }
        }

        public short GetOnground()
        {
            if (TryGetBridgeFrame(out var f)) return (short)f.OnGround;
            return onGround.Value;
        }

        public Double GetCargoWeight()
        {
            double result = 0;
            if (null != payloadServices)
            {
                result = payloadServices.PayloadWeightKgs;
            }
            return result;
        }

        public float GetCOM1()
        {
            if (TryGetBridgeFrame(out var f)) return (float)f.Com1Mhz;
            short bcdValue = COM1.Value;
            int thousands = (bcdValue >> 12) & 0xF;
            int hundreds = (bcdValue >> 8) & 0xF;
            int tens = (bcdValue >> 4) & 0xF;
            int ones = bcdValue & 0xF;

            int integerValue = thousands * 1000 + hundreds * 100 + tens * 10 + ones;

            // Si on sait que la virgule est après deux chiffres
            return 100 + integerValue / 100.0f;
        }

        /// <summary>
        /// Fréquence radio (MHz) vers le BCD FSUIPC à 2 décimales (0x034E, 0x311A) : 121.500 -> 0x2150.
        /// S-32 : passe par les kHz entiers arrondis ; l'ancien calcul en float tronquait
        /// (118.100 devenait 118.09 pour une fréquence sur cinq). Le 3e chiffre (25 kHz) est
        /// abandonné, comme le prévoit FSUIPC pour ces offsets.
        /// </summary>
        public static short FrequencyToBcd(double mhz)
        {
            int khz = (int)Math.Round(mhz * 1000.0);
            int integerValue = (khz - 100000) / 10;
            if (integerValue < 0) integerValue = 0;
            if (integerValue > 9999) integerValue = 9999;
            return (short)((((integerValue / 1000) % 10) << 12) |
                           (((integerValue / 100) % 10) << 8) |
                           (((integerValue / 10) % 10) << 4) |
                           (integerValue % 10));
        }

        public void SetCOM1(float newValue)
        {
            COM1.Value = FrequencyToBcd(newValue);
        }

        public float GetCOM1Stdby()
        {
            if (TryGetBridgeFrame(out var f)) return (float)f.Com1StdbyMhz;
            short bcdValue = COM1Stdby.Value;
            int thousands = (bcdValue >> 12) & 0xF;
            int hundreds = (bcdValue >> 8) & 0xF;
            int tens = (bcdValue >> 4) & 0xF;
            int ones = bcdValue & 0xF;

            int integerValue = thousands * 1000 + hundreds * 100 + tens * 10 + ones;

            // Si on sait que la virgule est après deux chiffres
            return 100 + integerValue / 100.0f;
        }

        public void SetCOM1Stdby(float newValue)
        {
            COM1Stdby.Value = FrequencyToBcd(newValue);
        }

        public void SwitchCOM1() {
            // Toggle the COM1 switch value
            //COM1Switch.Value = (byte)8; //2^3 = COM1 swap
            FSUIPCConnection.SendControlToFS(FsControl.COM_STBY_RADIO_SWAP, 0);
        }


        public int GetSquawk()
        {
            if (TryGetBridgeFrame(out var f)) return f.Squawk;
            short bcdValue = squawk.Value;
            int thousands = (bcdValue >> 12) & 0xF;
            int hundreds = (bcdValue >> 8) & 0xF;
            int tens = (bcdValue >> 4) & 0xF;
            int ones = bcdValue & 0xF;
            int integerValue = thousands * 1000 + hundreds * 100 + tens * 10 + ones;
            return integerValue;
        }

        public void SetSquawk(int newValue)
        {
            // Convertir la valeur en BCD
            short bcdValue = (short)((((newValue / 1000) % 10) << 12) |
                                     (((newValue / 100) % 10) << 8) |
                                     (((newValue / 10) % 10) << 4) |
                                     (newValue % 10));
            squawk.Value = bcdValue;
        }

        //transponder mode off=0,stdby=1,on=2,test=3
        public byte GetSquawkMode()
        {
            if (TryGetBridgeFrame(out var f)) return (byte)f.SquawkMode;
            return squawkMode.Value;
        }
        public void SetSquawkMode(byte value) {
            squawkMode.Value = value;
        }


        public double GetMagVariation()
        {
            if (TryGetBridgeFrame(out var f)) return f.MagvarDeg;
            return ((double)this.magVariation.Value) * 360 / 65536;
        }

        public double GetAirSpeed()
        {
            if (TryGetBridgeFrame(out var f)) return f.IasKt;
            return (double)this.airspeed.Value / 128d;
        }

        public double GetVerticalSpeed()
        {
            if (TryGetBridgeFrame(out var f)) return f.VsFpm;
            return ((double)verticalSpeed.Value/256 ) * 60 * 3.28084;
        }

        public double GetVerticalAcceleration()
        {
            if (TryGetBridgeFrame(out var f)) return f.VertAccelMs2;
            return verticalAcceleration.Value;
        }

        public double GetLandingVerticalSpeed()
        {
            if (TryGetBridgeFrame(out var f)) return f.VsFpm;
            return ((double)landingVerticalSpeed.Value/256) * 60 * 3.28084;
        }

        public byte GetStallWarning()
        {
            // Pont SimBridge : le plugin envoie stall_warning=1 si annonciateur cockpit OU flag
            // flightmodel OU ratio >= 0.9 OU AoA >= AoA d'alerte (robuste pour avions SASL/REP).
            if (TryGetBridgeFrame(out var f))
                // Bretelles côté SimAddon : StallWarningEffective applique le guard au sol,
                // StallByAoA couvre les avions sans REP (fallback 15 deg).
                return (byte)((f.StallWarningEffective != 0 || f.StallByAoA) ? 1 : 0);
            return stallWarning.Value;
        }

        /// <summary>
        /// Vrai si l'appareil a au moins 2 moteurs et qu'au moins un est arrêté pendant qu'au moins un autre tourne
        /// (arrêt partiel d'un moteur, ex. exercice moteur coupé sur bimoteur).
        /// </summary>
        public bool IsAnyEngineCut()
        {
            if (TryGetBridgeFrame(out var f)) return f.IsAnyEngineCut;
            short n = engineNumber.Value;
            if (n < 2) return false;
            short[] firings = { engine1Firing.Value, engine2Firing.Value, engine3Firing.Value, engine4Firing.Value };
            bool anyRunning = false, anyCut = false;
            for (int i = 0; i < n && i < 4; i++)
            {
                if (firings[i] == 1) anyRunning = true; else anyCut = true;
            }
            return anyCut && anyRunning;
        }

        public byte GetOverspeedWarning()
        {
            if (TryGetBridgeFrame(out var f)) return (byte)f.OverspeedWarning;
            return overSpeedWarning.Value;
        }

        public short GetCrashedFlag()
        {
            if (TryGetBridgeFrame(out var f)) return (short)f.Crashed;
            return crashed.Value;
        }

        public short GetOffRunwayCrashed()
        {
            if (TryGetBridgeFrame(out var f)) return 0; // le pont ne distingue pas off-runway (schéma v2)
            return offRunwayCrashed.Value;
        }

        public uint GetGearRetractableFlag()
        {
            if (TryGetBridgeFrame(out var f)) return (uint)f.GearRetractable;
            return gearRetractableFlag.Value;
        }

        public uint GetAvionicsMaster()
        {
            if (TryGetBridgeFrame(out var f)) return (uint)f.AvionicsOn;
            return avionicsMaster.Value;
        }

        public uint GetBatteryMaster()
        {
            if (TryGetBridgeFrame(out var f)) return (uint)f.BatteryOn;
            return batteryMaster.Value;
        }

        public byte GetViewMode()
        {
            if (TryGetBridgeFrame(out var f)) return (byte)f.ViewType;
            return viewMode.Value;
        }

        public bool GetIsGearUp()
        {
            if (TryGetBridgeFrame(out var f)) return f.GearDeploy < 0.01; // train rentré
            // gear down = 16383
            return gearPosition.Value == 0;
        }

        public uint GetFlapsAvailableFlag()
        {
            if (TryGetBridgeFrame(out var f)) return (uint)f.FlapsAvailable;
            return flapsAvailable.Value;
        }

        public uint GetFlapsPosition()
        {
            if (TryGetBridgeFrame(out var f)) return (uint)(f.FlapsRatio * 16383); // échelle FSUIPC 0..16383
            return flapsPosition.Value;
        }

        public bool IsAtLeastOneEngineFiring()
        {
            if (TryGetBridgeFrame(out var f))
            {
                for (int i = 0; i < f.NumEngines && i < f.EngRunning.Length; i++)
                    if (f.EngRunning[i] == 1) return true;
                return false;
            }
            bool result = false;
            switch (this.engineNumber.Value)
            {
                case (1):
                    {
                        result = (engine1Firing.Value == 1);
                    }; break;
                case (2):
                    {
                        result = (engine1Firing.Value == 1) ||
                                                 (engine2Firing.Value == 1);
                    }; break;
                case (3):
                    {
                        result = (engine1Firing.Value == 1) ||
                                                 (engine2Firing.Value == 1) ||
                                                 (engine3Firing.Value == 1);
                    }; break;
                case (4):
                    {
                        result = (engine1Firing.Value == 1) ||
                                                 (engine2Firing.Value == 1) ||
                                                 (engine3Firing.Value == 1) ||
                                                 (engine4Firing.Value == 1);
                    }; break;
            }
            return result;
        }

        public double GetFuelFlow()
        {
            if (TryGetBridgeFrame(out var f))
            {
                // le pont envoie kg/s par moteur ; FSUIPC attend du kg/h
                double sum = 0;
                foreach (var ff in f.EngFfKgS) sum += ff;
                return sum * 3600.0;
            }
            double totalFuelFlow = 0;
            int engineCount = this.engineNumber.Value;
            switch (engineCount)
            {
                case (1):
                    {
                        totalFuelFlow = engine1FuelFlow.Value;
                    }; break;
                case (2):
                    {
                        totalFuelFlow = engine1FuelFlow.Value + engine2FuelFlow.Value;
                    }; break;
                case (3):
                    {
                        totalFuelFlow = engine1FuelFlow.Value + engine2FuelFlow.Value + engine3FuelFlow.Value;
                    }; break;
                case (4):
                    {
                        totalFuelFlow = engine1FuelFlow.Value + engine2FuelFlow.Value + engine3FuelFlow.Value + engine4FuelFlow.Value;
                    }; break;
            }
            return totalFuelFlow;
        }

        public int GetEngine1RPM()
        {
            if (TryGetBridgeFrame(out var f)) return f.EngN1Pct.Length > 0 ? (int)f.EngN1Pct[0] : 0; // PoC : % N1 (pas de RPM direct dans XP12)
            int rpmScaler = engine1RPMScaler.Value;
            if (rpmScaler == 0)
            {
                rpmScaler = 1;
            }
            return (engine1RPM.Value * rpmScaler) / 65536;
        }

        public int GetEngine1ManifoldPressure()
        {
            if (TryGetBridgeFrame(out var f)) return f.EngMapInHg.Length > 0 ? (int)(f.EngMapInHg[0] * 1024) : 0; // échelle FSUIPC 0x08C0
            return (int)(engine1ManifoldPressure.Value / 1024);
        }

        public PositionSnapshot GetPosition()
        {
            if (TryGetBridgeFrame(out var bf))
            {
                // Pont SimBridge : position directement depuis la trame (sinon FSUIPC est mort en mode bridge)
                PositionSnapshot bp = new PositionSnapshot();
                bp.Altitude = bf.AltFt;
                bp.Location.Latitude = bf.Lat;
                bp.Location.Longitude = bf.Lon;
                bp.BankDegrees = bf.Bank;
                bp.IsOnGround = bf.OnGround == 1;
                bp.HeadingDegreesTrue = bf.HdgTrue;
                bp.IndicatedAirspeedKnots = bf.IasKt;
                bp.PitchDegrees = bf.Pitch;
                return bp;
            }
            FsPositionSnapshot pt = FSUIPCConnection.GetPositionSnapshot();
            PositionSnapshot position = new PositionSnapshot();
            position.Altitude = pt.Altitude.Feet;
            position.Location.Latitude = pt.Location.Latitude.DecimalDegrees;
            position.Location.Longitude = pt.Location.Longitude.DecimalDegrees;
            position.BankDegrees = pt.BankDegrees;
            position.IsOnGround = pt.IsOnGround;
            position.HeadingDegreesTrue = pt.HeadingDegreesTrue;
            position.IndicatedAirspeedKnots = pt.IndicatedAirspeedKnots;
            position.PitchDegrees = pt.PitchDegrees;
            return position;


        }

        public string GetAircraftType()
        {
            if (TryGetBridgeFrame(out var f)) return f.AircraftType;
            return aircraftType.Value;
        }
        public string GetAircraftModel()
        {
            if (TryGetBridgeFrame(out var f)) return f.AircraftModel;
            return aircraftModel.Value;
        }

        public string GetFlightNumber()
        {
            if (TryGetBridgeFrame(out var f)) return f.TailNumber; // pas de callsign solo dans XP12 : immat a la place
            return flightNumber.Value;
        }


        public string GetTailNumber()
        {
            if (TryGetBridgeFrame(out var f)) return f.TailNumber;
            return tailNumber.Value;
        }

        public double GetPayload()
        {
            if (TryGetBridgeFrame(out var f))
            {
                double adjusted = f.PayloadKg - 80; // retire le poids du pilote, comme payloadServices
                return adjusted < 0 ? 0 : adjusted;
            }
            if (payloadServices != null)
            {
                double adujstedPayload = payloadServices.PayloadWeightKgs-80;
                if (adujstedPayload < 0)
                {
                    adujstedPayload = 0;
                }
                //remove the pilot weight from this payload
                return adujstedPayload;
            }
            else
            {
                return 0;
            }
        }


    }
}
