using FlightRecPlugin.Properties;
using SimAddonLogger;
using SimDataManager;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Quic;
using System.Reflection;
using System.Security.Policy;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace FlightRecPlugin
{
    public partial class SaveFlightDialog : Form
    {
        simData data;
        private FlightRecCtrl pluginCtrl;

        private string _simPlane = string.Empty;

        public string returnMessage { get; set; } = string.Empty;

        public string Callsign { get; set; }
        public string Immat
        {
            get
            {
                string plane = (string)cbImmat.SelectedItem;
                return plane;
            }
            set
            {
                cbImmat.Text = value;
            }
        }

        public string SimPlane
        {
            get
            {
                return _simPlane;
            }
            set
            {
                tbSimPlane.Text = value;
                _simPlane = value;
            }
        }

        public double Cargo
        {
            get
            {
                return (double)valCargo.Value;
            }
            set
            {
                PoserValeur(valCargo, value);
            }
        }
        public string DepartureICAO
        {
            get
            {
                return tbDepICAO.Text;
            }
            set
            {
                tbDepICAO.Text = value;
            }
        }
        public double DepartureFuel
        {
            get
            {
                return (double)valDepFuel.Value;
            }
            set
            {
                PoserValeur(valDepFuel, value);
            }
        }
        public DateTime DepartureTime
        {
            get
            {
                return dtDeparture.Value;
            }
            set
            {
                dtDeparture.Value = value;
            }
        }
        public string ArrivalICAO
        {
            get
            {
                return tbArrICAO.Text;
            }
            set
            {
                tbArrICAO.Text = value;
            }
        }
        public DateTime ArrivalTime
        {
            get
            {
                return dtArrival.Value;
            }
            set
            {
                dtArrival.Value = value;
            }
        }
        public double ArrivalFuel
        {
            get
            {
                return (double)valArrFuel.Value;
            }
            set
            {
                PoserValeur(valArrFuel, value);
            }
        }
        public string Comment
        {
            get
            {
                return tbComments.Text;
            }
            set
            {
                tbComments.Text = value;
            }
        }
        public short Note
        {
            get
            {
                return (short)valNote.Value;
            }
            set
            {
                valNote.Value = value;
            }
        }

        public string Mission
        {
            get
            {
                return cbMission.Text;
            }
            set
            {
                // Avion de mission de contrôle déjà sélectionné et aucune mission présélectionnée :
                // on force la mission de contrôle (cohérence avion/mission exigée côté serveur).
                if (string.IsNullOrEmpty(value) && IsAvionControle(Immat))
                {
                    Mission missionControle = data.missions.FirstOrDefault(m => m.EstControle == 1);
                    if (missionControle != null) value = missionControle.Libelle;
                }
                cbMission.Text = value;
                _missionImposee = !string.IsNullOrEmpty(cbMission.Text);
                UpdateControleCheckboxes();
            }
        }
        // Mission reçue de l'ACARS : verrouillée pour un vol sur réservation. Reçue vide (vol dérouté :
        // CheckBeforeSave la retire), elle reste à choisir ici : avant le 19/12/2026, elle était vide et
        // verrouillée, le vol ne pouvait pas être envoyé.
        private bool _missionImposee = false;

        private bool IsAvionControle(string immat)
        {
            if (string.IsNullOrEmpty(immat)) return false;
            return data.avions.Any(a => a.Immat == immat && a.ControleAFaire == 1);
        }

        public List<string> Missions
        {
            set
            {
                cbMission.Items.Clear();
                cbMission.Items.AddRange(value.ToArray());
            }
        }

        public List<string> Planes
        {
            set
            {
                cbImmat.Items.Clear();
                cbImmat.Items.AddRange(value.ToArray());
            }
        }

        public string GPSTrace { get; set; }

        /// <summary>Heure envoyée au site : toujours "HH:mm" (avant : ToShortTimeString, "2:30 PM" en anglais).</summary>
        public static string FormatFlightTime(DateTime t) => t.ToString("HH:mm", CultureInfo.InvariantCulture);
        // temps passé en pause dans le simulateur : retiré de la durée envoyée au site (flight_time_seconds)
        public TimeSpan PauseDuration { get; set; } = TimeSpan.Zero;
        public bool IsReservationLocked { get; set; } = false;

        // Vol de contrôle post-maintenance : le pilote a effectué au moins une limite de décrochage / un arrêt moteur.
        // Pré-rempli par la détection auto (offset stall warning), mais modifiable manuellement via les cases à cocher.
        public bool StallOk { get => chkStall.Checked; set => chkStall.Checked = value; }
        public bool EngineCutOk { get => chkEngineCut.Checked; set => chkEngineCut.Checked = value; }

        // Vol de contrôle envoyé sans la case stall : le site le refuse (vol rejeté, mails au pilote et à l'admin).
        // 13/12/2026 : SKY0014 sur F-GNEO (X-Plane), alarme de l'avion non vue par SimBridge, vol rejeté
        // puis renvoyé après avoir coché la case. On demande maintenant confirmation avant l'envoi.
        public const string MessageStallAConfirmer =
            "La case « Limite de décrochage effectuée (stall) » n'est pas cochée.\n\n" +
            "Sans elle, le site refusera ce vol de contrôle.\n" +
            "SimAddon ne détecte pas l'alarme de décrochage de tous les avions : si vous avez fait " +
            "la limite de décrochage, répondez Non, cochez la case, puis envoyez.\n\n" +
            "Envoyer quand même ?";

        /// <summary>Vrai si la case stall est active (vol de contrôle) et non cochée.</summary>
        public bool StallAConfirmer() => chkStall.Enabled && !chkStall.Checked;

        // Valeur lue au simulateur posée dans un champ numérique : jamais d'exception (05/12/2026,
        // A340-600 de SKY0021 à 102 662 kg alors que le champ plafonnait à 99 999 : la fenêtre
        // d'envoi ne s'ouvrait pas). NaN ou négatif -> minimum ; au-delà du maximum -> maximum.
        internal static void PoserValeur(NumericUpDown champ, double valeur)
        {
            decimal v;
            if (double.IsNaN(valeur) || valeur <= (double)champ.Minimum) v = champ.Minimum;
            else if (valeur >= (double)champ.Maximum) v = champ.Maximum;
            else v = (decimal)valeur;
            champ.Value = v;
        }

        public SaveFlightDialog(FlightRecCtrl parent, simData _data)
        {
            InitializeComponent();
            //set default values for properties
            data = _data;
            pluginCtrl = parent;

            dtDeparture.Value = data.GetSimDateTimeUTC();
            dtArrival.Value = data.GetSimDateTimeUTC();
            valNote.Value = 8;
            List<string> missions = new List<string>();

            // La mission de contrôle reste dans la liste (sinon .Text ne s'affiche pas en
            // DropDownList) ; la sélection manuelle est bloquée dans cbMission_SelectedIndexChanged
            // si l'avion choisi n'a pas ControleAFaire=1.
            missions.AddRange(data.missions.Select(mission => mission.Libelle).Where(mission => !string.IsNullOrEmpty(mission)).ToArray());
            Missions = missions;

            data.avions.Sort();
            // Parcourez la liste des avions
            List<string> immatriculations = new List<string>();
            foreach (Avion avion in data.avions)
            {
                if (null != avion.Immat)
                {
                    //immatriculations.Add(avion.Immat);
                    cbImmat.Items.Add(avion);
                    immatriculations.Add(avion.Immat);
                }
            }
            Planes = immatriculations;

            // l'immat peut changer dans la boîte de dialogue : le fieldset vol de contrôle suit
            // (dégrisé uniquement pour une immat concernée)
            cbImmat.SelectedIndexChanged += (s, e) => UpdateControleCheckboxes();
        }

        // Filtre la combo des immatriculations selon la mission choisie (api_getFlotte.php?mission=...)
        /// <summary>
        /// Grise les cases « vol de contrôle » (stall / arrêt moteur) quand la mission
        /// sélectionnée n'est pas une mission de contrôle (MISSIONS.est_controle=1).
        /// </summary>
        private void UpdateControleCheckboxes()
        {
            string mission = cbMission.Text;
            bool estControle = !string.IsNullOrEmpty(mission)
                && data.missions.Any(m => m.Libelle == mission && m.EstControle == 1);
            // Le fieldset "Vol de contrôle post-maintenance" reste toujours affiché, mais grisé :
            // les cases ne sont dégrisées que pour une immat concernée (ControleAFaire=1)
            // avec la mission de contrôle sélectionnée.
            bool concerne = ChampControleActif(estControle, IsAvionControle(Immat));
            chkStall.Enabled = concerne;
            chkEngineCut.Enabled = concerne;
            if (!concerne)
            {
                chkStall.Checked = false;
                chkEngineCut.Checked = false;
            }
            // Vol de contrôle : immat et mission verrouillées (cohérence avion/mission exigée côté serveur)
            cbImmat.Enabled = !estControle && !IsReservationLocked;
            cbMission.Enabled = !estControle && !(IsReservationLocked && _missionImposee);
        }

        /// <summary>
        /// Vrai si le fieldset "vol de contrôle" doit être dégrisé : la mission de contrôle
        /// est sélectionnée ET l'immat choisie est concernée (ControleAFaire=1).
        /// </summary>
        public static bool ChampControleActif(bool missionEstControle, bool immatEnControle)
        {
            return missionEstControle && immatEnControle;
        }

        private async void cbMission_SelectedIndexChanged(object sender, EventArgs e)
        {
            string mission = cbMission.Text;
            if (string.IsNullOrEmpty(mission)) return;
            // La mission de contrôle n'est sélectionnable à la main que si l'avion choisi
            // doit la faire (ControleAFaire=1) ; elle est forcée automatiquement sinon.
            if (data.missions.Any(m => m.Libelle == mission && m.EstControle == 1) && !IsAvionControle(Immat))
            {
                pluginCtrl.ShowMsgBox("La mission de contrôle est attribuée automatiquement à un avion qui doit la faire.", "Mission de contrôle", MessageBoxButtons.OK);
                cbMission.Text = string.Empty;
                UpdateControleCheckboxes();
                return;
            }
            UpdateControleCheckboxes();
            // vol sur réservation : l'avion est celui du vol (combo verrouillée), le filtre ne doit pas le retirer
            if (IsReservationLocked) return;
            try
            {
                List<Avion> avionsHabilites = await data.FetchAvionsForMissionAsync(mission);
                if (avionsHabilites == null) return; //erreur réseau : on garde la liste courante
                avionsHabilites.Sort();
                List<string> immatriculations = new List<string>();
                foreach (Avion avion in avionsHabilites)
                {
                    if (avion.Immat != null)
                    {
                        immatriculations.Add(avion.Immat);
                    }
                }
                string current = Immat;
                Planes = immatriculations;
                if (immatriculations.Contains(current))
                {
                    Immat = current;
                }
            }
            catch (Exception ex)
            {
                Logger.WriteLine("Erreur lors du filtre des avions par mission (dialog) : " + ex.Message);
            }
        }

        private async void btnSave_Click(object sender, EventArgs e)
        {
            bool result = true;
            btnSave.Enabled = false;
            btnCancel.Enabled = false;
            //check the simplane versus the immat using the LocalPlanesDB
            if (SimPlane != string.Empty)
            {
                List<string> planes = LocalPlanesDB.GetPlaneName(SimPlane);
                if (planes != null)
                {
                    if (!planes.Contains(Immat))
                    {
                        string message = "Selected plane (" + Immat + ") doesn't match the plane in the sim (" + SimPlane + ")\n";
                        message += "possible registered immats for this sim plane are:\n";
                        foreach (string p in planes)
                        {
                            message += " - " + p + "\n";
                        }
                        message += "Please correct the immat or associate the plane in the local DB";
                        pluginCtrl.ShowMsgBox(message, "Plane mismatch", MessageBoxButtons.OK);
                        result = false;
                    }
                }
                else
                {
                    Logger.WriteLine("can't check sim plane, no local DB entry for " + SimPlane);
                    DialogResult action = pluginCtrl.ShowMsgBox("Can't find the sim plane in local DB, can't check the plane.\n Hit retry to confirm plane association and continue", "No local DB entry", MessageBoxButtons.RetryCancel);

                    if (action == DialogResult.Retry)
                    {
                        Logger.WriteLine("user choose to associate plane " + Immat + " to sim plane " + SimPlane);
                        LocalPlanesDB.SetPlane(SimPlane, Immat);
                    }
                    else
                    {
                        Logger.WriteLine("user choose to cancel flight save");
                        result = false;
                    }
                }
            }
            else
            {
                pluginCtrl.ShowMsgBox("Can't check the plane, no plane detected from sim", "No plane detected", MessageBoxButtons.OK);
                Logger.WriteLine("can't check plane, no plane detected from sim");
            }

            //check the departure ICAO
            if (data.aeroports != null)
            {
                Aeroport? start = data.aeroports.Find(a => a.ident.ToLower() == DepartureICAO.ToLower());
                if (start == null)
                {
                    pluginCtrl.ShowMsgBox("Can't find departure ICAO in database", "Unknown departure", MessageBoxButtons.OK);
                    result = false;
                }
            }
            else
            {
                pluginCtrl.ShowMsgBox("Can't find start ICAO in database, aeroport DB is empty", "No aeroport DB", MessageBoxButtons.OK);
                Logger.WriteLine("can't check departure, aeroport DB is empty");
                result = false;
            }

            if (data.aeroports != null)
            {
                //check the departure ICAO
                Aeroport? end = data.aeroports.Find(a => a.ident.ToLower() == ArrivalICAO.ToLower());
                if (end == null)
                {
                    pluginCtrl.ShowMsgBox("Can't find arrival ICAO in database", "Unknown arrival", MessageBoxButtons.OK);
                    result = false;
                }
            }
            else
            {
                pluginCtrl.ShowMsgBox("Can't find start ICAO in database, aeroport DB is empty", "No aeroport DB", MessageBoxButtons.OK);
                Logger.WriteLine("can't check departure, aeroport DB is empty");
                result = false;
            }

            if (Mission == string.Empty)
            {
                pluginCtrl.ShowMsgBox("Please select a mission", "No mission selected", MessageBoxButtons.OK);
                result = false;
            }
            else if (Immat == string.Empty)
            {
                pluginCtrl.ShowMsgBox("Please select a plane", "No plane selected", MessageBoxButtons.OK);
                result = false;
            }
            else if (ArrivalFuel >= DepartureFuel)
            {
                pluginCtrl.ShowMsgBox("Departure fuel can't be lower than arrival fuel", "Fuel error", MessageBoxButtons.OK);
                result = false;
            }
            else if ((DepartureICAO == string.Empty) || (ArrivalICAO == string.Empty))
            {
                pluginCtrl.ShowMsgBox("Please check departure and arrival ICAOs", "No ICAO", MessageBoxButtons.OK);
                result = false;
            }

            // vol de contrôle sans la case stall : question avant l'envoi (Non = retour à la fenêtre, sur la case)
            if (result && StallAConfirmer()
                && pluginCtrl.ShowMsgBox(MessageStallAConfirmer, "Vol de contrôle", MessageBoxButtons.YesNo) != DialogResult.Yes)
            {
                btnCancel.Enabled = true;
                btnSave.Enabled = true;
                chkStall.Focus();
                return;
            }

            if (result)
            {
                Dictionary<string, string> values = new Dictionary<string, string>();

                // Construction du dictionnaire à partir de flightdata
                var flightData = new Dictionary<string, string>
                    {
                        { "callsign", Callsign},
                        { "immatriculation", Immat },
                        { "departure_icao", DepartureICAO },
                        { "departure_fuel", DepartureFuel.ToString("0.00", CultureInfo.InvariantCulture) },
                        // S-06 : format fixe HH:mm, indépendant de la langue de Windows
                        { "departure_time", FormatFlightTime(DepartureTime) },
                        { "arrival_icao", ArrivalICAO },
                        { "arrival_fuel", ArrivalFuel.ToString("0.00", CultureInfo.InvariantCulture) },
                        { "arrival_time", FormatFlightTime(ArrivalTime) },
                        { "note_du_vol", Note.ToString("0.00", CultureInfo.InvariantCulture) },
                        { "mission", Mission },
                        { "commentaire", Comment },
                        { "payload", Cargo.ToString("0.00", CultureInfo.InvariantCulture) },
                        // champs pour le vol de contrôle post-maintenance (utilisés par le serveur si mission = contrôle)
                        { "stall_ok", StallOk ? "1" : "0" },
                        { "engine_cut_ok", EngineCutOk ? "1" : "0" },
                        // Add GPS data if available
                        { "tracegps", string.IsNullOrWhiteSpace(GPSTrace) ? string.Empty : GPSTrace }
                    };

                // durée du vol sans les pauses, à la seconde (le site la préfère à arrivée - départ s'il la reçoit)
                int? flightSeconds = FlightTimeCalc.FlightSecondsWithoutPause(DepartureTime, ArrivalTime, PauseDuration);
                if (flightSeconds.HasValue)
                {
                    flightData["flight_time_seconds"] = flightSeconds.Value.ToString(CultureInfo.InvariantCulture);
                }

                if (string.IsNullOrWhiteSpace(DepartureICAO) || DepartureICAO == "Not Yet Available")
                    throw new Exception("Aéroport de départ non détecté !");
                if (string.IsNullOrWhiteSpace(ArrivalICAO) || ArrivalICAO == "Waiting end flight ...")
                    throw new Exception("Aéroport d’arrivée non détecté !");
                if (string.IsNullOrWhiteSpace(Mission))
                    throw new Exception("Mission non sélectionnée !");
                if (DepartureTime == DateTime.UnixEpoch || ArrivalTime == DateTime.UnixEpoch)
                    throw new Exception("Heure de départ ou d’arrivée non détectée !");

                // Changer le curseur en sablier et forcer le rafraîchissement
                this.Cursor = Cursors.WaitCursor;
                this.Update();
                Application.DoEvents();

                (result, returnMessage) = await data.SendFlightDataToPhpAsync(flightData);
                
                // Restaurer le curseur par défaut
                this.Cursor = Cursors.Default;

                if (result)
                {
                    this.DialogResult = DialogResult.OK;
                    btnCancel.Enabled = true;
                    btnSave.Enabled = true;
                    this.Close();
                }
                else
                {
                    string message = "Error sending flight to server:\n" + returnMessage;
                    message+= "\n\nPlease check your data, connection to site and try again.";
                    pluginCtrl.ShowMsgBox(message, "Error", MessageBoxButtons.OK);
                }
            }
            else
            {
                pluginCtrl.ShowMsgBox("Error sending flight to server", "Error", MessageBoxButtons.OK);
                this.DialogResult = DialogResult.None;
            }
            btnCancel.Enabled = true;
            btnSave.Enabled = true;
        }

        private void valArrFuel_ValueChanged(object sender, EventArgs e)
        {
            if (valArrFuel.Value > valDepFuel.Value)
            {
                valDepFuel.Value = valArrFuel.Value;
            }
        }

        private void valDepFuel_ValueChanged(object sender, EventArgs e)
        {

            if (valArrFuel.Value > valDepFuel.Value)
            {
                valArrFuel.Value = valDepFuel.Value;
            }
        }

        private void tbDepICAO_TextChanged(object sender, EventArgs e)
        {

        }

        private void SaveFlightDialog_Load(object sender, EventArgs e)
        {
            if (IsReservationLocked)
            {
                cbImmat.Enabled = false;
                tbDepICAO.Enabled = false;
                tbArrICAO.Enabled = false;
                // cbMission : voir UpdateControleCheckboxes (verrouillée seulement si elle est remplie)

                // Ajoutez ici d'autres champs à griser si nécessaire
            }
            // état initial : cases vol de contrôle grisées sauf si la mission est une mission de contrôle
            UpdateControleCheckboxes();
        }
    }
}
