using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using SimAddonPlugin;
using SimDataManager;
using SimAddonLogger;
using static SimAddonPlugin.ISimAddonPluginCtrl;

namespace FuelPlannerPlugin
{
    /// <summary>
    /// Onglet « Fuel » : carburant à embarquer, d'après la consommation moyenne des vols du site
    /// (portage de skywings-fuel-planner). Lit seulement le site (une requête par jour au plus,
    /// voir FuelStatsCache) ; n'envoie rien au site et n'écrit rien dans le simulateur.
    /// </summary>
    public class FuelPlannerCtrl : UserControl, ISimAddonPluginCtrl
    {
        private simData _data;
        private FuelStatsCache _cache;
        private readonly FuelPlannerState _state = new FuelPlannerState();
        private bool _updatingUi;
        private DateTime _lastSituationRefresh = DateTime.MinValue;

        private readonly ComboBox cbAircraft = new ComboBox();
        private readonly TextBox tbDeparture = new TextBox();
        private readonly TextBox tbArrival = new TextBox();
        private readonly HintTextBox tbAlternate = new HintTextBox { Hint = "optional" };
        private readonly Label lbAlternateInfo = new Label();
        private readonly NumericUpDown nudDistance = new NumericUpDown();
        private readonly Label lbDistanceSource = new Label();
        private readonly NumericUpDown nudReserve = new NumericUpDown();
        private readonly ComboBox cbUnit = new ComboBox();
        private readonly NumericUpDown nudDensity = new NumericUpDown();
        private readonly Button btnResetDensity = new Button();
        // addition sous le total (option C aérée, JF 16/12/2026) : libellé, valeur, formule
        private readonly Label lbTrip = new Label();
        private readonly Label lbTripFormula = new Label();
        private readonly Label lbAlternateCaption = new Label();
        private readonly Label lbAlternate = new Label();
        private readonly Label lbAlternateFormula = new Label();
        private readonly Label lbReserve = new Label();
        private readonly Label lbReserveFormula = new Label();
        private readonly Label lbSum = new Label();
        private readonly Label lbTotal = new Label();
        private readonly Label lbCost = new Label();
        private readonly Label lbReference = new Label();
        private readonly Label lbOnBoard = new Label();
        private readonly Label lbMargin = new Label();
        private readonly Label lbMessage = new Label();
        private readonly Label lbMethod = new Label();
        private readonly Label lbDataStatus = new Label();
        private readonly Button btnUpdate = new Button();

        public FuelPlannerCtrl()
        {
            BuildUi();
            _state.AirportLookup = LookupAirport;
            VisibleChanged += FuelPlannerCtrl_VisibleChanged;
        }

