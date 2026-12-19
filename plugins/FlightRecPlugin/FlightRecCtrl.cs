using FlightRecPlugin.Properties;
using SimAddonPlugin;
using SimDataManager;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using SimAddonLogger;
using System.Reflection;
using System.Windows.Forms.VisualStyles;
using System.IO;
using System.Drawing.Imaging;
using System.Threading.Tasks;
using System.Text;
using FSUIPC;
using System.Net.Http;
using System.Globalization;
using Newtonsoft.Json;
using static SimAddonPlugin.ISimAddonPluginCtrl;

namespace FlightRecPlugin
{
    public partial class FlightRecCtrl : UserControl, ISimAddonPluginCtrl
    {
        const string name = "Recorder";
        Version? version;

        DebugForm dbg;
        bool simReady;
        bool isPaused;
        private TimeSpan pauseTime;
        private DateTime pauseStartTime;
        private DateTime pauseEndTime;
        private bool isRecording;

        private bool atLeastOneEngineFiring;
        private bool stopEngineConfirmed;
        private int startDisabled; // if startDisabled==0, then start is possible, if not, start is disabled. each 100ms, the counter will be decremented
        private int endDisabled;

        PositionSnapshot _currentPosition;
        PositionSnapshot _startPosition;
        PositionSnapshot _endPosition;

        private Aeroport localAirport;
        private Avion currentPlane;

        private double _startFuel;
        private double _endFuel;
        private double _endPayload;
        private short _note;

        private DateTime _startTime;
        private DateTime _endTime;
        private DateTime _simStartTime;
        private DateTime _simEndTime;

        private DateTime _airborn;
        private DateTime _notAirborn;

        public bool onGround;
        private bool gearIsUp;
        private uint flapsPosition;
        private bool _planeReserved;
        // Avion et indicatif déclarés « en vol » au site (dernier flying=1 accepté) : le flying=0 de
        // fin de vol libère CET avion, même si la sélection ou la zone d'indicatif ont changé depuis
        // (06/12/2026 : avions restés « en vol » sur le site).
        private string _immatDeclareeEnVol;
        private string _indicatifDeclareEnVol;
        private double _currentFuel;
        private bool _refuelDetected;
        private bool _noEngineFlight;

        LocalFlightBook localFlightBook;
        private GPSRecorder GPSRecorder;
        private FlightParamsRecorder flightParamsRecorder;

        private readonly FlightPerfs flightPerfs;

        /// <summary>Historique des événements du vol (décrochage, coupure/redémarrage moteur, ...) pour la page web.</summary>
        public readonly FlightEventsLog EventsLog = new FlightEventsLog();

        /// <summary>Vrai si la mission sélectionnée est une mission de contrôle (EstControle=1).</summary>
        private bool MissionCouranteEstControle =>
            data.missions != null && !string.IsNullOrEmpty(cbMission.Text)
            && data.missions.Any(m => m.Libelle == cbMission.Text && m.EstControle == 1);

        private ReservationMgr.ReservationStatus reservationStatus = ReservationMgr.ReservationStatus.Unknown;
        private Reservation reservation;
        private static bool checkingReservation = false;

        private bool staticValuesReadOnce = false;
        // vrai pendant le rechargement de la combo immat après un changement de mission (évite de re-filtrer les missions)
        private bool updatingImmatFromMission = false;
        private simData data;

        public event ISimAddonPluginCtrl.OnTalkHandler OnTalk;
        public event ISimAddonPluginCtrl.UpdateStatusHandler OnStatusUpdate;
        public event ISimAddonPluginCtrl.OnSimEventHandler OnSimEvent;
        public event ISimAddonPluginCtrl.OnShowMsgboxHandler OnShowMsgbox;
        public event ISimAddonPluginCtrl.OnShowDialogHandler OnShowDialog;

        private string executionFolder;

        private enum STATE
        {
            WAITING,
            TAXIING,
            INFLIGHT,
            GLIDING,
            ENDED
        };

        private STATE currentState = STATE.WAITING;

        /// <summary>État courant du vol, clé normalisée pour l'affichage externe (page d'accueil) : waiting/taxiing/inflight/gliding/ended.</summary>
        public string FlightStateKey => currentState.ToString().ToLowerInvariant();

        private enum EVENT
        {
            NONE,
            ENGINESTART,
            TAKEOFF,
            LANDING,
            ENGINESTOP,
            CRASHING
        };


        private void UpdateStatus(string message)
        {
            if (OnStatusUpdate != null)
            {
                OnStatusUpdate(this, message);
            }
        }
        private void SimEvent(SimEventArg eventArg)
        {
            if (OnSimEvent != null)
            {
                OnSimEvent(this, eventArg);
            }
        }

        private void SimEvent(SimEventArg.EventType eventType)
        {
            if (OnSimEvent != null)
            {
                SimEventArg eventArg = new SimEventArg();
                eventArg.reason = eventType;
                OnSimEvent(this, eventArg);
            }
        }

        public DialogResult ShowMsgBox(string text, string caption, MessageBoxButtons buttons)
        {
            if (OnShowMsgbox != null)
            {
                return OnShowMsgbox(this, text, caption, buttons);
            }
            else
            {
                //if the caller did not managed this, consider a cancel. (could have been ignore also ?)
                return DialogResult.Cancel;
            }
        }


        public FlightRecCtrl()
        {
            InitializeComponent();

            Logger.WriteLine("Starting...");
            Assembly? assembly = Assembly.GetEntryAssembly();
            version = assembly.GetName().Version;
            //utilisation de la nouvelle classe de combobox item pour mettre des elements non selectionables
            this.cbImmat.ValueMember = "visibleName";
            this.cbImmat.DisplayMember = "visibleName";

            simReady = false;

            //get the google sheet API url from the app settings
            //initialise des variables qui servent à garder un état.
            cbNote.SelectedItem = 8;
            atLeastOneEngineFiring = false;
            stopEngineConfirmed = false;

            _startTime = DateTime.UnixEpoch;
            _endTime = DateTime.UnixEpoch;
            _simStartTime = DateTime.UnixEpoch;
            _simEndTime = DateTime.UnixEpoch;

            _airborn = DateTime.UnixEpoch;
            _notAirborn = DateTime.UnixEpoch;

            _startFuel = 0;
            _endFuel = 0;
            _currentFuel = 0;
            _refuelDetected = false;
            _endPayload = 0;
            _noEngineFlight = false;

            pauseTime = TimeSpan.Zero;
            isPaused = false;
            isRecording = false;

            lbStartFuel.Text = "Not Yet Available";
            lbEndFuel.Text = "Waiting end flight ...";
            lbStartIata.Text = "Not Yet Available";
            lbEndIata.Text = "Waiting end flight ...";
            lbStartPosition.Text = "Not Yet Available";
            lbEndPosition.Text = "Waiting end flight ...";
            lbStartTime.Text = "--:--";
            lbEndTime.Text = "--:--";
            lbPayload.Text = "Not Yet Available";
            lbTimeAirborn.Text = "--:--";
            lbTimeOnGround.Text = "--:--";
            lbLibelleAvion.Text = "Not Yet Available";

            onGround = true;
            gearIsUp = false;
            flapsPosition = 0;

            //recupere le callsign qui a été sauvegardé en settings de l'application
            this.tbCallsign.Text = Settings.Default.callsign;
            //desactive le bouton de maj du setting. Il sera reactivé si le callsign est modifié.
            btnSaveSettings.Enabled = false;

            localFlightBook = new LocalFlightBook();
            flightPerfs = new FlightPerfs();
            GPSRecorder = new GPSRecorder();
            flightParamsRecorder = new FlightParamsRecorder();
        }


        public void SetWindowMode(ISimAddonPluginCtrl.WindowMode mode)
        {
            if (mode == ISimAddonPluginCtrl.WindowMode.COMPACT)
            {
                splitContainer1.Panel1Collapsed = true;
            }
            else
            {
                splitContainer1.Panel1Collapsed = false;
            }
        }

        public string getName()
        {
            return name;
        }

        public void init(ref simData _data)
        {
            data = _data;

            RemplirComboImmat();
            RemplirComboMissions();
            ApplyMissionInitiale();

            //send the callsign event
            SimEventArg eventArg = new SimEventArg();
            eventArg.reason = SimEventArg.EventType.SETCALLSIGN;
            eventArg.value = tbCallsign.Text;
            SimEvent(eventArg);

            timerUpdateStaticValues.Start();
            timerUpdateFleetStatus.Start();

            this.Enabled = true;

            UpdateStatus("FlightRecorder is ready");
            Logger.WriteLine("FlightRecorder is ready");
        }

        public async void FormClosing(object sender, FormClosingEventArgs e)
        {
            //need to ask for save before close
            string message = "Confirm close ACARS ?";
            DialogResult res = DialogResult.OK;
            if (e.CloseReason == CloseReason.UserClosing)
            {
                res = ShowMsgBox(message, "Closing", MessageBoxButtons.OKCancel);
            }
            if (res == DialogResult.OK)
            {
                this.Cursor = Cursors.WaitCursor;
                // Libère l'avion sur le fichier en cas de fermeture de l'acars avant la fin du vol

                //stop the timer
                updatePlaneStatusTimer.Stop();

                UpdatePlaneStatus(0);

                System.Threading.Thread.Sleep(2000);
                this.Cursor = Cursors.Default;

                //if the reservation is ongoing, we need to free the reservation
                if (reservationStatus == ReservationMgr.ReservationStatus.Accepted)
                {
                    data.CompleteReservation(Settings.Default.callsign, reservation);
                }

            }
            else
            {
                // Si l'utilisateur clique sur Annuler, annule la fermeture de la fenêtre.
                Logger.WriteLine("close canceled by user");
                e.Cancel = true;
            }
        }

        public TabPage registerPage()
        {
            //parent.SuspendLayout();
            TabPage pluginPage = new TabPage();
            pluginPage.Text = getName();
            pluginPage.Controls.Add(this);
            this.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            this.Dock = DockStyle.Fill;
            this.Padding = new Padding(0);
            this.Margin= new Padding(0);
            pluginPage.Visible = true;
            return pluginPage;
            //parent.TabPages.Add(pluginPage);
            //parent.ResumeLayout();
        }

        private bool detectEngineStart(situation currentFlightStatus)
        {
            bool result = false;
            //on va verifier l'etat des moteurs :
            //sauvegarde l'etat precedent des moteurs
            bool _previousEngineStatus = atLeastOneEngineFiring;

            //si aucun moteur de tournait, mais que maintenant, au moins un moteur tourne, on commence a enregistrer.
            //on va memoriser les etats de carburant, et l'heure. On récupere aussi quel est l'aeroport.

            //test pour savoir si on est vraiment pret à voler. On le sim doit etre pret, et le pilote dans le cockpit
            //(viewmode à moins de 4 sur msfs (pas de pb de viewmode avec xplane apparement)
            //c'est pour eviter d'etre detecté à DGTK si on demarre directement sur la piste moteurs allumés.

            if ((!_previousEngineStatus && currentFlightStatus.isAtLeastOneEngineFiring) && (startDisabled == 0))
            {
                //garde le nouvel etat.
                atLeastOneEngineFiring = currentFlightStatus.isAtLeastOneEngineFiring;
                stopEngineConfirmed = false;
                if (engineStopTimer.Enabled)
                {
                    Logger.WriteLine("Engine stop canceled. Validation timer stopped");
                    engineStopTimer.Stop();
                }
                //on a detecté un demarrage moteur
                result = true;
                Logger.WriteLine("Engine start detected. onGround=" + onGround.ToString() + " startDisabled=" + startDisabled.ToString());
            }
            return result;
        }

        private bool detectEngineStop(situation currentFlightStatus)
        {
            bool result = false;
            //on va verifier l'etat des moteurs :
            //sauvegarde l'etat precedent des moteurs
            bool _previousEngineStatus = atLeastOneEngineFiring;
            //si un moteur tournait, mais que maintenant, plus aucun moteur ne tourne, on arrete d'enregistrer.
            if (_previousEngineStatus && !currentFlightStatus.isAtLeastOneEngineFiring)
            {
                //garde le nouvel etat.
                atLeastOneEngineFiring = currentFlightStatus.isAtLeastOneEngineFiring;
                if (endDisabled == 0)
                {
                    Logger.WriteLine("Potential engine stop detected. Start validation timer");
                    engineStopTimer.Start();
                }
            }

            if (stopEngineConfirmed)
            {
                //the engine stop has been confirmed by the timer.
                result = true;
                //reset the flag to detect the engine stop again later.
                stopEngineConfirmed = false;
            }
            return result;
        }