        // ------------------------------------------------------------------ interface graphique
        private void BuildUi()
        {
            SuspendLayout();
            Font = new Font("Segoe UI", 9F);
            BackColor = FuelTheme.Back;
            ForeColor = FuelTheme.Text;
            AutoScroll = true;

            var grid = new TableLayoutPanel
            {
                ColumnCount = 3,
                Dock = DockStyle.Top,
                AutoSize = true,
                Padding = new Padding(10, 4, 10, 4),
                BackColor = FuelTheme.Back,
            };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            cbAircraft.DropDownStyle = ComboBoxStyle.DropDown;
            cbAircraft.Width = 200;
            cbAircraft.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
            cbAircraft.AutoCompleteSource = AutoCompleteSource.ListItems;
            cbAircraft.TextChanged += (s, e) => OnInputChanged(() => _state.SetAircraft(cbAircraft.Text, _cache?.Stats));
            // pas à chaque frappe (une requête par lettre) : seulement quand le pilote quitte le champ
            cbAircraft.Leave += (s, e) => _ = RefreshIfUnknownAircraftAsync();

            tbDeparture.Width = 60; tbDeparture.CharacterCasing = CharacterCasing.Upper; tbDeparture.MaxLength = 8;
            tbArrival.Width = 60; tbArrival.CharacterCasing = CharacterCasing.Upper; tbArrival.MaxLength = 8;
            tbDeparture.TextChanged += (s, e) => OnInputChanged(() => _state.SetDeparture(tbDeparture.Text));
            tbArrival.TextChanged += (s, e) => OnInputChanged(() => _state.SetArrival(tbArrival.Text));
            // dégagement facultatif (JF, 09/12/2026) : compté depuis l'aéroport d'arrivée
            tbAlternate.Width = 60; tbAlternate.CharacterCasing = CharacterCasing.Upper; tbAlternate.MaxLength = 8;
            tbAlternate.TextChanged += (s, e) => OnInputChanged(() => _state.SetAlternate(tbAlternate.Text));
            lbAlternateInfo.AutoSize = true; lbAlternateInfo.ForeColor = FuelTheme.Muted;

            nudDistance.Maximum = 20000; nudDistance.DecimalPlaces = 0; nudDistance.Width = 80;
            nudDistance.ValueChanged += (s, e) => OnInputChanged(() => _state.SetManualDistance((double)nudDistance.Value));
            lbDistanceSource.AutoSize = true; lbDistanceSource.ForeColor = FuelTheme.Muted;

            nudReserve.Maximum = 600; nudReserve.Value = (decimal)FuelCalc.DefaultReserveMin; nudReserve.Width = 80;
            nudReserve.ValueChanged += (s, e) => OnInputChanged(() => _state.ReserveMin = (double)nudReserve.Value);

            cbUnit.DropDownStyle = ComboBoxStyle.DropDownList;
            cbUnit.Width = 200;
            foreach (var u in FuelUnits.All) cbUnit.Items.Add(new UnitItem(u.Code, u.Label));
            cbUnit.SelectedIndex = 0;
            cbUnit.SelectedIndexChanged += (s, e) => OnInputChanged(() => _state.SetUnit(((UnitItem)cbUnit.SelectedItem).Code));

            nudDensity.Minimum = 0.50M; nudDensity.Maximum = 1.20M; nudDensity.DecimalPlaces = 2;
            nudDensity.Increment = 0.01M; nudDensity.Width = 80;
            nudDensity.Value = (decimal)FuelUnits.DefaultDensityKgPerL;
            nudDensity.ValueChanged += (s, e) => OnInputChanged(() => _state.SetManualDensity((double)nudDensity.Value));
            btnResetDensity.Text = "Default";
            btnResetDensity.AutoSize = true;
            btnResetDensity.Click += (s, e) => OnInputChanged(() => _state.ResetDensity(_cache?.Stats));

            foreach (Control c in new Control[] { cbAircraft, tbDeparture, tbArrival, tbAlternate, nudDistance, nudReserve, cbUnit, nudDensity })
                FuelTheme.Input(c);
            FuelTheme.Flat(btnResetDensity);

            // départ et arrivée sur la même ligne
            var route = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0), BackColor = FuelTheme.Back };
            route.Controls.Add(tbDeparture);
            route.Controls.Add(new Label { Text = "Arrival", AutoSize = true, ForeColor = FuelTheme.Muted, Margin = new Padding(12, 6, 6, 3) });
            route.Controls.Add(tbArrival);

            AddSection(grid, "FLIGHT");
            AddRow(grid, "Aircraft type", cbAircraft);
            AddRow(grid, "Departure", route);
            AddRow(grid, "Alternate", tbAlternate, lbAlternateInfo);
            AddRow(grid, "Distance (NM)", nudDistance, lbDistanceSource);
            AddRow(grid, "Reserve (min)", nudReserve);

            AddSection(grid, "FUEL TO LOAD");
            lbTotal.Font = new Font("Segoe UI", 22F, FontStyle.Bold);
            lbTotal.ForeColor = FuelTheme.Accent;
            lbTotal.AutoSize = true;
            lbTotal.Margin = new Padding(3, 0, 3, 4);
            grid.Controls.Add(lbTotal);
            grid.SetColumnSpan(lbTotal, 3);
            var addition = BuildAddition();
            grid.Controls.Add(addition);
            grid.SetColumnSpan(addition, 3);
            // unité d'affichage sous le total (JF, 03/12), la densité avec elle (litres et gallons seulement)
            AddRow(grid, "Unit", cbUnit);
            lbDensityCaption = AddRow(grid, "Density (kg/L)", nudDensity, btnResetDensity);
            AddRow(grid, "Estimated cost", lbCost);
            var lbReferenceCaption = AddRow(grid, "Based on", lbReference);
            // phrase longue : sur les deux colonnes de droite (sans élargir celle des champs), retour à la ligne au besoin
            var filler = grid.Controls[grid.Controls.Count - 1]; // cellule vide ajoutée par AddRow
            grid.Controls.Remove(filler);
            filler.Dispose();
            grid.SetColumnSpan(lbReference, 2);
            lbReference.MaximumSize = new Size(380, 0);
            // sur deux lignes, le libellé reste en face de la première
            lbReferenceCaption.Anchor = lbReference.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            lbReference.Margin = new Padding(3, 5, 3, 3);
            AddRow(grid, "Fuel on board", lbOnBoard);
            AddRow(grid, "Margin", lbMargin);

            lbMessage.AutoSize = true; lbMessage.MaximumSize = new Size(440, 0); lbMessage.ForeColor = FuelTheme.Warning;
            lbMessage.Margin = new Padding(3, 4, 3, 3);
            // vide, le message ne prend pas de hauteur (page de l'onglet : environ 787 px utiles) ;
            // masqué seulement après avoir reçu sa cellule (plus bas), sinon il s'affiche n'importe où
            lbMessage.TextChanged += (s, e) => lbMessage.Visible = lbMessage.Text.Length > 0;
            grid.Controls.Add(lbMessage);
            grid.SetColumnSpan(lbMessage, 3);

            AddSection(grid, "DATA");
            // la méthode en une phrase (JF, 03/12) ; mêmes moyennes que api_fuel_stats.php (le total affiché
            // arrondit chaque ligne de l'addition au supérieur depuis le 17/12/2026 : au plus +2 sur l'ancien total)
            lbMethod.Text = "Method: trip = distance × average burn per NM, alternate = distance from arrival to alternate × the same burn, "
                          + "reserve = average burn per hour × reserve time. Averages from Skywings flights, outliers excluded.";
            lbMethod.AutoSize = true; lbMethod.MaximumSize = new Size(440, 0); lbMethod.ForeColor = FuelTheme.Muted;
            lbMethod.Margin = new Padding(3, 0, 3, 6);
            grid.Controls.Add(lbMethod);
            grid.SetColumnSpan(lbMethod, 3);
            lbDataStatus.AutoSize = true; lbDataStatus.MaximumSize = new Size(320, 0); lbDataStatus.ForeColor = FuelTheme.Muted;
            lbDataStatus.Anchor = AnchorStyles.Left;
            btnUpdate.Text = "Update data";
            btnUpdate.AutoSize = true;
            btnUpdate.Anchor = AnchorStyles.Left;
            btnUpdate.Click += BtnUpdate_Click;
            FuelTheme.Flat(btnUpdate);
            grid.Controls.Add(lbDataStatus);
            grid.SetColumnSpan(lbDataStatus, 2);
            grid.Controls.Add(btnUpdate);