        private void measureTakeoffPerfs(situation currentFlightStatus)
        {
            //we just took off ! read the plane weight
            flightPerfs.takeOffWeight = currentFlightStatus.planeWeight;
            // on veut afficher la date
            _airborn = DateTime.Now; //data.GetSimDateTimeUTC();

            flightPerfs.takeOffTime = _airborn;
            if (lbTimeAirborn.Text == "--:--")
            {
                this.lbTimeAirborn.Text = _airborn.ToString("HH:mm");
            }

            // On cache le label du Fret après le décollage. On en a plus besoin
            this.lbFret.Visible = false;
            //on grise le bouton save flight en vol
            btnSubmit.Enabled = false;
            submitFlightToolStripMenuItem.Enabled = false;

            //just incase of rebound during takeoff, reset the onground label
            lbTimeOnGround.Text = "--:--";

        }

        private bool detectTakeoff(situation currentFlightStatus)
        {
            bool result = false;
            //check if we are in the air
            if (currentFlightStatus.onGround == 0)
            {
                //yes, we are airborn.
                //check if we were already airborn
                if (onGround)
                {
                    //we were on ground, and now we are airborn.
                    //filter to only consider the first takeoff
                    if (_airborn == DateTime.UnixEpoch)
                    {
                        //only take the first takeoff for takeoff time. To manage rebounds when landing.
                        Logger.WriteLine("Takeoff detected !");
                        UpdateStatus("In flight");
                        //keep memory that we're airborn
                        onGround = false;
                        result = true;
                    }
                }
            }
            return result;
        }

        private void measureLandingPerfs(situation currentFlightStatus)
        {
            //only update the touchDownVSpeed if we've been airborn once
            flightPerfs.landingSpeed = currentFlightStatus.airSpeed;
            flightPerfs.landingVSpeed = currentFlightStatus.verticalSpeed;
            flightPerfs.landingWeight = currentFlightStatus.planeWeight;

            _notAirborn = DateTime.Now; //data.GetSimDateTimeUTC();

            flightPerfs.landingTime = _notAirborn;

            if (lbTimeOnGround.Text == "--:--")
            {
                this.lbTimeOnGround.Text = _notAirborn.ToString("HH:mm");
            }
        }

        private bool detectLanding(situation currentFlightStatus)
        {
            bool result = false;
            double currentFuel = currentFlightStatus.currentFuel;
            //we are on ground, check if we were airborn before
            if (currentFlightStatus.onGround == 1)
            {
                if (!onGround)
                {
                    //we were airborn, and now we are on ground.
                    DateTime now = DateTime.Now; //data.GetSimDateTimeUTC();
                    if (now - _airborn >= TimeSpan.FromSeconds(30))
                    {
                        Logger.WriteLine("Landing detected !");
                        UpdateStatus("On ground");
                        result = true;

                        onGround = true;

                        //enable the save button
                        btnSubmit.Enabled = true;
                        submitFlightToolStripMenuItem.Enabled = true;
                        SimEvent(SimEventArg.EventType.LANDING);
                    }
                    else
                    {
                        Logger.WriteLine("take off rebound detected. Just ignore");
                    }
                }

                //si on est au sol, et qu'on a lu une valeur de fuel, ET le fuel augmente, on detecte un refuel !
                if (!_refuelDetected && (_currentFuel > 0) && (currentFuel > _currentFuel))
                {
                    _refuelDetected = true;
                    //on detecte un refuel !
                    //il faut peut-être faire un reset ?
                    Logger.WriteLine("Refuel detected ! new fuel " + currentFuel + " > " + _currentFuel + " (old fuel))");
                    //this.WindowState = FormWindowState.Normal;
                    _currentFuel = currentFuel;
                }
            }
            return result;
        }

        private bool detectCrash(situation currentFlightStatus)
        {
            bool result = false;
            //check for crashes
            if ((currentFlightStatus.offRunwayCrashed != 0) && (!flightPerfs.overRunwayCrashed))
            {
                Logger.WriteLine("off runway crashed detected");
                flightPerfs.overRunwayCrashed = true;
                result = true;
                //getEndOfFlightData();
            }
            if ((currentFlightStatus.crashedFlag != 0) && (!flightPerfs.crashed))
            {
                Logger.WriteLine("crash detected");
                flightPerfs.crashed = true;
                result = true;
                //getEndOfFlightData();
            }
            return result;
        }

        // async seulement pour relire la flotte quand l'avion réservé n'y est pas (rare) ; sinon tout se
        // passe dans l'appel, comme avant. checkingReservation reste vrai pendant l'attente du site.
        private async void checkReservation()
        {

            if (!checkingReservation)
            {
                checkingReservation = true;
                // After initialization, check reservation for configured callsign
                try
                {
                    //only check reservation, if the planes and missions data are loaded
                    if (data.avions == null || data.avions.Count == 0 ||
                        data.missions == null || data.missions.Count == 0)
                    {
                        Logger.WriteLine("CheckReservation: planes or missions data not yet loaded");
                        checkingReservation = false;
                        return;
                    }

                    // call and wait so popup appears during startup
                    if (reservationStatus == ReservationMgr.ReservationStatus.Unknown)
                    {
                        reservation = data.CheckReservation(Settings.Default.callsign);
                        if (reservation.Reserved)
                        {
                            //there is a reservation for this callsign at this airport
                            if ((localAirport != null) && (localAirport.ident == reservation.DepartureIcao))
                            {
                                Logger.WriteLine("CheckReservation: local airport matches reservation departure");
                                //plane is reserved, ask if user wants to apply reservation data
                                Logger.WriteLine("CheckReservation: reservation found for callsign " + Settings.Default.callsign);
                                Avion avionReserve = await data.TrouverAvionOuRelireFlotte(reservation.Immat);
                                string message = "A reservation has been found for callsign " + Settings.Default.callsign + ":\n" +
                                    "Departure: " + reservation.DepartureIcao + "\n" +
                                    "Arrival: " + reservation.ArrivalIcao + "\n" +
                                    "Plane: " + reservation.Immat + "\n\n" +
                                    "Do you want to apply this reservation data to the flight ?";
                                DialogResult res = ShowMsgBox(message, "Reservation found", MessageBoxButtons.YesNo);
                                if (res == DialogResult.Yes)
                                {
                                    Logger.WriteLine("CheckReservation: user accepted to apply reservation data");

                                    // Set reservation status FIRST, before selecting mission
                                    // (so that cbMission_SelectedIndexChanged allows the selection)
                                    reservationStatus = ReservationMgr.ReservationStatus.Accepted;

                                    //apply reservation data
                                    tbEndICAO.Text = reservation.ArrivalIcao;
                                    tbEndICAO.Enabled = false;
                                    // une mission choisie avant a pu réduire la liste des avions sans l'avion
                                    // réservé : il ne pouvait pas être sélectionné (19/12/2026)
                                    if (avionReserve != null && !cbImmat.Items.Contains(avionReserve))
                                    {
                                        RemplirListeAvions();
                                    }
                                    cbImmat.SelectedItem = avionReserve;

                                    // Sélectionne la mission "Lignes Régulières" pour une réservation de ligne
                                    SelectMissionLignesRegulieres("CheckReservation");

                                    //apply the reservation in the sim data manager
                                    ApplyReservation(reservation.Immat, reservation.DepartureIcao, reservation.ArrivalIcao);

                                    // mission imposée par la réservation ; jamais de mission vide verrouillée,
                                    // le vol ne pourrait pas être envoyé (19/12/2026)
                                    cbMission.Enabled = (cbMission.SelectedItem == null);
                                }
                                else
                                {
                                    Logger.WriteLine("CheckReservation: user refused to apply reservation data");
                                    reservationStatus = ReservationMgr.ReservationStatus.Ignored;
                                }
                            }
                            else
                            {
                                Logger.WriteLine("CheckReservation: local airport does not match reservation departure");
                            }
                        }
                        else
                        {
                            //no reservation found
                            reservationStatus = ReservationMgr.ReservationStatus.Unknown;
                        }
                    }
                    else
                    {
                        //already checked just do nothing
                    }
                }
                catch (Exception ex)
                {
                    Logger.WriteLine("CheckReservationAsync scheduling failed: " + ex.Message);
                }
                checkingReservation = false;
            }
            else
            {
                Logger.WriteLine("CheckReservation: already checking");
            }
        }