            Controls.Add(grid);
            ResumeLayout(true);
            // chaque contrôle garde sa cellule : sinon une ligne masquée puis réaffichée (densité)
            // se range dans le désordre (« Default » à gauche, libellé à droite, vu le 17/12/2026)
            foreach (Control c in grid.Controls)
                grid.SetCellPosition(c, grid.GetPositionFromControl(c));
            lbMessage.Visible = lbMessage.Text.Length > 0;
            ShowResult(_state.Compute(null));
            lbDataStatus.Text = "Fuel data not loaded yet.";
            SyncComputedFields();
        }

        private Label lbDensityCaption;

        /// <summary>
        /// Addition posée sous le total : Trip, + Alternate (masquée sans dégagement), + Reserve,
        /// un trait, puis = Total. Petite police, valeurs alignées à droite, formule à côté.
        /// </summary>
        private TableLayoutPanel BuildAddition()
        {
            var small = new Font("Segoe UI", 8.25F);
            var t = new TableLayoutPanel
            {
                ColumnCount = 3,
                AutoSize = true,
                Margin = new Padding(6, 0, 3, 10),
                Padding = new Padding(0),
                BackColor = FuelTheme.Back,
            };
            for (int i = 0; i < 3; i++) t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            int row = 0;

            // cellule imposée : sans elle, la ligne Alternate masquée puis réaffichée se range dans le désordre
            void Line(Label caption, Label value, Label formula)
            {
                foreach (var l in new[] { caption, value, formula })
                {
                    l.AutoSize = true;
                    l.Font = small;
                    l.ForeColor = FuelTheme.Muted;
                    l.Margin = new Padding(0, 2, 8, 2);
                    l.Anchor = AnchorStyles.Left;
                }
                value.ForeColor = FuelTheme.Text;
                value.Anchor = AnchorStyles.Right;
                t.Controls.Add(caption, 0, row);
                t.Controls.Add(value, 1, row);
                t.Controls.Add(formula, 2, row);
                row++;
            }

            Line(new Label { Text = "Trip" }, lbTrip, lbTripFormula);
            lbAlternateCaption.Text = "+ Alternate";
            Line(lbAlternateCaption, lbAlternate, lbAlternateFormula);
            Line(new Label { Text = "+ Reserve" }, lbReserve, lbReserveFormula);
            var rule = new Label { AutoSize = false, Height = 1, BackColor = FuelTheme.Line, Margin = new Padding(0, 3, 0, 1), Anchor = AnchorStyles.Left | AnchorStyles.Right };
            t.Controls.Add(rule, 0, row++);
            t.SetColumnSpan(rule, 3);
            Line(new Label { Text = "= Total" }, lbSum, new Label());
            return t;
        }

        /// <summary>Ajoute une ligne libellé / champ / complément ; renvoie le libellé.</summary>
        private static Label AddRow(TableLayoutPanel grid, string caption, Control input, Control extra = null)
        {
            var lb = new Label { Text = caption, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 5, 14, 3), ForeColor = FuelTheme.Muted };
            input.Anchor = AnchorStyles.Left;
            // lignes aérées (option C, JF 16/12/2026) : 6 px au-dessus et au-dessous du champ
            input.Margin = input is FlowLayoutPanel ? new Padding(0, 3, 0, 3) : new Padding(3, 6, 3, 6);
            grid.Controls.Add(lb);
            grid.Controls.Add(input);
            if (extra != null)
            {
                extra.Anchor = AnchorStyles.Left;
                grid.Controls.Add(extra);
            }
            else
            {
                grid.Controls.Add(new Label { AutoSize = true });
            }
            if (input is Label l)
            {
                l.AutoSize = true;
                l.ForeColor = FuelTheme.Text;
            }
            return lb;
        }

        /// <summary>Titre de section, avec un filet.</summary>
        private static void AddSection(TableLayoutPanel grid, string title)
        {
            var lb = new Label
            {
                Text = title,
                AutoSize = true,
                ForeColor = FuelTheme.Section,
                Font = new Font("Segoe UI", 8.25F, FontStyle.Bold),
                Margin = new Padding(3, grid.Controls.Count == 0 ? 2 : 12, 3, 0),
            };
            grid.Controls.Add(lb);
            grid.SetColumnSpan(lb, 3);
            var line = new Label { BackColor = FuelTheme.Line, Height = 1, Width = 440, AutoSize = false, Margin = new Padding(3, 2, 3, 6) };
            grid.Controls.Add(line);
            grid.SetColumnSpan(line, 3);
        }

        /// <summary>Ligne « Based on » (texte voulu par JF, 03/12). En repli, pas de « aucun vol sur ce type » :
        /// le repli sert aussi quand aucun type n'est choisi ou quand sa conso est écartée.</summary>
        internal static string ReferenceText(ConsoChoice c)
        {
            string flights = c.NbVols + (c.NbVols == 1 ? " flight" : " flights");
            return c.GlobalFallback
                ? "average of all " + c.NbVols + " fleet " + (c.NbVols == 1 ? "flight" : "flights") + ", from Skywings database"
                : "average of " + flights + " with this type, from Skywings database";
        }

        private sealed class UnitItem
        {
            public string Code { get; }
            private readonly string _label;
            public UnitItem(string code, string label) { Code = code; _label = label; }
            public override string ToString() => _label;
        }

        // ------------------------------------------------------------------ logique
        private void OnInputChanged(Action change)
        {
            if (_updatingUi) return;
            try
            {
                change();
            }
            catch (ArgumentException)
            {
                // valeur refusée (ex. densité) : on garde l'état précédent
            }
            SyncComputedFields();
            Recompute();
        }

        /// <summary>Recopie dans les champs ce que l'état a calculé (distance, densité par défaut).</summary>
        private void SyncComputedFields()
        {
            _updatingUi = true;
            try
            {
                decimal dist = (decimal)Math.Round(Math.Min(_state.DistanceNm, (double)nudDistance.Maximum));
                if (nudDistance.Value != dist) nudDistance.Value = dist;
                lbDistanceSource.Text = _state.DistanceIsComputed ? "computed" : "";
                lbAlternateInfo.Text = AlternateInfoText(_state);
                decimal dens = Math.Min(nudDensity.Maximum, Math.Max(nudDensity.Minimum, (decimal)Math.Round(_state.Density, 2)));
                if (nudDensity.Value != dens) nudDensity.Value = dens;
                bool needsDensity = FuelUnits.NeedsDensity(_state.Unit);
                nudDensity.Enabled = needsDensity;
                btnResetDensity.Enabled = needsDensity && _state.DensityIsManual;
                // densité affichée seulement pour les litres et les gallons
                nudDensity.Visible = btnResetDensity.Visible = needsDensity;
                if (lbDensityCaption != null) lbDensityCaption.Visible = needsDensity;
            }
            finally
            {
                _updatingUi = false;
            }
        }

        private double? FuelOnBoardKg()
        {
            try
            {
                if (_data == null || !_data.isConnectedToSim) return null;
                return _data.GetFuelWeight();
            }
            catch
            {
                return null;
            }
        }

        private void Recompute()
        {
            ShowResult(_state.Compute(_cache?.Stats, FuelOnBoardKg()));
            if (_downloading && _cache?.Stats == null) lbMessage.Text = DownloadingText;
        }

        private void ShowResult(PlanDisplay r)
        {
            lbMessage.Text = r.Message;
            if (!r.Ok)
            {
                lbTrip.Text = lbReserve.Text = lbSum.Text = lbTotal.Text = lbCost.Text = lbReference.Text = lbOnBoard.Text = lbMargin.Text = "-";
                lbTripFormula.Text = lbAlternateFormula.Text = lbReserveFormula.Text = "";
                lbAlternateCaption.Visible = lbAlternate.Visible = lbAlternateFormula.Visible = false;
                return;
            }
            string unit = FuelUnits.Suffix(r.Unit);
            string sfx = " " + unit;
            string perNm = " NM × " + Fmt(r.ConsoPerNm, "0.00") + " " + unit + "/NM";
            lbTrip.Text = Int(r.TripShown) + sfx;
            lbTripFormula.Text = Fmt(r.Kg.DistanceNm, "0") + perNm;
            bool withAlternate = _state.AlternateStatus == AlternateStatus.Computed;
            lbAlternateCaption.Visible = lbAlternate.Visible = lbAlternateFormula.Visible = withAlternate;
            lbAlternate.Text = Int(r.AlternateShown) + sfx;
            lbAlternateFormula.Text = withAlternate ? Fmt(r.AlternateNm, "0") + perNm : "";
            lbReserve.Text = Int(r.ReserveShown) + sfx;
            lbReserveFormula.Text = r.ConsoPerH.HasValue
                ? Fmt(r.Kg.ReserveMin, "0") + " min × " + Fmt(r.ConsoPerH.Value, "0") + " " + unit + "/h"
                : "no hourly burn";
            lbSum.Text = lbTotal.Text = Int(r.TotalShown) + sfx;
            lbCost.Text = r.Cost.HasValue ? Fmt(r.Cost.Value) : "-";
            lbReference.Text = ReferenceText(r.Choice);
            lbOnBoard.Text = r.OnBoard.HasValue ? Fmt(r.OnBoard.Value, "0.0") + sfx : "-";
            if (r.Margin.HasValue)
            {
                lbMargin.Text = (r.Margin.Value >= 0 ? "+" : "") + Fmt(r.Margin.Value, "0.0") + sfx;
                lbMargin.ForeColor = r.Margin.Value >= 0 ? FuelTheme.Good : FuelTheme.Bad;
            }
            else
            {
                lbMargin.Text = "-";
                lbMargin.ForeColor = FuelTheme.Text;
            }
        }

        private static string Fmt(double v, string format = "0.##") => v.ToString(format, CultureInfo.InvariantCulture);
        private static string Int(int v) => v.ToString(CultureInfo.InvariantCulture);

        /// <summary>À droite du champ Alternate : distance depuis l'arrivée, ou « not counted » (le message dit pourquoi).</summary>
        internal static string AlternateInfoText(FuelPlannerState st)
        {
            switch (st.AlternateStatus)
            {
                case AlternateStatus.Computed: return Fmt(st.AlternateNm, "0") + " NM from " + st.Arrival;
                case AlternateStatus.None: return "";
                default: return "not counted";
            }
        }

        private (double Lat, double Lon)? LookupAirport(string icao)
        {
            var list = _data?.aeroports;
            if (list == null) return null;
            var a = list.ToArray().FirstOrDefault(x => x != null && string.Equals(x.ident, icao, StringComparison.OrdinalIgnoreCase));
            if (a == null) return null;
            return (a.latitude_deg, a.longitude_deg);
        }

        // ------------------------------------------------------------------ données du site
        private FuelStatsCache Cache
        {
            get
            {
                if (_cache == null)
                {
                    _cache = new FuelStatsCache(FuelStatsCache.DefaultFolder(), _data?.SiteBaseUrl);
                }
                return _cache;
            }
        }

        /// <summary>Ouverture de l'onglet : seul moment où l'on peut interroger le site (au plus une fois par jour).</summary>
        private async void FuelPlannerCtrl_VisibleChanged(object sender, EventArgs e)
        {
            if (!Visible || _data == null) return;
            await OpenTabAsync();
        }

        private async Task OpenTabAsync()
        {
            try
            {
                Task<bool> t = Cache.EnsureFreshAsync();
                OnStatsChanged(); // données du fichier local tout de suite
                if (!t.IsCompleted) ShowDownloading();
                btnUpdate.Enabled = false;
                await t;
            }
            catch (Exception ex)
            {
                Logger.WriteLine("FuelPlanner: " + ex.Message);
            }
            finally
            {
                _downloading = false;
                btnUpdate.Enabled = true;
            }
            OnStatsChanged();
            await RefreshIfUnknownAircraftAsync();
        }

        private async void BtnUpdate_Click(object sender, EventArgs e)
        {
            bool done = false;
            btnUpdate.Enabled = false;
            try
            {
                Task<bool> t = Cache.RefreshManualAsync();
                if (!t.IsCompleted) ShowDownloading();
                done = await t;
            }
            catch (Exception ex)
            {
                Logger.WriteLine("FuelPlanner: " + ex.Message);
            }
            finally
            {
                _downloading = false;
                btnUpdate.Enabled = true;
            }
            OnStatsChanged();
            // après OnStatsChanged, qui réécrit le message du calcul
            if (!done && _cache?.LastError == null) lbMessage.Text = "Data was updated less than a minute ago.";
        }

        /// <summary>Le site met du temps à répondre : on le dit, plutôt qu'un « No fuel data » qui fait croire à une panne.</summary>
        private void ShowDownloading()
        {
            _downloading = true;
            lbDataStatus.Text = DownloadingText;
            if (_cache?.Stats == null) lbMessage.Text = DownloadingText;
        }

        private const string DownloadingText = "Downloading fuel data from the site...";
        /// <summary>Vrai pendant un téléchargement : une saisie ne remet pas « No fuel data ».</summary>
        private bool _downloading;

        private async Task RefreshIfUnknownAircraftAsync()
        {
            if (_cache?.Stats == null || !_state.AircraftIsUnknown(_cache.Stats)) return;
            try
            {
                if (await _cache.RefreshForUnknownLabelAsync(_state.Aircraft)) OnStatsChanged();
            }
            catch (Exception ex)
            {
                Logger.WriteLine("FuelPlanner: " + ex.Message);
            }
        }

        private void OnStatsChanged()
        {
            try
            {
                ApplyStats();
            }
            catch (Exception ex)
            {
                // appelé depuis des async void : une exception ici fermerait SimAddon
                Logger.WriteLine("FuelPlanner: " + ex.Message);
            }
        }

        private void ApplyStats()
        {
            var stats = _cache?.Stats;
            _updatingUi = true;
            try
            {
                string typed = cbAircraft.Text;
                cbAircraft.BeginUpdate();
                cbAircraft.Items.Clear();
                if (stats != null)
                {
                    foreach (var ft in stats.FleetTypes.OrderBy(f => f.Label, StringComparer.OrdinalIgnoreCase))
                        cbAircraft.Items.Add(ft.Label);
                }
                cbAircraft.EndUpdate();
                cbAircraft.Text = typed;
            }
            finally
            {
                _updatingUi = false;
            }
            _state.RefreshDefaultDensity(stats);
            SyncComputedFields();
            lbDataStatus.Text = _downloading ? DownloadingText : DataStatusText();
            Recompute();
        }

        private string DataStatusText()
        {
            if (_cache == null) return "Fuel data not loaded yet.";
            string s;
            if (_cache.Stats == null || _cache.DownloadedAtUtc == null)
                s = "No fuel data.";
            else
                s = "Fuel data of " + _cache.DownloadedAtUtc.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)
                    + (_cache.IsStale ? " (old copy)" : "");
            if (!string.IsNullOrEmpty(_cache.LastError)) s += " Last update failed: " + _cache.LastError;
            return s;
        }

        // ------------------------------------------------------------------ ISimAddonPluginCtrl
        public event ISimAddonPluginCtrl.UpdateStatusHandler OnStatusUpdate;
        public event ISimAddonPluginCtrl.OnTalkHandler OnTalk;
        public event ISimAddonPluginCtrl.OnSimEventHandler OnSimEvent;
        public event ISimAddonPluginCtrl.OnShowMsgboxHandler OnShowMsgbox;
        public event ISimAddonPluginCtrl.OnShowDialogHandler OnShowDialog;

        public string getName() => "Fuel";

        public void init(ref simData _data)
        {
            this._data = _data;
        }

        public TabPage registerPage()
        {
            var page = new TabPage { Text = getName() };
            page.Controls.Add(this);
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Dock = DockStyle.Fill;
            page.Visible = true;
            return page;
        }

        public void SetExecutionFolder(string path) { }

        public void SetWindowMode(WindowMode mode) { }

        /// <summary>Met à jour « à bord » et la marge pendant que l'onglet est affiché (toutes les 2 s au plus).</summary>
        public void updateSituation(situation data)
        {
            if (!Visible || !IsHandleCreated) return;
            if ((DateTime.UtcNow - _lastSituationRefresh).TotalSeconds < 2) return;
            _lastSituationRefresh = DateTime.UtcNow;
            if (InvokeRequired) BeginInvoke(new Action(Recompute));
            else Recompute();
        }

        public void FormClosing(object sender, FormClosingEventArgs e) { }

        public string getFlightReport(REPORTFORMAT format) => string.Empty;

        /// <summary>Pré-remplissage par les autres onglets : avion choisi, départ, destination.</summary>
        public void ManageSimEvent(object sender, SimEventArg eventArg)
        {
            if (eventArg == null) return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => ManageSimEvent(sender, eventArg)));
                return;
            }
            switch (eventArg.reason)
            {
                case SimEventArg.EventType.SETAIRCRAFT:
                    cbAircraft.Text = IsUnknownLabel(eventArg.value) ? "" : FuelStats.Normalize(eventArg.value);
                    // onglet caché : on n'interroge pas le site (JF : seulement à l'ouverture de l'onglet)
                    if (Visible) _ = RefreshIfUnknownAircraftAsync();
                    break;
                case SimEventArg.EventType.SETDEPARTURE:
                    // nouveau vol (JF, 18/12/2026) : un autre départ vide le dégagement, sinon l'ancien serait
                    // recalculé depuis la nouvelle arrivée et compté sans rien dire. Le même départ renvoyé
                    // (début de vol du Flight Recorder) garde le dégagement saisi.
                    string departure = (eventArg.value ?? "").Trim();
                    if (!departure.Equals(_state.Departure, StringComparison.OrdinalIgnoreCase))
                        tbAlternate.Text = "";
                    tbDeparture.Text = departure;
                    break;
                case SimEventArg.EventType.SETDESTINATION:
                    tbArrival.Text = (eventArg.value ?? "").Trim();
                    break;
            }
        }

        private static bool IsUnknownLabel(string v) =>
            string.IsNullOrWhiteSpace(v) || v.Trim().Equals("unknown", StringComparison.OrdinalIgnoreCase);

        /// <summary>État de l'onglet (lecture, pour les tests).</summary>
        public FuelPlannerState State => _state;
        /// <summary>Copie locale des données du site (null tant que l'onglet n'a pas été ouvert).</summary>
        public FuelStatsCache CurrentCache => _cache;
        /// <summary>Pour les tests : impose la copie locale (dossier et téléchargement factices).</summary>
        public void SetCacheForTests(FuelStatsCache cache) { _cache = cache; }
        /// <summary>Pour les tests : simule l'ouverture de l'onglet.</summary>
        public Task SimulateTabOpenedForTests() => OpenTabAsync();
    }
}