        public void updateSituation(situation currentFlightStatus)
        {

            try
            {
                if (isRecording)
                {
                    //check if the sim is paused
                    if (data.IsPaused() && !isPaused)
                    {
                        isPaused = true;
                        pauseStartTime = DateTime.Now;
                        Logger.WriteLine("Pause detected. Pause started at " + pauseStartTime.ToString("HH:mm:ss"));
                        UpdateStatus("Sim is paused. Pause started at " + pauseStartTime.ToString("HH:mm:ss"));
                    }
                    if (!data.IsPaused() && isPaused)
                    {
                        isPaused = false;
                        pauseEndTime = DateTime.Now;
                        pauseTime += (pauseEndTime - pauseStartTime);
                        Logger.WriteLine("Pause detected. Pause time is now " + Math.Round(pauseTime.TotalSeconds) + " seconds");
                        UpdateStatus("Sim is resumed. Pause time is now " + Math.Round(pauseTime.TotalSeconds) + " seconds");
                    }
                }

                if (currentFlightStatus.readyToFly)
                {
                    //one shot flag to avoid to take bad data until the pilot is in the plane.
                    simReady = true;
                }

                if (dbg != null && dbg.Visible)
                {
                    dbg.updateInfos(currentFlightStatus);
                }

                if (startDisabled > 0)
                {
                    startDisabled -= 1;

                    if (startDisabled <= 0)
                    {
                        //the start detection disable timer expired, restore the start textboxes.
                        gbStartInfos.Enabled = true;
                        Cursor = Cursors.Default;
                    }
                }

                if (endDisabled > 0)
                {
                    endDisabled -= 1;

                    if (endDisabled <= 0)
                    {
                        //the start detection disable timer expired, restore the start textboxes.
                        gbEndInfos.Enabled = true;
                    }
                }

                if (simReady)
                {
                    _currentPosition = currentFlightStatus.position;

                    // Airspeed
                    double airspeedKnots = currentFlightStatus.airSpeed;
                    double currentFuel = currentFlightStatus.currentFuel;

                    EVENT eventDetected = EVENT.NONE;
                    if (detectEngineStart(currentFlightStatus))
                    {
                        eventDetected = EVENT.ENGINESTART;
                    }
                    if (detectEngineStop(currentFlightStatus))
                    {
                        eventDetected = EVENT.ENGINESTOP;
                    }

                    if (detectTakeoff(currentFlightStatus))
                    {
                        eventDetected = EVENT.TAKEOFF;
                    }

                    if (detectLanding(currentFlightStatus))
                    {
                        eventDetected = EVENT.LANDING;
                    }

                    if (detectCrash(currentFlightStatus))
                    {
                        eventDetected = EVENT.CRASHING;
                    }

                    if (eventDetected != EVENT.NONE)
                    {
                        Logger.WriteLine(getName() + " : Event detected : " + eventDetected.ToString());
                    }

                    //manage the state machine
                    switch (currentState)
                    {
                        case STATE.WAITING:
                            {

                                if (localAirport != null)
                                {
                                    //only check reservation every 50 updates
                                    if (currentFlightStatus.counter % 50 == 0)
                                    {
                                        checkReservation();
                                    }
                                }

                                switch (eventDetected)
                                {
                                    case EVENT.ENGINESTART:
                                        {
                                            //we just started the engine, so we are taxiing
                                            Logger.WriteLine("State change WAITING -> TAXIING");
                                            getStartOfFlightData();

                                            //disable the immat selection if one is selected
                                            if (cbImmat.SelectedIndex >= 0)
                                            {
                                                cbImmat.Enabled = false;
                                            }
                                            else
                                            {
                                                Logger.WriteLine("No plane selected when engine started !");
                                                //try to guess the plane based on the current plane in the sim
                                                if (guessPlaneFromSim())
                                                {
                                                    cbImmat.Enabled = false;
                                                }
                                                else
                                                {
                                                    Logger.WriteLine("No plane could be guessed from sim !");
                                                    ShowMsgBox("No plane selected for this flight !\nPlease select a plane before starting the engines.", "No plane selected", MessageBoxButtons.OK);
                                                }
                                            }
                                            currentState = STATE.TAXIING;
                                            SimEvent(SimEventArg.EventType.ENGINESTART);

                                        }
                                        ; break;
                                    case EVENT.TAKEOFF:
                                        {
                                            //we just took off, so we are inflight
                                            getStartOfFlightData();

                                            //takeoff detected while waiting for engine start. Consider a no-engine flight.
                                            _noEngineFlight = true;

                                            //we just took off, so we are inflight
                                            measureTakeoffPerfs(currentFlightStatus);
                                            Logger.WriteLine("State change WAITING -> INFLIGHT");
                                            currentState = STATE.INFLIGHT;
                                            SimEvent(SimEventArg.EventType.TAKEOFF);
                                        }
                                        ; break;
                                    case EVENT.LANDING:
                                        {
                                            //we just landed, so we are taxiing
                                            measureLandingPerfs(currentFlightStatus);
                                            Logger.WriteLine("State change WAITING -> TAXIING");
                                            currentState = STATE.TAXIING;
                                            SimEvent(SimEventArg.EventType.LANDING);
                                        }
                                        ; break;
                                    case EVENT.ENGINESTOP:
                                        {
                                            //we just stopped the engine, so the flight is ended.
                                            Logger.WriteLine("State change WAITING -> ENDED (ENGINE STOP)");
                                            getEndOfFlightData();
                                            currentState = STATE.ENDED;
                                            SimEvent(SimEventArg.EventType.ENGINESTOP);
                                        }
                                        ; break;
                                    case EVENT.CRASHING:
                                        {
                                            //we just crashed, so the flight is ended.
                                            Logger.WriteLine("State change WAITING -> ENDED (CRASH)");
                                            getEndOfFlightData();
                                            currentState = STATE.ENDED;
                                            SimEvent(SimEventArg.EventType.CRASHING);
                                        }
                                        ; break;
                                }
                            }
                            ; break;
                        case STATE.INFLIGHT:
                            {
                                switch (eventDetected)
                                {
                                    case EVENT.LANDING:
                                        {
                                            measureLandingPerfs(currentFlightStatus);
                                            //we just landed, so we are taxiing
                                            Logger.WriteLine("State change INFLIGHT -> TAXIING");
                                            if (_noEngineFlight)
                                            {
                                                getEndOfFlightData();
                                                currentState = STATE.ENDED;
                                            }
                                            else
                                            {
                                                currentState = STATE.TAXIING;
                                                SimEvent(SimEventArg.EventType.LANDING);
                                            }
                                        }
                                        ; break;
                                    case EVENT.CRASHING:
                                        {
                                            //we crashed, so the flight is ended.
                                            Logger.WriteLine("State change INFLIGHT -> ENDED (CRASH)");
                                            getEndOfFlightData();
                                            currentState = STATE.ENDED;
                                            SimEvent(SimEventArg.EventType.CRASHING);
                                        }
                                        ; break;
                                    case EVENT.ENGINESTOP:
                                        {
                                            Logger.WriteLine("State change INFLIGHT -> GLIDING");
                                            //we need to wait for the validation timer to end before really stopping the flight.
                                            currentState = STATE.GLIDING;
                                            SimEvent(SimEventArg.EventType.ENGINESTOP);
                                        }
                                        ; break;
                                }
                            }
                            ; break;
                        case STATE.ENDED:
                            {
                                //we are ended, so we need to wait for a reset (engine start)
                                if (updatePlaneStatusTimer.Enabled)
                                {
                                    updatePlaneStatusTimer.Stop();
                                }

                                //the flight is ended, if there's an engine start, begin a new flight
                                switch (eventDetected)
                                {
                                    case EVENT.ENGINESTART:
                                        {
                                            //new flight started
                                            clearStartOfFLightData();
                                            clearEndOfFlightData();
                                            effacerVolPrecedent();

                                            checkReservation();

                                            //il ne faut pas faire de reset flight ici, car sinon, on va re-détecter le demarrage moteur.
                                            //resetFlight(true);
                                            Logger.WriteLine("State change ENDED -> TAXIING");
                                            getStartOfFlightData();

                                            currentState = STATE.TAXIING;
                                            cbImmat.Enabled = false;
                                            SimEvent(SimEventArg.EventType.ENGINESTART);
                                        }
                                        ; break;
                                    case EVENT.TAKEOFF:
                                        {
                                            //new flight started without engine
                                            effacerVolPrecedent();

                                            //we just took off, so we are inflight
                                            getStartOfFlightData();

                                            //takeoff detected while waiting for engine start. Consider a no-engine flight.
                                            _noEngineFlight = true;

                                            //we just took off, so we are inflight
                                            measureTakeoffPerfs(currentFlightStatus);
                                            Logger.WriteLine("State change WAITING -> INFLIGHT");
                                            currentState = STATE.INFLIGHT;
                                            SimEvent(SimEventArg.EventType.TAKEOFF);
                                        }
                                            ; break;
                                }
                                //wait for manual flight reset
                            }
                            ; break;
                        case STATE.TAXIING:

                            if ((localAirport) != null && ((reservation == null) || (!reservation.checkedOnce)))
                            {
                                checkReservation();
                            }

                            if (eventDetected == EVENT.TAKEOFF)
                            {
                                measureTakeoffPerfs(currentFlightStatus);
                                currentState = STATE.INFLIGHT;
                                SimEvent(SimEventArg.EventType.TAKEOFF);
                            }
                            else if (eventDetected == EVENT.CRASHING)
                            {
                                getEndOfFlightData();
                                currentState = STATE.ENDED;
                                SimEvent(SimEventArg.EventType.CRASHING);
                            }
                            else if (eventDetected == EVENT.ENGINESTOP)
                            {
                                //if this happen, then the engine are definitively stopped.
                                getEndOfFlightData();
                                currentState = STATE.ENDED;
                                SimEvent(SimEventArg.EventType.ENGINESTOP);
                            }
                            else if (eventDetected == EVENT.ENGINESTART)
                            {
                                //we just started the engine, while taxiing (should not happen, but who knows)
                                Logger.WriteLine("State change TAXIING -> TAXIING");
                                getStartOfFlightData();
                            }
                            break;
                        case STATE.GLIDING:
                            if (eventDetected == EVENT.LANDING)
                            {
                                measureLandingPerfs(currentFlightStatus);
                                currentState = STATE.TAXIING;
                                SimEvent(SimEventArg.EventType.LANDING);
                            }
                            else if (eventDetected == EVENT.CRASHING)
                            {
                                getEndOfFlightData();
                                currentState = STATE.ENDED;
                                SimEvent(SimEventArg.EventType.CRASHING);
                            }
                            else if (eventDetected == EVENT.ENGINESTART)
                            {
                                //the pilot restarted the engine during the gliding phase.
                                currentState = STATE.INFLIGHT;
                                SimEvent(SimEventArg.EventType.ENGINESTART);
                            }
                            break;
                    }

                    //keep new value of current fuel quantity
                    _currentFuel = currentFuel;

                    //update the flight performances data
                    //check gear and flaps deployment speeds
                    if (currentFlightStatus.gearRetractableFlag == 1)
                    {
                        //check gear position, if gear just deployed, get the airspeed
                        bool currentGearIsUp = gearIsUp;
                        gearIsUp = currentFlightStatus.gearIsUp;
                        if (!gearIsUp && currentGearIsUp)
                        {
                            Logger.WriteLine("Gear down detected. Measure speed");
                            //get the max air speed while deploying the gears
                            if (airspeedKnots > flightPerfs.gearDownSpeed)
                            {
                                //gear just went to be deployed ! check the current speed !!!
                                flightPerfs.gearDownSpeed = airspeedKnots;
                            }
                        }
                    }

                    if (currentFlightStatus.flapsAvailableFlag == 1)
                    {
                        //check the flaps deployment speed
                        uint currentFlapsPosition = flapsPosition;
                        flapsPosition = currentFlightStatus.flapsPosition;
                        //if flaps just went deployed, get the air speed.
                        if ((currentFlapsPosition == 0) && (flapsPosition > 0))
                        {
                            Logger.WriteLine("Flaps down detected. Measure speed");
                            //only keep the max flaps deployment air speed for this flight
                            if (airspeedKnots > flightPerfs.flapsDownSpeed)
                            {
                                flightPerfs.flapsDownSpeed = airspeedKnots;
                            }
                        }
                    }

                    if (currentFlightStatus.overSpeedWarning != 0)
                    {
                        Logger.WriteLine("overspeed warning detected");
                        flightPerfs.overspeed = true;
                    }

                    if (currentFlightStatus.stallWarning != 0)
                    {
                        Logger.WriteLine("stall warning detected");
                        flightPerfs.stallWarning = true;
                    }

                    // détection d'un arrêt moteur en vol (utile pour le vol de contrôle post-maintenance)
                    if (currentFlightStatus.isAnyEngineCut && !onGround && flightPerfs.takeOffTime != default(DateTime))
                    {
                        Logger.WriteLine("engine cut detected in flight");
                        flightPerfs.engineCut = true;
                    }

                    // historique des événements du vol (page web) : transitions moteurs / stall / overspeed
                    EventsLog.Update(currentFlightStatus, data.GetEnginesRunning());

                    //enregistre la position GPS si un moteur tourne, ou si on est pas au sol.
                    if (atLeastOneEngineFiring || !onGround)
                    {
                        if (currentFlightStatus.counter % Properties.Settings.Default.GPSRecordingInterval == 0)
                        {
                            DateTime timestamp = DateTime.Now; //data.GetSimDateTimeUTC();
                            GPSRecorder.AddPoint(
                            _currentPosition.Location.Latitude,
                            _currentPosition.Location.Longitude,
                            _currentPosition.Altitude,
                            timestamp);
                        }
                    }

                    if (currentFlightStatus.counter % 100 == 0)
                    {
                        flightParamsRecorder.RecordFlightParams(currentFlightStatus);
                    }
                }
                else
                {
                    //sim not yet loaded 
                }
            }
            catch (Exception ex)
            {
                Logger.WriteLine(ex.Message);
            }

        }

        private bool guessPlaneFromSim()
        {
            bool found = false;
            //try to guess the plane based on the current plane in the sim
            string currentSimPlane = data.GetAircraftType();
            Avion guessedPlane = data.avions.Where(a => a.Designation == currentSimPlane).FirstOrDefault();
            if (guessedPlane != null)
            {
                // Vérifier si l'avion est sélectionnable (pas en maintenance, pas réservé par quelqu'un d'autre)
                if (guessedPlane.IsSelectable(Settings.Default.callsign, reservationStatus))
                {
                    cbImmat.SelectedItem = guessedPlane;
                    Logger.WriteLine("Guessed plane from sim: " + guessedPlane.Immat);
                    found = true;
                }
                else
                {
                    Logger.WriteLine("Guessed plane from sim (" + guessedPlane.Immat + ") is not selectable (status: " + guessedPlane.Status + ")");
                }
            }
            else
            {
                Logger.WriteLine("Could not guess plane from sim: " + currentSimPlane);
            }
            return found;
        }

        private void clearEndOfFlightData()
        {
            tbCommentaires.Text = string.Empty;
            cbMission.Text = string.Empty;
            tbEndICAO.Text = string.Empty;

            lbEndFuel.Text = "Waiting end ...";
            lbEndIata.Text = "Waiting end ...";
            lbEndPosition.Text = "Waiting end ...";
            lbEndTime.Text = "--:--";

            _startTime = DateTime.UnixEpoch;
            _simStartTime = DateTime.UnixEpoch;

            _airborn = DateTime.UnixEpoch;
            _notAirborn = DateTime.UnixEpoch;

            _endTime = DateTime.UnixEpoch;
            _simEndTime = DateTime.UnixEpoch;

            lbTimeAirborn.Text = "--:--";
            lbTimeOnGround.Text = "--:--";
            cbNote.SelectedItem = 8;
        }

        /// <summary>Combo des avions : toute la flotte (sans toucher à la sélection enregistrée).</summary>
        private void RemplirListeAvions()
        {
            // Effacez les éléments existants dans la combobox
            cbImmat.Items.Clear();
            if ((data.avions != null) && (data.avions.Count > 0))
            {
                data.avions.Sort();
                // Parcourez la liste des avions
                foreach (Avion avion in data.avions)
                {
                    if (null != avion.Immat)
                    {
                        //immatriculations.Add(avion.Immat);
                        cbImmat.Items.Add(avion);
                    }
                }
                cbImmat.DisplayMember = "visibleName";
            }
        }

        /// <summary>Combo des missions : toutes les missions du site, sans filtre par type d'avion.</summary>
        private void RemplirListeMissions()
        {
            cbMission.Items.Clear();
            cbMission.Items.AddRange(data.missions.Where(m => !string.IsNullOrEmpty(m.Libelle)).ToArray());
            cbMission.DisplayMember = "Libelle";
        }

        private void RemplirComboImmat()
        {
            RemplirListeAvions();
            if ((data.avions != null) && (data.avions.Count > 0))
            {
                //pre-select the last used immat (stored as setting)
                string lastImmat = Settings.Default.lastImmat;
                if (lastImmat != string.Empty)
                {
                    try
                    {
                        Avion selected = data.avions.Where(a => a.Immat == lastImmat).First();
                        // Vérifier si l'avion est sélectionnable (pas en maintenance, pas réservé par quelqu'un d'autre)
                        if (selected != null && selected.IsSelectable(Settings.Default.callsign, reservationStatus))
                        {
                            cbImmat.SelectedItem = selected;
                            //send the SETAIRCRAFT event
                            SimEventArg eventArg = new SimEventArg();
                            eventArg.reason = SimEventArg.EventType.SETAIRCRAFT;
                            eventArg.value = selected.Designation;
                            SimEvent(eventArg);
                        }
                        else if (selected != null)
                        {
                            Logger.WriteLine("Last used immat (" + lastImmat + ") is not selectable (status: " + selected.Status + ")");
                        }
                    }
                    catch (Exception ex)
                    {
                        Logger.WriteLine("Error selecting last used immat: " + ex.Message);
                        //if the last immat is not found, just select the first one
                        if (cbImmat.Items.Count > 0)
                        {
                            cbImmat.SelectedIndex = 0;
                        }

                    }
                }
            }

            this.Cursor = Cursors.Default;
        }

        private void RemplirComboMissions()
        {
            if ((data.missions != null) && (data.missions.Count > 0))
            {
                //cbMission.Items.AddRange(data.missions.Select(mission => mission.Libelle).Where(mission => !string.IsNullOrEmpty(mission)).ToArray());
                // La mission de contrôle (EstControle=1) reste dans la liste (sinon .Text ne
                // s'affiche pas en DropDownList) mais la sélection manuelle est bloquée dans
                // cbMission_SelectedIndexChanged tant que l'avion choisi n'a pas ControleAFaire=1.
                cbMission.Items.AddRange(data.missions.ToArray());
            }
            //await dataReader.FillComboBoxMissionsAsync(cbMission);
            cbMission.DisplayMember = "Libelle";
            this.Cursor = Cursors.Default;
        }

        /// <summary>
        /// Sélectionne la mission "Lignes régulières" dans la combo mission (réservation de ligne
        /// acceptée). Recherche d'abord Active == 2, puis par libellé, dans les missions du site et
        /// non dans la liste affichée : celle-ci a pu être réduite aux missions de l'avion choisi avant
        /// la réservation, sans les lignes régulières. La mission restait alors vide et verrouillée
        /// jusqu'à l'envoi du vol (JF, F-HYBN LFPO-EDDB, 19/12/2026).
        /// Mission absente du site : rien n'est sélectionné, le pilote choisit.
        /// </summary>
        private void SelectMissionLignesRegulieres(string caller)
        {
            // avion en attente de contrôle : le site n'accepte que la mission de contrôle, déjà posée
            if (cbImmat.SelectedItem is Avion avion && avion.ControleAFaire == 1)
            {
                Logger.WriteLine(caller + ": avion " + avion.Immat + " en attente de contrôle, mission de contrôle gardée");
                return;
            }
            Mission m = data.missions.FirstOrDefault(x => x.Active == 2);
            if (m == null)
            {
                m = data.missions.FirstOrDefault(x =>
                    x.Libelle != null &&
                    x.Libelle.Trim().ToLowerInvariant().Replace("é", "e").Replace("è", "e").Replace(" ", "")
                        .Contains("lignesregulieres"));
            }
            if (m != null)
            {
                if (!cbMission.Items.Contains(m))
                {
                    RemplirListeMissions();
                }
                cbMission.SelectedItem = m;
                // état réel de la combo : avant le 19/12/2026, « selected » était écrit même sans sélection
                Logger.WriteLine(caller + ": " + (m.Equals(cbMission.SelectedItem) ? "selected mission '" : "FAILED to select mission '") + m.Libelle + "' for regular line reservation");
            }
            else
            {
                Logger.WriteLine(caller + ": mission 'Lignes régulières' absente de la liste serveur, mission à choisir par le pilote");
            }
        }

        /// <summary>
        /// Mission initiale au démarrage (dernière immat restaurée) : la mission de contrôle si
        /// l'avion doit la faire (ControleAFaire=1), sinon aucune (Mission.Initiale).
        /// </summary>
        private void ApplyMissionInitiale()
        {
            Avion selected = cbImmat.SelectedItem as Avion;
            Mission missionControle = Mission.Initiale(selected, data.missions);
            if (missionControle != null)
            {
                cbMission.SelectedItem = missionControle;
                Logger.WriteLine("Avion " + selected.Immat + " en vol de contrôle : mission forcée à '" + missionControle.Libelle + "'");
            }
            // sinon aucune mission : la combo affiche « Choisir votre mission » (cbMission_DrawItem)
        }


        private short AnalyseFlight()
        {

            string comment = flightPerfs.getFlightComment();

            tbCommentaires.Text = comment;

            tbCommentaires.Text += " (F.R. V" + version.ToString(3) + ")";

            short note = flightPerfs.getFlightNote(MissionCouranteEstControle);
            cbNote.Text = note.ToString();
            return note;
        }

        private void getStartOfFlightData()
        {
            Logger.WriteLine("Getting start of flight data");
            endDisabled = 1;
            gbEndInfos.Enabled = false;

            _startPosition = data.GetPosition();

            double lat = _startPosition.Location.Latitude;
            double lon = _startPosition.Location.Longitude;

            localAirport = Aeroport.FindClosestAirport(data.aeroports, lat, lon);
            if (localAirport != null)
            {
                string startAirportname = localAirport.name;
                lbStartPosition.Text = startAirportname;
                lbStartIata.Text = localAirport.ident;

                //send the SETDEPARTURE event so that METAR can load local weather
                SimEventArg startEvent = new SimEventArg();
                startEvent.reason = SimEventArg.EventType.SETDEPARTURE;
                startEvent.value = localAirport.ident;
                SimEvent(startEvent);
            }

            _startFuel = data.GetFuelWeight();
            _startTime = DateTime.Now; //data.GetSimDateTimeUTC();
            _simStartTime = data.GetSimDateTimeUTC();

            this.lbStartTime.Text = _startTime.ToShortTimeString();
            //0.00 => only keep 2 decimals for the fuel

            //Update the google sheet database indicating that this plane is being used
            UpdatePlaneStatus(1);
            //start the timer which will update the plane status
            updatePlaneStatusTimer.Start();

            this.lbStartFuel.Text = _startFuel.ToString("0.00");
            isRecording = true;
        }

        private void getEndOfFlightData()
        {
            // disable start detection for 300 x 100 ms =30s  disable the start text boxes.
            startDisabled = 100;
            gbStartInfos.Enabled = false;

            //change the mouse cursor to wait
            Cursor = Cursors.WaitCursor;


            Logger.WriteLine("Getting end of flight data");


            //on recupere les etats de fin de vol : heure, carbu, position.
            _endPosition = _currentPosition; // data.GetPosition();
            double lat = _endPosition.Location.Latitude;
            double lon = _endPosition.Location.Longitude;

            localAirport = Aeroport.FindClosestAirport(data.aeroports, lat, lon);
            if (localAirport != null)
            {
                string endAirportname = localAirport.name;
                lbEndPosition.Text = endAirportname;
                lbEndIata.Text = localAirport.ident;

                //send the SETDEPARTURE event so that METAR can load local weather
                SimEventArg startEvent = new SimEventArg();
                startEvent.reason = SimEventArg.EventType.SETDESTINATION;
                startEvent.value = localAirport.ident;
                SimEvent(startEvent);
            }

            //store the end of flight fuel value
            _endFuel = _currentFuel;
            _endTime = DateTime.Now;
            _simEndTime = data.GetSimDateTimeUTC();

            this.lbEndTime.Text = _endTime.ToShortTimeString();
            //0.00 => only keep 2 decimals for the fuel
            this.lbEndFuel.Text = _endFuel.ToString("0.00");
            _endPayload = data.GetPayload();
            //compute the note of the flight
            _note = AnalyseFlight();
            // pause encore en cours au moment de la fin du vol : on la compte jusqu'à maintenant
            pauseTime = FlightTimeCalc.TotalPause(pauseTime, isPaused, pauseStartTime, _endTime);
            isPaused = false;
            isRecording = false;

            updatePlaneStatusTimer.Stop();
            //Update the google sheet database indicating that this plane is no more used
            UpdatePlaneStatus(0);

            //save optimized GPS trace
            GPSRecorder.OptimizeTraceRamerDouglasPeucker(0.0001);

            List<GPSPoint> gpsTrace = GPSRecorder.GPSPoints;
            string localFlightBookFile = Properties.Settings.Default.LocalFlightbookFile;
            List<FLightParamsSample> flightData = new List<FLightParamsSample>(flightParamsRecorder.GetRecordedFlightParams());

            if (localFlightBookFile == string.Empty)
            {
                localFlightBookFile = "local_flightbook.json";
            }
            //save the flight to the local flightbook
            localFlightBook.loadFromJson(localFlightBookFile);

            Flight newFlight = new Flight
            {
                immatriculation = ((Avion)cbImmat.SelectedItem).Immat,
                departureICAO = lbStartIata.Text,
                departureAirportName = lbStartPosition.Text,
                departureFuel = _startFuel,
                departureTime = _startTime,
                simDepartureTime = _simStartTime,
                simArrivalTime = _simEndTime,
                arrivalICAO = lbEndIata.Text,
                arrivalAirportName = lbEndPosition.Text,
                arrivalFuel = _endFuel,
                arrivalTime = _endTime,
                noteDuVol = _note,
                mission = cbMission.Text,
                commentaire = BuildCommentWithEvents(),
                payload = _endPayload,
                GPSData = gpsTrace,
                FlightParamsData = flightData,
                SimPlane = lbLibelleAvion.Text,
                pauseSeconds = pauseTime.TotalSeconds
            };

            localFlightBook.AddFlight(newFlight);
            localFlightBook.saveToJson(localFlightBookFile);
            string flightParamsFilename = Properties.Settings.Default.FlightParamsRecord;
            flightParamsFilename+="_"+lbStartIata.Text+"-"+lbEndIata.Text+"_"+_startTime.ToString("yyyyMMdd_HHmmss");

            Logger.WriteLine("End of flight data updated");
        }

        // Construit le commentaire du vol : commentaire saisi + événements capturés pendant le vol
        private string BuildCommentWithEvents()
        {
            string comment = tbCommentaires.Text;
            string events = EventsLog.ToCommentBlock();
            if (!string.IsNullOrWhiteSpace(events))
            {
                if (!string.IsNullOrWhiteSpace(comment))
                    comment += Environment.NewLine;
                comment += events.TrimEnd();
            }
            return comment;
        }

        private bool CheckBeforeSave()
        {
            if (tbCallsign.Text == string.Empty)
            {
                throw new Exception("Please indicate callsign and click 'Apply'.");
            }

            // Define the regular expression pattern
            //string pattern = @"^SKY\d{4}$";
            //the pattern must be 3 letters followed by 4 digits
            string pattern = @"^[A-Z]{3}\d{4}$";

            // Create a Regex object with the pattern
            Regex regex = new Regex(pattern);
            // Check if the input string matches the pattern
            if (!regex.IsMatch(tbCallsign.Text))
            {
                throw new Exception("The string starts with 3 letters followed by 4 numbers.");
            }

            if (reservationStatus == ReservationMgr.ReservationStatus.Accepted)
            {
                //there is a reservation for this callsign at this airport
                if ((localAirport != null) && (localAirport.ident != reservation.ArrivalIcao))
                {
                    cbMission.Enabled = true;
                    //unselect the mission if the arrival airport does not match the reservation
                    cbMission.SelectedItem = null;

                    // Warn the user that they are not at the expected destination, but allow them to submit anyway
                    string currentAirport = localAirport.ident;
                    string expectedAirport = reservation.ArrivalIcao;
                    string message = $"Attention : vous n'êtes pas à l'aéroport de destination prévu par votre ligne régulière.\n\n" +
                        $"Position actuelle : {currentAirport}\n" +
                        $"Destination prévue : {expectedAirport}\n\n" +
                        $"En cas de déroutement, crash ou autre situation imprévue, vous pouvez quand même soumettre votre vol.\n\n" +
                        $"Voulez-vous continuer et soumettre ce vol ?";

                    DialogResult result = ShowMsgBox(message, "Destination non atteinte", MessageBoxButtons.YesNo);
                    if (result != DialogResult.Yes)
                    {
                        Logger.WriteLine("User canceled flight submission due to destination mismatch");
                        throw new Exception("Soumission annulée par l'utilisateur.");
                    }

                    Logger.WriteLine($"User confirmed flight submission despite destination mismatch (expected: {expectedAirport}, actual: {currentAirport})");
                }
            }

            return true;
        }

        private async Task<bool> saveFlight()
        {
            bool saveOK = false;
            this.Cursor = Cursors.WaitCursor;
            try
            {
                //if end of flight is not detected, get the data
                if (atLeastOneEngineFiring)
                {
                    Logger.WriteLine("Forcing end of flight detection before save");
                    getEndOfFlightData();
                }

                //cet appel declenche une exception si une condition de save n'est pas remplie.
                CheckBeforeSave();

                string fullComment = BuildCommentWithEvents();
                //crée un dictionnaire des valeurs à envoyer
                SaveFlightDialog saveFlightDialog = new SaveFlightDialog(this, data);
                saveFlightDialog.IsReservationLocked = (reservationStatus == ReservationMgr.ReservationStatus.Accepted);

                saveFlightDialog.Callsign = tbCallsign.Text;
                saveFlightDialog.Immat = cbImmat.SelectedItem is Avion selectedAvion ? selectedAvion.Immat : string.Empty;
                saveFlightDialog.Comment = fullComment;
                saveFlightDialog.Cargo = _endPayload;
                saveFlightDialog.DepartureICAO = lbStartIata.Text;
                saveFlightDialog.DepartureTime = _startTime;
                saveFlightDialog.DepartureFuel = _startFuel;
                saveFlightDialog.ArrivalICAO = lbEndIata.Text;
                saveFlightDialog.ArrivalTime = _endTime;
                saveFlightDialog.ArrivalFuel = _endFuel;
                saveFlightDialog.Note = _note;
                saveFlightDialog.Mission = cbMission.Text;
                saveFlightDialog.StallOk = flightPerfs.stallWarning;
                saveFlightDialog.EngineCutOk = flightPerfs.engineCut;
                saveFlightDialog.GPSTrace = GPSRecorder.GetTraceJSON();
                saveFlightDialog.SimPlane = lbLibelleAvion.Text;
                saveFlightDialog.PauseDuration = pauseTime;

                bool isTopMost = false;
                Form parentForm = (Form)this.TopLevelControl;
                //en cas de "always on top"
                if (parentForm.TopMost)
                {
                    //temporairement desactive la always on top
                    isTopMost = true;
                    parentForm.TopMost = false;
                }

                // Positionner le dialogue au-dessus du contrôle appelant
                saveFlightDialog.StartPosition = FormStartPosition.Manual;
                
                // Calculer la position centrée par rapport au parent
                Point parentLocation = parentForm.PointToScreen(Point.Empty);
                int x = parentLocation.X + (parentForm.Width - saveFlightDialog.Width) / 2;
                int y = parentLocation.Y + (parentForm.Height - saveFlightDialog.Height) / 2;
                
                // S'assurer que le dialogue reste dans l'écran
                Rectangle screenBounds = Screen.FromControl(parentForm).WorkingArea;
                x = Math.Max(screenBounds.Left, Math.Min(x, screenBounds.Right - saveFlightDialog.Width));
                y = Math.Max(screenBounds.Top, Math.Min(y, screenBounds.Bottom - saveFlightDialog.Height));
                
                saveFlightDialog.Location = new Point(x, y);

                if (saveFlightDialog.ShowDialog() == DialogResult.OK)
                {
                    // On grise le bouton save flight pour éviter les doubles envois
                    submitFlightToolStripMenuItem.Enabled = false;

                    string returnMessage = saveFlightDialog.returnMessage;
                    //store last plane used
                    string SimPlane = lbLibelleAvion.Text;
                    LocalPlanesDB.SetPlane(SimPlane, saveFlightDialog.Immat);

                    Properties.Settings.Default.lastSimPlane = SimPlane;
                    // #34 sauvegarder la derniere immat utilisée
                    Settings.Default.lastImmat = saveFlightDialog.Immat;
                    Settings.Default.Save();

                    //send the ENDOFFLIGHT event
                    SimEventArg endEvent = new SimEventArg();
                    endEvent.reason = SimEventArg.EventType.ENDOFFLIGHT;
                    endEvent.value = lbEndIata.Text;
                    SimEvent(endEvent);

                    //si tout va bien...
                    ShowMsgBox("Flight saved. " + returnMessage, "Flight Recorder", MessageBoxButtons.OK);

                    //cleanup after save
                    if (reservationStatus == ReservationMgr.ReservationStatus.Accepted)
                    {
                        Logger.WriteLine("Saving reservation as completed");
                        //mark the reservation as completed
                        data.CompleteReservation(Settings.Default.callsign, reservation);
                        reservation.Reserved = false;
                        //reset the reservation status to unknown for the next flight
                        reservationStatus = ReservationMgr.ReservationStatus.Unknown;
                        cbImmat.Invalidate(); // l'avion libéré ne doit plus être dessiné en gris

                        //clear the mission selection
                        cbMission.SelectedItem = null;
                        //re-enable the missions
                        cbMission.Enabled = true;
                        cbMission.Refresh();

                    }

                    // vol de contrôle accepté : l'avion n'a plus de contrôle à faire
                    ApresVolAccepte(saveFlightDialog.Immat, saveFlightDialog.Mission);

                    //reset le vol sans demande de confirmation
                    resetFlight(true);
                    currentState = STATE.WAITING;
                    UpdateStatus("Waiting for engine start");

                    saveOK = true;
                }
                else
                {
                    //save canceled
                    saveOK = false;
                }

                if (isTopMost)
                {
                    //reactive le always on top
                    parentForm.TopMost = true;
                }

            }
            catch (Exception ex)
            {
                //in case if check error, or exception durung save, show a messagebox containing the error message
                ShowMsgBox(ex.Message, "Exception caught ", MessageBoxButtons.OK);
            }
            this.Cursor = Cursors.Default;
            return saveOK;

        }


        /// <summary>
        /// Combo mission selon le vol de contrôle de l'avion choisi : un avion "contrôle à faire"
        /// ne peut prendre que la mission de contrôle (combo bloquée dessus) ; un avion normal
        /// retrouve la liste complète et perd la mission de contrôle (« Choisir votre mission »).
        /// Appelée au changement d'avion, après un vol de contrôle accepté et quand la relecture
        /// de la flotte change le flag de l'avion choisi (16/12/2026).
        /// </summary>
        private void AppliquerMissionControle(Avion selectedPlane)
        {
            if (selectedPlane == null) return;
            // Vol de contrôle post-maintenance : un avion "contrôle à faire" ne peut prendre
            // que la mission de contrôle -> on bloque la combo mission dessus
            if (selectedPlane.ControleAFaire == 1)
            {
                List<Mission> missionsControle = cbMission.Items.Cast<Mission>().Where(m => m.EstControle == 1).ToList();
                if (missionsControle.Count == 0)
                {
                    // liste filtrée sans la mission de contrôle : on la reprend de la liste complète
                    missionsControle = data.missions.Where(m => m.EstControle == 1).ToList();
                }
                if (missionsControle.Count > 0)
                {
                    if (missionsControle.Count < cbMission.Items.Count || !cbMission.Items.Contains(missionsControle[0]))
                    {
                        cbMission.Items.Clear();
                        cbMission.Items.AddRange(missionsControle.ToArray());
                        cbMission.DisplayMember = "Libelle";
                    }
                    cbMission.SelectedItem = missionsControle[0];
                }
                cbMission.Enabled = false;
            }
            else if (reservationStatus != ReservationMgr.ReservationStatus.Accepted)
            {
                // avion normal : la combo mission redevient modifiable (hors réservation)
                cbMission.Enabled = true;
                // Si la mission de contrôle était sélectionnée (posée automatiquement pour
                // l'ancien avion en attente de contrôle), la liste avait été réduite à cette
                // seule mission : on la restaure complète et la mission est vidée (« Choisir votre mission »).
                Mission courante = cbMission.SelectedItem as Mission;
                Mission nouvelle = Mission.ApresChangementAvion(courante, selectedPlane, data.missions);
                if (!Mission.Equals(nouvelle, courante))
                {
                    RemplirListeMissions();
                    cbMission.SelectedItem = nouvelle;
                    Logger.WriteLine("Avion " + selectedPlane.Immat + " sans vol de contrôle : mission remise à '" + (nouvelle != null ? nouvelle.Libelle : "") + "'");
                }
            }
        }

        /// <summary>
        /// Vol accepté par le site : s'il portait la mission de contrôle, l'avion est remis en
        /// service localement et la mission de contrôle est retirée pour le vol suivant.
        /// </summary>
        private void ApresVolAccepte(string immat, string mission)
        {
            Avion libere = Avion.ControleEffectue(data.avions, immat, mission, data.missions);
            if (libere == null) return;
            Logger.WriteLine("Vol de contrôle accepté : " + immat + " remis en service");
            if (cbImmat.SelectedItem is Avion choisi && choisi.Immat == immat)
            {
                AppliquerMissionControle(choisi);
            }
            cbImmat.Invalidate();
        }

        private void resetFlight(bool force) //force ==true => pas de demande de confirmation
        {
            Logger.WriteLine("Resetting flight");
            DialogResult res = DialogResult.Yes;
            if (!force)
            {
                res = ShowMsgBox("Confirm flight RESET ?", "Flight Recorder", MessageBoxButtons.YesNo);
            }

            if (res == DialogResult.Yes)
            {
                localAirport = null;

                clearStartOfFLightData();

                clearEndOfFlightData();

                lbFret.Visible = true;

                //reset flight infos, GPS, événements, paramètres enregistrés
                EffacerEnregistrementsDuVol(flightPerfs, GPSRecorder, EventsLog, flightParamsRecorder);

                atLeastOneEngineFiring = false;
                stopEngineConfirmed = false;

                //libère l'avion dans la base de données
                updatePlaneStatusTimer.Stop();
                Logger.WriteLine("Freeing the airplane on the database");
                UpdatePlaneStatus(0);

                //reenable start detection at next timer tick
                startDisabled = 1;
                endDisabled = 1;
                _refuelDetected = false;
                _endPayload = 0;

                //on peut préparer un nouveau vol
                tbEndICAO.Enabled = true;
                lbPayload.Enabled = true;

                //btnSubmit.Enabled = false;
                submitFlightToolStripMenuItem.Enabled = false;
                cbMission.Enabled = true;

                pauseTime = TimeSpan.Zero;
                isPaused = false;

                switch (reservationStatus)
                {
                    case ReservationMgr.ReservationStatus.Accepted:
                        Logger.WriteLine("ResetFlight: reservation was accepted");
                        //ask the user if he wants to cancel the reservation
                        DialogResult resCancel = ShowMsgBox("Do you want to CANCEL the reservation ?", "Flight Recorder", MessageBoxButtons.YesNo);
                        if (resCancel == DialogResult.Yes)
                        {
                            Logger.WriteLine("User chose to cancel the reservation");
                            //mark the reservation as completed
                            data.CompleteReservation(Settings.Default.callsign, reservation);

                            reservation.Reserved = false;
                            reservationStatus = ReservationMgr.ReservationStatus.Unknown;
                            //reactivate the mission selection 
                            cbMission.SelectedItem = null;
                            cbMission.Enabled = true;
                            cbMission.Refresh();
                            cbImmat.Enabled = true;
                            cbImmat.Refresh();
                        }
                        break;
                    case ReservationMgr.ReservationStatus.Ignored:
                        Logger.WriteLine("ResetFlight: reservation was ignored");
                        //reset the reservation status to unknown for the next flight
                        reservationStatus = ReservationMgr.ReservationStatus.Unknown;
                        cbImmat.Enabled = true;
                        break;
                    case ReservationMgr.ReservationStatus.Unknown:
                        Logger.WriteLine("ResetFlight: reservation status unknown");
                        cbImmat.Enabled = true;
                        break;
                }
                //reset the reservation checked flag
                if (reservation != null)
                {
                    reservation.checkedOnce = false;
                }

                // mission selon le vol de contrôle de l'avion choisi : cbMission.Text = "" ne vide pas
                // une DropDownList, la mission de contrôle restait après un vol de contrôle (16/12/2026)
                AppliquerMissionControle(cbImmat.SelectedItem as Avion);

                Logger.WriteLine("Flight reset");
            }
            else
            {
                Logger.WriteLine("Flight reset canceled");
            }
        }

        /// <summary>
        /// Efface ce qui a été enregistré pendant un vol : note, trace GPS, événements, paramètres.
        /// Public et statique pour être testé sans l'interface.
        /// </summary>
        public static void EffacerEnregistrementsDuVol(FlightPerfs perfs, GPSRecorder gps, FlightEventsLog evenements, FlightParamsRecorder parametres)
        {
            perfs.reset();
            gps.reset();
            evenements.Reset();
            parametres.ClearRecordedFlightParams();
        }

        /// <summary>
        /// S-05 : un nouveau vol commence alors que le précédent n'a pas été envoyé (état ENDED).
        /// Sans ça, note, décrochage, arrêt moteur, trace GPS, événements et pauses
        /// du vol précédent partaient avec le nouveau.
        /// </summary>
        private void effacerVolPrecedent()
        {
            Logger.WriteLine("New flight while previous one was not sent: clearing previous flight data");
            EffacerEnregistrementsDuVol(flightPerfs, GPSRecorder, EventsLog, flightParamsRecorder);
            pauseTime = TimeSpan.Zero;
            isPaused = false;
            _refuelDetected = false;
            _endPayload = 0;
        }

        private void clearStartOfFLightData()
        {
            lbStartFuel.Text = "Waiting start";
            lbStartIata.Text = "Waiting start";
            lbStartPosition.Text = "Waiting start";
            lbStartTime.Text = "--:--";
        }

        private void BlackBoxCtrl_Load(object sender, EventArgs e)
        {

        }

        private void TextBox1_TextChanged(object sender, EventArgs e)
        {
            //si l'utilisateur a modifié le texte du callsign, active le bouton pour le sauvrgarder
            btnSaveSettings.Enabled = true;
        }

        /// <summary>
        /// Indicatif saisi, nettoyé (espaces, majuscules) s'il a le format du site : 3 lettres
        /// puis 4 chiffres (ex. SKY0000) ; null sinon. Cas réel du 02/12/2026 : un indicatif mal formé
        /// (Y oublié) envoyé au site pendant 1 h 30, 194 refus « pilote inconnu ».
        /// </summary>
        public static string IndicatifNormalise(string saisie)
        {
            if (saisie == null) return null;
            string ind = saisie.Trim().ToUpperInvariant();
            return Regex.IsMatch(ind, "^[A-Z]{3}[0-9]{4}$", RegexOptions.CultureInvariant) ? ind : null;
        }

        /// <summary>Enregistre l'indicatif s'il est valide ; sinon prévient le pilote et n'enregistre rien.</summary>
        private bool SaveCallSign()
        {
            string ind = IndicatifNormalise(tbCallsign.Text);
            if (ind == null)
            {
                ledCheckCallsign.Color = Color.Red;
                ShowMsgBox("Invalid callsign \"" + tbCallsign.Text + "\".\nExpected: 3 letters followed by 4 digits (e.g. SKY0000).",
                    "Callsign", MessageBoxButtons.OK);
                return false;
            }
            tbCallsign.Text = ind;
            //recupere le texte dans le setting
            Settings.Default.callsign = tbCallsign.Text;
            //sauve le setting
            Settings.Default.Save();
            //desactive le bouton de sauvegarde.
            this.btnSaveSettings.Enabled = false;
            ledCheckCallsign.Color = Color.LightGreen;
            return true;
        }
        //sauvegarde du callsign comme setting de l'application
        private void BtnSaveSettings_Click(object sender, EventArgs e)
        {
            if (!SaveCallSign()) return;

            SimEventArg eventArg = new SimEventArg();
            eventArg.reason = SimEventArg.EventType.SETCALLSIGN;
            eventArg.value = tbCallsign.Text;
            SimEvent(eventArg);
        }

        private void BtnSubmit_Click(object sender, EventArgs e)
        {
            btnSubmit.Enabled = false;
            saveFlight();
            btnSubmit.Enabled = true;
        }

        private void CbNote_MouseHover(object sender, EventArgs e)
        {
            toolTip1.ToolTipTitle = "Flight details";
            string tipText = flightPerfs.getFlightNoteDetails();

            toolTip1.SetToolTip((Control)sender, tipText);

            toolTip1.Show(tipText, this, 5000);
        }

        private void tbEndICAO_MouseHover(object sender, EventArgs e)
        {
            toolTip1.ToolTipTitle = "destination airport";
            if (null != data)
            {
                Aeroport dest = data.aeroports.FirstOrDefault(a => a.ident == tbEndICAO.Text);
                if (null != dest)
                {
                    toolTip1.SetToolTip((Control)sender, dest.name);
                    toolTip1.Show(dest.name, this, 5000);
                }
            }
            else
            {
                toolTip1.SetToolTip((Control)sender, "Loading database...");
                toolTip1.Show("Loading database...", this, 5000);
            }

        }

        public async void UpdatePlaneStatus(int isFlying, string forceImmat = null)
        {
            try
            {
                //crée un dictionnaire des valeurs à envoyer
                Dictionary<string, string> values = new Dictionary<string, string>();


                //check that cbImmat is not null or empty. Only then we can send the update
                Avion plane = (Avion)cbImmat.SelectedItem;

                // Libération sans avion imposé : l'avion déclaré en vol, pas la sélection du moment
                bool liberationDeclaree = isFlying == 0 && forceImmat == null && _immatDeclareeEnVol != null;
                string immat = liberationDeclaree ? _immatDeclareeEnVol : forceImmat;

                if (immat != null)
                {
                    plane = data.avions.Where(a => a.Immat == immat).FirstOrDefault();
                }

                if (plane == null && !liberationDeclaree)
                {
                    Logger.WriteLine("Cannot update plane status: selected plane is null");
                    return;
                }

                // Même source que l'envoi du vol et le voyant (la zone de texte), contrôlée :
                // le 02/12/2026, un indicatif mal formé a été envoyé au site 194 fois.
                // Libération de l'avion déclaré en vol : l'indicatif de la déclaration (celui du jeton).
                string indicatif = liberationDeclaree && _indicatifDeclareEnVol != null
                    ? _indicatifDeclareEnVol
                    : IndicatifNormalise(tbCallsign.Text);
                if (indicatif == null)
                {
                    Logger.WriteLine("UpdatePlaneStatus: invalid callsign '" + tbCallsign.Text + "', status not sent");
                    return;
                }
                values["callsign"] = indicatif;
                values["plane"] = immat ?? plane.Immat;
                values["departure_icao"] = lbStartIata.Text;
                values["flying"] = isFlying.ToString();
                values["arrival_icao"] = tbEndICAO.Text;

                if (_currentPosition != null)
                {
                    //if the current position is not null, use it to update the position
                    values["latitude"] = _currentPosition.Location.Latitude.ToString("0.00000", CultureInfo.InvariantCulture);
                    values["longitude"] = _currentPosition.Location.Longitude.ToString("0.00000", CultureInfo.InvariantCulture);
                }
                else
                {
                    //if the current position is null, use 0 as altitude
                    values["latitude"] = "0";
                    values["longitude"] = "0";
                }

                if (data != null)
                {

                    bool result = await (data.UpdatePlaneStatus(isFlying, values));
                    if (result)
                    {
                        //si tout va bien...
                        if (isFlying == 1)
                        {
                            _planeReserved = true;
                            if (plane != null) plane.EnVol = 1;
                            _immatDeclareeEnVol = values["plane"];
                            _indicatifDeclareEnVol = indicatif;
                        }
                        else
                        {
                            _planeReserved = false;
                            if (plane != null) plane.EnVol = 0;
                            if (values["plane"] == _immatDeclareeEnVol)
                            {
                                _immatDeclareeEnVol = null;
                                _indicatifDeclareEnVol = null;
                            }
                        }
                    }
                    else
                    {
                        //si tout va mal ...
                        Logger.WriteLine("Error updating plane status on the database");
                    }
                }
                else
                {
                    //data is null ! we're not connected to a flight simulator
                }
            }
            catch (Exception ex)
            {
                //in case if check error, or exception during save, show a messagebox containing the error message
                ShowMsgBox("Exception caught", ex.Message, MessageBoxButtons.OK);
            }
        }


        private void tbEndICAO_TextChanged(object sender, EventArgs e)
        {
            // Obtenir le texte actuel
            string text = tbEndICAO.Text;

            // Transformer en majuscules
            text = text.ToUpper();

            // Garder uniquement les lettres majuscules et les chiffres
            text = new string(text.Where(c => char.IsUpper(c) || char.IsDigit(c)).ToArray());

            // Limiter la longueur du texte à 4 caractères
            if (text.Length > 4)
            {
                text = text.Substring(0, 4);
            }

            // Mettre à jour le texte de la TextBox si nécessaire
            if (text != tbEndICAO.Text)
            {
                int selectionStart = tbEndICAO.SelectionStart; // Sauvegarder la position du curseur
                tbEndICAO.Text = text;
                tbEndICAO.SelectionStart = selectionStart > text.Length ? text.Length : selectionStart; // Restaurer la position du curseur
            }

            //only send the update if the text is long enough
            if (text.Length == 4)
            {
                //push this event, so that other plugins are notified that the destination was set
                SimEventArg eventArg = new SimEventArg();
                eventArg.reason = SimEventArg.EventType.SETDESTINATION;
                eventArg.value = tbEndICAO.Text;
                SimEvent(eventArg);
            }
        }

        private void cbImmat_DrawItem(object sender, DrawItemEventArgs e)
        {
            e.DrawBackground();
            Brush myBrush = Brushes.Black;
            if (e.Index >= 0)
            {
                Avion item = (Avion)cbImmat.Items[e.Index];
                switch (item.Status)
                {
                    case Avion.PlaneStatus.Disponible:
                        myBrush = Brushes.Black;
                        break;
                    case Avion.PlaneStatus.Maintenance:
                    case Avion.PlaneStatus.Maintenance2:
                        myBrush = Brushes.LightGray;
                        break;
                    case Avion.PlaneStatus.Reserved:
                        if ((item.ReservedBy == tbCallsign.Text) && (reservationStatus == ReservationMgr.ReservationStatus.Accepted))
                            myBrush = Brushes.Blue; // réservataire
                        else
                            myBrush = Brushes.LightGray; // réservé, non sélectionnable
                        break;
                }
                e.Graphics.DrawString(item.visibleName, e.Font, myBrush, e.Bounds, StringFormat.GenericDefault);
            }
            e.DrawFocusRectangle();
        }

        private async void CbImmat_SelectedIndexChanged(object sender, EventArgs e)
        {
            //free the previous plane if it was marked as in flight
            if (currentPlane != null)
            {
                if ((currentPlane.EnVol == 1) && (currentPlane.DernierUtilisateur == tbCallsign.Text))
                {
                    Logger.WriteLine("Freeing the previous airplane on the database");
                    UpdatePlaneStatus(0, currentPlane.Immat);
                }
            }

            //reset the atLeastOneEngineFiring flag to force the detection of engine start for the new plane
            atLeastOneEngineFiring = false;
            Avion selectedPlane = (Avion)cbImmat.SelectedItem;
            //Avion selectedPlane = this.data.avions.Where(a => a.Immat == cbImmat.Text).FirstOrDefault();
            if (selectedPlane == null)
            {
                // plus d'avion sélectionné : la combo mission redevient modifiable (hors réservation)
                if (reservationStatus != ReservationMgr.ReservationStatus.Accepted) cbMission.Enabled = true;
                return;
            }
            if (selectedPlane != null)
            {
                if (!selectedPlane.IsSelectable(Settings.Default.callsign, reservationStatus))
                {
                    cbImmat.SelectedItem = null;
                    return;
                }
                string planeDesign = selectedPlane.Designation;

                //mettre a jour l'icone suivant le type_aeroport d'avion.

                switch (selectedPlane.Type)
                {
                    case ("Monomoteur"):
                        {
                            panelAircraftTypeIcon.BackgroundImage = Properties.Resources.monomoteur;
                        }
                    ; break;
                    case ("Bimoteur"):
                        {
                            panelAircraftTypeIcon.BackgroundImage = Properties.Resources.bimoteur;
                        }
                    ; break;
                    case ("Liner"):
                        {
                            panelAircraftTypeIcon.BackgroundImage = Properties.Resources.liner;
                        }
                    ; break;
                    case ("Helico"):
                        {
                            panelAircraftTypeIcon.BackgroundImage = Properties.Resources.helico;
                        }
                    ; break;
                }

                //vérifie les paramètres de l'avion selectionné (ex si l'avion est dans la base locale, si l'immat est correcte, etc)
                checkParameters();

                ////si cet avion est marqué comme deja en vol, c'est par l'utilisateur courant. 
                ////marque cet avion comme n'etant plus en vol.
                //if ((selectedPlane.EnVol == 1) && selectedPlane.DernierUtilisateur == tbCallsign.Text)
                //{
                //    Logger.WriteLine("Freeing the airplane on the database");
                //    UpdatePlaneStatus(0);
                //}

                //store last plane used
                currentPlane = selectedPlane;

                //filtrer les missions proposées selon le type de l'avion choisi
                //(pas avec une réservation acceptée : avion et mission sont imposés par la ligne)
                if (cbMission.Enabled && !updatingImmatFromMission && reservationStatus != ReservationMgr.ReservationStatus.Accepted)
                {
                    try
                    {
                        List<Mission> missionsFiltrees = await data.FetchMissionsForTypeAsync(selectedPlane.Type);
                        // Pendant l'attente du site, un autre avion a pu être choisi (par le pilote ou par la
                        // réservation) : cette réponse ne le concerne pas, il a son propre appel (19/12/2026).
                        if (!selectedPlane.Equals(cbImmat.SelectedItem as Avion)) return;
                        if (missionsFiltrees != null && missionsFiltrees.Count > 0
                            && reservationStatus != ReservationMgr.ReservationStatus.Accepted)
                        {
                            // conserve la mission courante si elle est toujours proposée pour ce type d'avion
                            Mission currentMission = cbMission.SelectedItem as Mission;
                            cbMission.Items.Clear();
                            cbMission.Items.AddRange(missionsFiltrees.ToArray());
                            cbMission.DisplayMember = "Libelle";
                            if (currentMission != null && cbMission.Items.Contains(currentMission))
                            {
                                cbMission.SelectedItem = currentMission;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Logger.WriteLine("Erreur lors du filtre des missions par type d'avion : " + ex.Message);
                    }
                }

                AppliquerMissionControle(selectedPlane);

                //push this event, so that other plugins are notified that the plane was selected
                SimEventArg eventArg = new SimEventArg();
                eventArg.reason = SimEventArg.EventType.SETAIRCRAFT;
                eventArg.value = selectedPlane.Designation;
                SimEvent(eventArg);
            }
        }


        private void BtnReset_Click(object sender, EventArgs e)
        {
            //reset flight avec demande de confirmation
            resetFlight(false);
            currentState = STATE.WAITING;
            UpdateStatus("Waiting for engine start");
        }

        private void resetFlightToolStripMenuItem_Click(object sender, EventArgs e)
        {
            //reset flight avec demande de confirmation
            resetFlight(false);
            currentState = STATE.WAITING;
            UpdateStatus("Waiting for engine start");
        }

        private void submitFlightToolStripMenuItem_Click(object sender, EventArgs e)
        {
            saveFlight();
        }

        private void engineStopTimer_Tick(object sender, EventArgs e)
        {
            // réservation : l'avion du vol reste verrouillé, un coup de molette pouvait le changer avant
            // l'envoi (JF, 19/12/2026) ; sans avion choisi, la liste reste modifiable
            cbImmat.Enabled = reservationStatus != ReservationMgr.ReservationStatus.Accepted || cbImmat.SelectedItem == null;
            tbEndICAO.Enabled = true;
            //stop this timer
            engineStopTimer.Stop();
            Logger.WriteLine("Engine stop confirmed");
            stopEngineConfirmed = true;
        }

        private void checkParameters()
        {
            string planeNomComplet = data.GetAircraftType();

            if (IndicatifNormalise(tbCallsign.Text) == null)
            {
                ledCheckCallsign.Color = Color.Red;
            }
            else
            {
                ledCheckCallsign.Color = Color.LightGreen;
            }

            List<string> knownImmat = LocalPlanesDB.GetPlaneName(planeNomComplet);
            Avion plane = cbImmat.SelectedItem as Avion;
            string immat = plane != null ? plane.Immat : string.Empty;

            bool foundError = false;

            if ((knownImmat != null) && (knownImmat.Count != 0))
            {
                if (!knownImmat.Contains(immat))
                {
                    foundError = true;
                }
            }
            else
            {
                //si l'avion n'est pas dans la base locale, on ne peut pas verifier l'immatriculation.  
                foundError = true;
            }

            if (foundError)
            {
                lbLibelleAvion.ForeColor = Color.Red;
                ledCheckAircraft.Color = Color.Red;
                ledCheckImmat.Color = Color.Red;
            }
            else
            {
                lbLibelleAvion.ForeColor = Color.White;
                ledCheckAircraft.Color = Color.LightGreen;
                ledCheckImmat.Color = Color.LightGreen;
            }

        }

        public async void ReadStaticValues()
        {
            try
            {

                if (data.isConnectedToSim && data.GetReadyToFly())
                {
                    Logger.WriteLine("Reading static values");
                    //commence à lire qq variables du simu : fuel & cargo, immat avion...
                    this.lbPayload.Text = data.GetPayload().ToString("0.00");
                    ledCheckPayload.Color = Color.LightGreen;

                    //Recupere le libellé de l'avion
                    string planeNomComplet = data.GetAircraftType();
                    lbLibelleAvion.Text = planeNomComplet;

                    checkParameters();

                    //recupere l'emplacement courant :
                    _currentPosition = data.GetPosition();

                    double lat = _currentPosition.Location.Latitude;
                    double lon = _currentPosition.Location.Longitude;

                    if ((data.aeroports != null) && (data.aeroports.Count > 0))
                    {
                        Aeroport currentAirport = Aeroport.FindClosestAirport(data.aeroports, lat, lon);
                        if ((currentAirport != null) && (currentAirport != localAirport))
                        {
                            localAirport = currentAirport;
                            string startAirportname = localAirport.name;

                            if ((data.aeroports != null) && (startAirportname != null))
                            {
                                // Votre code pour utiliser les avions et les aéroports
                                float fretOnAirport = await data.GetFretOnAirport(localAirport.ident);
                                //lbFret.Text = fretOnAirport.ToString() + " Kg available " + startAirportname;

                                if ((localAirport != null) && (fretOnAirport > 0))
                                {
                                    lbFret.Text = "Available freight at " + localAirport.ident + " : " + fretOnAirport.ToString();
                                    Logger.WriteLine(lbFret.Text);
                                    ledCheckFreight.Color = Color.LightGreen;
                                    ledCheckFreight.On = true;
                                }
                                else
                                {
                                    lbFret.Text = "No freight here";
                                    ledCheckFreight.Color = Color.LightGreen;
                                    ledCheckFreight.On = false;
                                }

                            }
                        }
                    }
                    staticValuesReadOnce = true;
                }
            }
            catch (Exception ex)
            {
                Logger.WriteLine("Exception caught : " + ex.Message);
            }
        }

        private void timerUpdateStaticValues_Tick(object sender, EventArgs e)
        {
            //si on est au sol, et moteur arretés, alors on continue de rafraichir les données statiques.
            //sinon (en vol, ou des que les moteurs sont allumés, on ne change plus ça).
            if ((onGround && !atLeastOneEngineFiring) || (!staticValuesReadOnce))
            {
                ReadStaticValues();
            }
        }

        private void tbCallsign_KeyPress(object sender, KeyPressEventArgs e)
        {
            if (e.KeyChar == (char)Keys.Return)
            {
                SaveCallSign();
            }
        }

        private void lbDesignationAvion_Click(object sender, EventArgs e)
        {

        }

        private void lbEndICAO_Click(object sender, EventArgs e)
        {

        }

        private void screenshotToolStripMenuItem_Click(object sender, EventArgs e)
        {

        }

        private void cbNote_SelectedIndexChanged(object sender, EventArgs e)
        {
            _note = short.Parse(cbNote.Text);
        }

        private void debugToolStripMenuItem_Click(object sender, EventArgs e)
        {
            dbg = new DebugForm();
            if (dbg.Visible) return;
            dbg.Show();
        }

        void ISimAddonPluginCtrl.SetExecutionFolder(string path)
        {
            Logger.WriteLine("Setting execution folder to: " + path);
            executionFolder = path;
        }

        public void ManageSimEvent(object sender, SimEventArg eventArg)
        {
            if (eventArg.reason == SimEventArg.EventType.SETCALLSIGN)
            {
                tbCallsign.Text = eventArg.value;
                SaveCallSign();
            }

            if (eventArg.reason == SimEventArg.EventType.SETDESTINATION)
            {
                tbEndICAO.Text = eventArg.value;
            }
        }

        private void btnFlightbook_Click(object sender, EventArgs e)
        {
            LocalFlightbookForm localFlightbookForm = new LocalFlightbookForm(this, data);
            localFlightbookForm.loadFlightbook(Properties.Settings.Default.LocalFlightbookFile);
            //localFlightbookForm.ShowDialog(this);
            if (OnShowDialog != null)
            {
                OnShowDialog(this, localFlightbookForm);
            }
        }

        private void updatePlaneStatusTimer_Tick(object sender, EventArgs e)
        {
            // Le minuteur ne tourne que pendant un vol (démarré au début, arrêté à la fin, au reset et
            // à la fermeture) : toujours « en vol ». Avant le 06/12/2026, un premier flying=1 perdu
            // faisait envoyer flying=0 toutes les 30 s pendant tout le vol.
            UpdatePlaneStatus(1);
        }

        private void ledCheckAircraft_DoubleClick(object sender, EventArgs e)
        {
            string simPlane = lbLibelleAvion.Text;
            List<string> knownImmat = LocalPlanesDB.GetPlaneName(simPlane);
            Avion plane = cbImmat.SelectedItem as Avion;
            string immat = plane != null ? plane.Immat : string.Empty;
            if ((knownImmat != null) && (knownImmat.Count != 0))
            {
                if (knownImmat.Contains(immat))
                {
                    Logger.WriteLine("Removing plane from local database: " + simPlane + " / " + immat);
                    LocalPlanesDB.RemovePlane(simPlane, immat);
                }
                else
                {
                    Logger.WriteLine("Adding new plane to local database: " + simPlane + " / " + immat);
                    LocalPlanesDB.SetPlane(simPlane, immat);
                }
            }
            else
            {
                Logger.WriteLine("Adding new plane to local database: " + simPlane + " / " + immat);
                LocalPlanesDB.SetPlane(simPlane, immat);
            }
            checkParameters();
        }

        private void ledCheckAircraft_MouseHover(object sender, EventArgs e)
        {
            toolTip1.ToolTipTitle = "Aircraft registration";
            string tipText = "Double click to add/remove this registration from the local database";
            toolTip1.SetToolTip((Control)sender, tipText);
            toolTip1.Show(tipText, this, 5000);
        }

        private void ledCheckAircraft_MouseEnter(object sender, EventArgs e)
        {
            //change the cursor to a hand
            this.Cursor = Cursors.Hand;
        }

        private void ledCheckAircraft_MouseLeave(object sender, EventArgs e)
        {
            //change the cursor to default
            this.Cursor = Cursors.Default;
        }

        /// <summary>
        /// Apply a reservation: select immatriculation if present, set departure ICAO and set comment to "vol régulier".
        /// Public so Form1 can call it via reflection.
        /// </summary>
        public void ApplyReservation(string immat, string departureIcao, string arrivalIcao = "")
        {
            if (this.InvokeRequired)
            {
                this.BeginInvoke(new Action(() => ApplyReservation(immat, departureIcao, arrivalIcao)));
                return;
            }

            try
            {
                if (!string.IsNullOrWhiteSpace(immat) && (cbImmat != null))
                {
                    // helper to normalize immatriculation strings for comparison
                    static string NormalizeImmat(string s)
                    {
                        if (string.IsNullOrWhiteSpace(s)) return string.Empty;
                        return new string(s.ToUpperInvariant().Where(c => char.IsLetterOrDigit(c)).ToArray());
                    }

                    string targetNorm = NormalizeImmat(immat);

                    Avion foundAvion = null;
                    foreach (var item in cbImmat.Items.Cast<object>())
                    {
                        if (item == null) continue;
                        var t = item.GetType();
                        var imProp = t.GetProperty("Immat");
                        string itemImmat = imProp != null ? imProp.GetValue(item)?.ToString() ?? string.Empty : item.ToString();
                        if (NormalizeImmat(itemImmat) == targetNorm)
                        {
                            foundAvion = item as Avion;
                            break;
                        }
                    }

                    // Met à jour le statut et le réservataire
                    foundAvion.Status = SimDataManager.Avion.PlaneStatus.Reserved;
                    foundAvion.DernierUtilisateur = tbCallsign.Text;

                    // Force la sélection
                    //_suppressSelectionValidation = true;
                    cbImmat.SelectedItem = foundAvion;

                    cbImmat.Refresh();
                    // Empêche la modification par l'utilisateur
                    cbImmat.Enabled = false;

                    // send the SETAIRCRAFT event
                    SimEventArg eventArg = new SimEventArg();
                    eventArg.reason = SimEventArg.EventType.SETAIRCRAFT;
                    eventArg.value = foundAvion.Designation;
                    SimEvent(eventArg);

                    checkParameters();

                    // Marque l'avion comme réservé dans la base de données
                    data.ApplyReservation(Settings.Default.callsign, reservation);
                }

                if (!string.IsNullOrWhiteSpace(departureIcao) && lbStartIata != null)
                {
                    lbStartIata.Text = departureIcao.ToUpper();

                    //send the SETDEPARTURE event so that METAR can load local weather
                    SimEventArg startEvent = new SimEventArg();
                    startEvent.reason = SimEventArg.EventType.SETDEPARTURE;
                    startEvent.value = departureIcao.ToUpper();
                    SimEvent(startEvent);
                }

                // set arrival ICAO in ACARS (tbEndICAO or tbArrival equivalent)
                try
                {
                    if (!string.IsNullOrWhiteSpace(arrivalIcao))
                    {
                        var tbEnd = this.GetType().GetField("tbEndICAO", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(this) as TextBox;
                        if (tbEnd != null)
                        {
                            tbEnd.Text = arrivalIcao.ToUpper();
                        }
                        else
                        {
                            // maybe property
                            var prop = this.GetType().GetProperty("tbEndICAO", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                            if (prop != null)
                            {
                                var tb = prop.GetValue(this) as TextBox;
                                if (tb != null) tb.Text = arrivalIcao.ToUpper();
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Logger.WriteLine("ApplyReservation: setting arrival ICAO failed: " + ex.Message);
                }
                // Sélectionne la mission "Lignes Régulières" si pas déjà sélectionnée
                if (cbMission.SelectedItem == null)
                {
                    SelectMissionLignesRegulieres("ApplyReservation");
                }

                if (tbCommentaires != null)
                {
                    tbCommentaires.Text = "Vol régulier.";
                }

                Logger.WriteLine($"ApplyReservation applied immat={immat} dep={departureIcao}");
            }
            catch (Exception ex)
            {
                Logger.WriteLine("ApplyReservation error: " + ex.Message);
            }
        }

        private async void cbMission_SelectedIndexChanged(object sender, EventArgs e)
        {
            Mission selectedMission = (Mission)cbMission.SelectedItem;
            if (selectedMission != null)
            {
                // La mission de contrôle n'est sélectionnable à la main que si l'avion choisi
                // doit la faire (ControleAFaire=1) ; elle est posée automatiquement sinon.
                if (selectedMission.EstControle == 1)
                {
                    Avion selAvion = cbImmat.SelectedItem as Avion;
                    if (selAvion == null || selAvion.ControleAFaire != 1)
                    {
                        ShowMsgBox("La mission de contrôle est attribuée automatiquement à un avion qui doit la faire.", "Flight Recorder", MessageBoxButtons.OK);
                        cbMission.SelectedItem = null;
                        return;
                    }
                    // mission de contrôle valide : pas de filtre des avions (accepte tous les types)
                    return;
                }
                if (!selectedMission.IsSelectable(reservationStatus == ReservationMgr.ReservationStatus.Accepted))
                {
                    string message = "No reservation found for this mission\n";
                    message += "Please make a reservation on the website before selecting this mission.";
                    ShowMsgBox(message, "Flight Recorder", MessageBoxButtons.OK);
                    cbMission.SelectedItem = null;
                    return;
                }

                //filtrer les avions proposés selon la mission choisie (api_getFlotte.php?mission=...)
                //(pas avec une réservation acceptée : l'avion est imposé par la ligne)
                if (cbImmat.Enabled && reservationStatus != ReservationMgr.ReservationStatus.Accepted)
                {
                    await FiltrerAvionsParMissionAsync(selectedMission.Libelle);
                }
            }
        }

        /// <summary>
        /// Recharge la combo des immatriculations avec uniquement les avions habilités
        /// pour la mission choisie (api_getFlotte.php?mission=...). La sélection courante
        /// est conservée si l'avion est toujours habilité, sinon elle est vidée.
        /// </summary>
        private async Task FiltrerAvionsParMissionAsync(string missionLibelle)
        {
            updatingImmatFromMission = true;
            try
            {
                List<Avion> avionsHabilites = await data.FetchAvionsForMissionAsync(missionLibelle);
                if (avionsHabilites == null) return; //erreur réseau : on garde la liste courante
                // réservation acceptée pendant l'attente du site : l'avion réservé ne doit pas être retiré
                if (reservationStatus == ReservationMgr.ReservationStatus.Accepted) return;
                // une autre mission a été choisie pendant l'attente : elle a son propre appel (19/12/2026)
                if (cbMission.SelectedItem is Mission choisie && choisie.Libelle != missionLibelle) return;
                // les avions de la flotte, pas des copies : la fin de réservation et le
                // rafraîchissement doivent atteindre ce qui est affiché (08/12/2026)
                avionsHabilites = data.AvionsDeLaFlotte(avionsHabilites);
                avionsHabilites.Sort();
                Avion current = cbImmat.SelectedItem as Avion;
                cbImmat.Items.Clear();
                foreach (Avion avion in avionsHabilites)
                {
                    if (avion.Immat != null)
                    {
                        cbImmat.Items.Add(avion);
                    }
                }
                cbImmat.DisplayMember = "visibleName";
                if ((current != null) && (cbImmat.Items.Contains(current)))
                {
                    cbImmat.SelectedItem = current;
                }
                else
                {
                    cbImmat.SelectedItem = null;
                }
            }
            catch (Exception ex)
            {
                Logger.WriteLine("Erreur lors du filtre des avions par mission : " + ex.Message);
            }
            finally
            {
                updatingImmatFromMission = false;
            }
        }

        /// <summary>Texte de la combo mission tant que le pilote n'a rien choisi (JF, 04/12/2026).</summary>
        internal const string TexteChoixMission = "Choisir votre mission";

        private void cbMission_DrawItem(object sender, DrawItemEventArgs e)
        {
            // Draw the background of the item.
            e.DrawBackground();
            Brush myBrush = Brushes.Black;
            // Zone d'édition sans sélection (index -1) : invite en gris. Seulement dessinée :
            // cbMission.Text reste vide, donc rien n'est envoyé au site comme mission.
            if (e.Index < 0)
            {
                // Combo focalisée : Windows passe State=Selected, fond Highlight (bleu) où le gris
                // serait illisible -> HighlightText. Sinon GrayText (#6D6D6D, contraste 5,2:1 sur blanc).
                Brush invite = (e.State & DrawItemState.Selected) == DrawItemState.Selected
                    ? SystemBrushes.HighlightText
                    : SystemBrushes.GrayText;
                using (var sf = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center })
                    e.Graphics.DrawString(TexteChoixMission, e.Font, invite, e.Bounds, sf);
                return;
            }
            // Determine the color based on the item status
            if (e.Index >= 0)
            {
                Mission item = (Mission)cbMission.Items[e.Index];
                if (item.IsSelectable(reservationStatus == ReservationMgr.ReservationStatus.Accepted))
                {
                    myBrush = Brushes.Black;
                }
                else
                {
                    myBrush = Brushes.LightGray;
                }
                e.Graphics.DrawString(item.Libelle, e.Font, myBrush, e.Bounds, StringFormat.GenericDefault);
            }
        }

        private async void timerUpdateFleetStatus_Tick(object sender, EventArgs e)
        {
            //si on est au sol, et moteur arretés, alors on continue de rafraichir les données statiques.
            if (onGround && !atLeastOneEngineFiring)
            {
                if (data.avions.Count > 0)
                {
                    Avion choisi = cbImmat.SelectedItem as Avion;
                    int controleAvant = choisi != null ? choisi.ControleAFaire : 0;
                    await data.UpdatePlaneFromSheet();
                    cbImmat.Invalidate(); // couleurs de la liste selon l'état relu
                    // flag de contrôle changé sur le site pour l'avion choisi (vol de contrôle
                    // validé ailleurs, sortie de maintenance) : mission recalculée, hors vol en cours
                    if (choisi != null && choisi.ControleAFaire != controleAvant && currentState == STATE.WAITING)
                    {
                        Logger.WriteLine("Avion " + choisi.Immat + " : contrôle à faire relu = " + choisi.ControleAFaire);
                        AppliquerMissionControle(choisi);
                    }
                }
            }
        }

        public string getFlightReport(REPORTFORMAT format)
        {
            string report = string.Empty;
            Flight lastFlight = localFlightBook.GetLastFLight();
            if (lastFlight != null)
            {
                //create a flight report in markdown format
                switch(format)
                {
                    case REPORTFORMAT.MD:
                        report = lastFlight.GenerateMarkdownReport();
                        break;
                    case REPORTFORMAT.JSON:
                        //return a json structure
                        report = lastFlight.GenerateJSONReport();
                        break;
                    case REPORTFORMAT.HTML:
                        report = lastFlight.GenerateHTMLReport();
                        break;
                    default:
                        report = "{ \"error\": \"Unknown format requested\" }";
                        break;
                }
                return report;
            }
            else
            {
                //return a basic json structure with an error message
                return "<H2>No flight found !</H2>";
            }
        }
    }
}
