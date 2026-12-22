// Onglet Fuel : aéroport de dégagement (JF, 09/12/2026 ; présentation C aérée choisie le 16/12/2026,
// choix validés le 17/12/2026 : dégagement inconnu ou arrivée inconnue = pas compté avec un message,
// lignes de l'addition arrondies au supérieur et total = leur somme, formules dans l'unité choisie).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FuelPlannerPlugin;
using SimAddonPlugin;

static class FuelDegagementTests
{
    static Action<bool, string> Check;

    static bool Near(double a, double b, double eps = 1e-6) => Math.Abs(a - b) <= eps;

    static bool Throws<T>(Action a) where T : Exception
    {
        try { a(); return false; }
        catch (T) { return true; }
        catch { return false; }
    }

    static readonly Dictionary<string, (double, double)> Airports = new Dictionary<string, (double, double)>(StringComparer.OrdinalIgnoreCase)
    {
        ["LFPG"] = (49.0097, 2.5479),
        ["LFOB"] = (49.4544, 2.1128),
        ["LFBO"] = (43.6293, 1.3638),
        ["LFML"] = (43.4393, 5.2214),
    };

    static (double Lat, double Lon)? Lookup(string icao) => Airports.TryGetValue(icao, out var p) ? p : null;

    static double Nm(string a, string b)
    {
        var (la, lo) = Airports[a];
        var (lb, lob) = Airports[b];
        return FuelCalc.HaversineNm(la, lo, lb, lob);
    }

    public static void Run(Action<bool, string> check)
    {
        Check = check;
        CalcTests();
        StateTests();
        AdditionTests();
        RunSta(UiBody, "section 45 (interface) sans exception");
    }

    // ---------------------------------------------------------------- calcul
    static void CalcTests()
    {
        Console.WriteLine("== 45. Fuel : aéroport de dégagement ==");
        // exemple de l'aperçu du 16/12 : 350 NM, dégagement 40 NM, 4,10 kg/NM, 2300 kg/h, 30 min
        var r = FuelCalc.FuelNeeded(350, 4.10, 2300, 30, 40);
        Check(Near(r.AlternateNm, 40) && Near(r.AlternateKg, 164.0) && Near(r.TripKg, 1435.0) && Near(r.ReserveKg, 1150.0) && Near(r.TotalKg, 2749.0) && r.TotalKgCeil == 2749,
              "45a calcul : 1435 + 164 (40 NM x 4,10) + 1150 = 2749 kg (obtenu " + r.AlternateKg + ", " + r.TotalKg + ")");
        Check(Near(r.TripKgExact, 1435.0, 1e-9) && Near(r.AlternateKgExact, 164.0, 1e-9) && Near(r.ReserveKgExact, 1150.0, 1e-9),
              "45a valeurs non arrondies exposées (trajet, dégagement, réserve)");
        var sans = FuelCalc.FuelNeeded(350, 4.10, 2300, 30);
        Check(sans.AlternateKg == 0 && sans.AlternateNm == 0 && Near(sans.TotalKg, 2585.0) && sans.TotalKgCeil == 2585,
              "45b sans dégagement : calcul d'avant (2585 kg)");
        Check(Throws<ArgumentException>(() => FuelCalc.FuelNeeded(350, 4.10, 2300, 30, -1))
              && Throws<ArgumentException>(() => FuelCalc.FuelNeeded(350, 4.10, 2300, 30, double.NaN))
              && Throws<ArgumentException>(() => FuelCalc.FuelNeeded(350, 4.10, 2300, 30, double.PositiveInfinity)),
              "45c distance de dégagement négative ou invalide refusée");
        var sansHoraire = FuelCalc.FuelNeeded(100, 2.0, null, 30, 10);
        Check(Near(sansHoraire.AlternateKg, 20.0) && sansHoraire.ReserveKg == 0 && Near(sansHoraire.TotalKg, 220.0),
              "45c sans conso horaire : dégagement compté, réserve nulle");
    }

    // ---------------------------------------------------------------- état de l'onglet
    static void StateTests()
    {
        var stats = FuelStats.Parse(FuelPlannerTests.SampleJson);
        var s = new FuelPlannerState { AirportLookup = Lookup };
        s.SetAircraft("A320neo", stats);
        s.SetDeparture("LFBO");
        s.SetArrival("LFPG");
        var avant = s.Compute(stats);
        s.SetAlternate(" lfob ");
        double nm = Nm("LFPG", "LFOB");
        Check(s.Alternate == "LFOB" && s.AlternateStatus == AlternateStatus.Computed && Near(s.AlternateNm, nm, 1e-9),
              "45d dégagement LFOB : distance depuis l'arrivée LFPG (" + s.AlternateNm + " NM, attendu " + nm + ")");
        var r = s.Compute(stats);
        Check(r.Ok && Near(r.AlternateNm, nm, 1e-9) && Near(r.Kg.AlternateKg, FuelCalc.PyRound(nm * 4.9868, 1))
              && Near(r.Kg.TotalKg, FuelCalc.PyRound(s.DistanceNm * 4.9868 + nm * 4.9868 + 0.5 * 2250, 1)),
              "45d dégagement compté dans le total (" + r.Kg.TotalKg + " kg, sans : " + avant.Kg.TotalKg + ")");
        Check(r.Message == "", "45d dégagement compté : aucun message (« " + r.Message + " »)");
        Check(r.Cost.HasValue && avant.Cost.HasValue && r.Cost > avant.Cost && r.Cost == FuelCalc.PyRound(r.Kg.TotalKg * stats.PrixKg.Value, 2),
              "45d coût estimé : dégagement compris (" + avant.Cost + " -> " + r.Cost + ")");

        s.SetArrival("LFML");
        Check(s.AlternateStatus == AlternateStatus.Computed && Near(s.AlternateNm, Nm("LFML", "LFOB"), 1e-9),
              "45e arrivée changée : distance du dégagement recalculée depuis la nouvelle arrivée");

        s.SetAlternate("ZZZZ");
        var inconnu = s.Compute(stats);
        Check(s.AlternateStatus == AlternateStatus.UnknownAlternate && s.AlternateNm == 0 && inconnu.Ok && inconnu.AlternateShown == 0
              && inconnu.Message.Contains("ZZZZ") && inconnu.Message.Contains("not counted"),
              "45f dégagement inconnu : pas compté, message (« " + inconnu.Message + " »)");
        s.SetAlternate("");
        var vide = s.Compute(stats);
        Check(s.AlternateStatus == AlternateStatus.None && vide.Message == "" && vide.TotalShown == inconnu.TotalShown && vide.AlternateShown == 0,
              "45f dégagement effacé : plus de message, même total que sans dégagement");

        // dégagement identique à l'arrivée (non testé selon le testeur, 17/12) : 0 NM, rien ajouté, pas d'erreur
        var same = new FuelPlannerState { AirportLookup = Lookup };
        same.SetAircraft("A320neo", stats);
        same.SetArrival("LFPG");
        same.SetManualDistance(300);
        var sansAlt = same.Compute(stats);
        same.SetAlternate("LFPG");
        var rs = same.Compute(stats);
        Check(same.AlternateStatus == AlternateStatus.Computed && same.AlternateNm == 0 && rs.Ok && rs.AlternateShown == 0 && rs.TotalShown == sansAlt.TotalShown && rs.Message == "",
              "45f2 dégagement = arrivée : 0 NM, total inchangé, pas de message");

        // arrivée inconnue (distance saisie à la main) : on ne sait pas d'où part le dégagement
        var m = new FuelPlannerState { AirportLookup = Lookup };
        m.SetAircraft("A320neo", stats);
        m.SetManualDistance(300);
        m.SetAlternate("LFOB");
        var rm = m.Compute(stats);
        Check(m.AlternateStatus == AlternateStatus.UnknownArrival && rm.Ok && rm.AlternateShown == 0
              && rm.Message.Contains("not counted") && rm.Message.Contains("arrival", StringComparison.OrdinalIgnoreCase),
              "45g arrivée vide, distance à la main : dégagement pas compté, message (« " + rm.Message + " »)");
        m.SetArrival("XXXX");
        Check(m.AlternateStatus == AlternateStatus.UnknownArrival && m.DistanceNm == 300, "45g arrivée inconnue : dégagement pas compté, distance saisie conservée");
        // dégagement saisi avant l'arrivée : compté dès que l'arrivée est connue
        m.SetArrival("LFPG");
        Check(m.AlternateStatus == AlternateStatus.Computed && Near(m.AlternateNm, Nm("LFPG", "LFOB"), 1e-9),
              "45g dégagement saisi avant l'arrivée : compté dès que l'arrivée est connue");

        // pas de base d'aéroports (liste pas encore chargée) : rien de compté, pas d'exception
        var n = new FuelPlannerState();
        n.SetArrival("LFPG");
        n.SetAlternate("LFOB");
        Check(n.AlternateStatus == AlternateStatus.UnknownArrival && n.AlternateNm == 0, "45g sans base d'aéroports : dégagement pas compté, pas d'exception");
        var t = new FuelPlannerState { AirportLookup = _ => throw new InvalidOperationException("liste modifiée") };
        t.SetArrival("LFPG");
        t.SetAlternate("LFOB");
        Check(t.AlternateStatus == AlternateStatus.UnknownArrival, "45g recherche d'aéroport en erreur : pas compté, pas d'exception");
    }

    // ---------------------------------------------------------------- addition affichée (choix B et C)
    static void AdditionTests()
    {
        var stats = FuelStats.Parse(FuelPlannerTests.SampleJson);
        // cas du test historique : 23,6 + 14,9 = 38,5 -> 24 + 15 = 39
        var c = new FuelPlannerState();
        c.SetAircraft("Cessna 172 SP", stats);
        c.SetManualDistance(123.4);
        var rc = c.Compute(stats, 50);
        Check(rc.TripShown == 24 && rc.ReserveShown == 15 && rc.AlternateShown == 0 && rc.TotalShown == 39 && Near(rc.Margin.Value, 11.0, 1e-9),
              "45h addition : 24 + 15 = 39 kg, marge sur le total affiché (+11)");

        int cas = 0, faux = 0;
        string ex = "";
        var units = new[] { FuelUnits.Kg, FuelUnits.Lbs, FuelUnits.Liters, FuelUnits.GalUs, FuelUnits.GalImp };
        foreach (var label in new[] { "Cessna 172 SP", "PA-28 Warrior", "DC-3", "A320neo", "Planeur ASK21" })
            foreach (var dist in new[] { 1.0, 12.34, 87.6, 123.4, 350.0, 412.0, 2633.0 })
                foreach (var res in new[] { 0.0, 30.0, 45.0 })
                    foreach (var alt in new[] { "", "LFOB", "LFML" })
                        foreach (var unit in units)
                        {
                            var s = new FuelPlannerState { AirportLookup = Lookup };
                            s.SetAircraft(label, stats);
                            s.SetArrival("LFPG");
                            s.SetManualDistance(dist);
                            s.ReserveMin = res;
                            s.SetAlternate(alt);
                            s.SetUnit(unit);
                            var r = s.Compute(stats, 1000);
                            cas++;
                            double Conv(double v) => FuelUnits.ConvertFromKg(v, unit, s.Density);
                            double exact = Conv(r.Kg.TripKgExact + r.Kg.AlternateKgExact + r.Kg.ReserveKgExact);
                            bool ok = r.Ok
                                && r.TripShown + r.AlternateShown + r.ReserveShown == r.TotalShown
                                && r.TripShown >= Conv(r.Kg.TripKgExact) - 1e-6 && r.TripShown < Conv(r.Kg.TripKgExact) + 1
                                && r.AlternateShown >= Conv(r.Kg.AlternateKgExact) - 1e-6 && (alt == "" ? r.AlternateShown == 0 : r.AlternateShown > 0)
                                && r.ReserveShown >= Conv(r.Kg.ReserveKgExact) - 1e-6
                                && r.TotalShown >= Math.Ceiling(exact - 1e-6) && r.TotalShown <= Math.Ceiling(exact) + 2
                                && Near(r.Margin.Value, FuelCalc.PyRound(Conv(1000) - r.TotalShown, 1), 1e-9);
                            if (!ok) { faux++; if (ex.Length < 300) ex += " " + label + "/" + dist + "/" + res + "/" + alt + "/" + unit + " -> " + r.TripShown + "+" + r.AlternateShown + "+" + r.ReserveShown + "=" + r.TotalShown + " (exact " + exact + ");"; }
                        }
        Check(faux == 0, "45h " + cas + " cas : l'addition tombe juste, chaque ligne ≥ son besoin, total ≥ besoin réel et au plus +2, marge sur le total affiché" + (faux > 0 ? " — " + faux + " faux :" + ex : ""));

        // formules dans l'unité choisie
        var a = new FuelPlannerState();
        a.SetAircraft("A320neo", stats);
        a.SetManualDistance(350);
        var kg = a.Compute(stats);
        Check(Near(kg.ConsoPerNm, 4.9868) && Near(kg.ConsoPerH.Value, 2250), "45i formules en kg : 4,9868 kg/NM, 2250 kg/h");
        a.SetUnit(FuelUnits.Liters);
        var l = a.Compute(stats);
        Check(Near(l.ConsoPerNm, 4.9868 / 0.80, 1e-9) && Near(l.ConsoPerH.Value, 2250 / 0.80, 1e-9), "45i formules en litres : conso convertie (L/NM, L/h)");
        a.SetUnit(FuelUnits.Lbs);
        var lb = a.Compute(stats);
        Check(Near(lb.ConsoPerNm, 4.9868 * FuelUnits.LbsPerKg, 1e-9), "45i formules en livres : conso convertie (lbs/NM)");
    }

    // ---------------------------------------------------------------- onglet réel
    static WindowsFormsSynchronizationContext _ctx;

    static void RunSta(Action body, string label)
    {
        Exception error = null;
        bool before = Control.CheckForIllegalCrossThreadCalls;
        var th = new Thread(() =>
        {
            try
            {
                DiagFenetres.SurveillerFil();
                _ctx = new WindowsFormsSynchronizationContext();
                SynchronizationContext.SetSynchronizationContext(_ctx);
                Control.CheckForIllegalCrossThreadCalls = true;
                body();
            }
            catch (Exception ex) { error = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Control.CheckForIllegalCrossThreadCalls = before;
        Check(error == null, label + (error != null ? " : " + error : ""));
    }

    static void Pump(int ms = 200)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            Application.DoEvents();
            if (!(SynchronizationContext.Current is WindowsFormsSynchronizationContext)) SynchronizationContext.SetSynchronizationContext(_ctx);
            Thread.Sleep(5);
        }
    }

    static T Field<T>(object o, string name)
    {
        var f = o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
        if (f == null) throw new MissingFieldException("FuelPlannerCtrl." + name);
        return (T)f.GetValue(o);
    }

    static double ContrastOf(Color a, Color b)
    {
        static double Ch(int v) { double c = v / 255.0; return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
        double La = 0.2126 * Ch(a.R) + 0.7152 * Ch(a.G) + 0.0722 * Ch(a.B);
        double Lb = 0.2126 * Ch(b.R) + 0.7152 * Ch(b.G) + 0.0722 * Ch(b.B);
        return (Math.Max(La, Lb) + 0.05) / (Math.Min(La, Lb) + 0.05);
    }

    static IEnumerable<Control> All(Control root)
    {
        foreach (Control c in root.Controls)
        {
            yield return c;
            foreach (var d in All(c)) yield return d;
        }
    }

    static void UiBody()
    {
        string dir = Path.Combine(Path.GetTempPath(), "simaddon-fuel-ui45-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        DateTime now = new DateTime(2026, 12, 17, 18, 0, 0, DateTimeKind.Utc);
        // copie locale fraîche : aucune requête au site
        File.WriteAllText(Path.Combine(dir, FuelStatsCache.FileName),
            "{\"source_url\":\"https://skywings.ovh/api/api_fuel_stats.php\",\"downloaded_at_utc\":\"" + now.AddHours(-1).ToString("o") + "\",\"payload\":" + FuelTesteurTests.PhpPayload + "}");
        Func<string, CancellationToken, Task<string>> site = (u, ct) => Task.FromResult(FuelTesteurTests.PhpPayload);
        Form form = null;
        try
        {
            form = new Form
            {
                ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
                Location = new Point(-3000, -3000), Size = new Size(600, 700),
                ForeColor = Color.White, BackColor = Color.FromArgb(37, 37, 38),
            };
            var tabs = new TabControl { Dock = DockStyle.Fill };
            form.Controls.Add(tabs);
            tabs.TabPages.Add(new TabPage { Text = "Recorder" });
            var ctrl = new FuelPlannerCtrl();
            ctrl.State.AirportLookup = Lookup;
            ctrl.SetCacheForTests(new FuelStatsCache(dir, "https://skywings.ovh/", site, () => now));
            TabPage fuelPage = ctrl.registerPage();
            tabs.TabPages.Add(fuelPage);
            form.Show();
            Pump(50);
            var data = (SimDataManager.simData)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SimDataManager.simData));
            ctrl.init(ref data);
            tabs.SelectedTab = fuelPage;
            Pump();

            var tbDeparture = Field<TextBox>(ctrl, "tbDeparture");
            var tbArrival = Field<TextBox>(ctrl, "tbArrival");
            var tbAlternate = Field<TextBox>(ctrl, "tbAlternate");
            var lbAlternateInfo = Field<Label>(ctrl, "lbAlternateInfo");
            var nudDistance = Field<NumericUpDown>(ctrl, "nudDistance");
            var lbTotal = Field<Label>(ctrl, "lbTotal");
            var lbTrip = Field<Label>(ctrl, "lbTrip");
            var lbTripFormula = Field<Label>(ctrl, "lbTripFormula");
            var lbAlternate = Field<Label>(ctrl, "lbAlternate");
            var lbAlternateCaption = Field<Label>(ctrl, "lbAlternateCaption");
            var lbAlternateFormula = Field<Label>(ctrl, "lbAlternateFormula");
            var lbReserve = Field<Label>(ctrl, "lbReserve");
            var lbReserveFormula = Field<Label>(ctrl, "lbReserveFormula");
            var lbSum = Field<Label>(ctrl, "lbSum");
            var lbMessage = Field<Label>(ctrl, "lbMessage");
            var cbUnit = Field<ComboBox>(ctrl, "cbUnit");
            var lbMethod = Field<Label>(ctrl, "lbMethod");
            int yOf(Control c) => c.Parent.PointToScreen(c.Location).Y;

            ctrl.ManageSimEvent(null, new SimEventArg { reason = SimEventArg.EventType.SETAIRCRAFT, value = "TST A320" });
            ctrl.ManageSimEvent(null, new SimEventArg { reason = SimEventArg.EventType.SETDEPARTURE, value = "LFBO" });
            ctrl.ManageSimEvent(null, new SimEventArg { reason = SimEventArg.EventType.SETDESTINATION, value = "LFPG" });
            Pump(50);
            Check(!lbAlternate.Visible && !lbAlternateCaption.Visible && !lbAlternateFormula.Visible && lbAlternateInfo.Text == "",
                  "45j sans dégagement : ligne « + Alternate » masquée");
            Check(lbSum.Text == lbTotal.Text && lbTrip.Text != "-" && lbSum.Text != "-",
                  "45j sans dégagement : « = Total » égal au gros total (" + lbSum.Text + " / " + lbTotal.Text + ")");

            tbAlternate.Text = "lfob";
            Pump(50);
            var r = ctrl.State.Compute(ctrl.CurrentCache.Stats);
            string nm = Math.Round(Nm("LFPG", "LFOB")).ToString("0", System.Globalization.CultureInfo.InvariantCulture);
            Check(tbAlternate.Text == "LFOB" && lbAlternateInfo.Text == nm + " NM from LFPG",
                  "45j dégagement saisi : « " + nm + " NM from LFPG » (« " + lbAlternateInfo.Text + " »)");
            Check(lbAlternate.Visible && lbAlternateCaption.Visible && lbAlternateCaption.Text == "+ Alternate"
                  && lbTrip.Text == r.TripShown + " kg" && lbAlternate.Text == r.AlternateShown + " kg" && lbReserve.Text == r.ReserveShown + " kg"
                  && lbSum.Text == r.TotalShown + " kg" && lbTotal.Text == r.TotalShown + " kg",
                  "45j addition : " + lbTrip.Text + " + " + lbAlternate.Text + " + " + lbReserve.Text + " = " + lbSum.Text + " (gros total " + lbTotal.Text + ")");
            Check(lbTripFormula.Text.Contains(" NM × ") && lbTripFormula.Text.EndsWith(" kg/NM")
                  && lbAlternateFormula.Text.StartsWith(nm + " NM × ") && lbAlternateFormula.Text.EndsWith(" kg/NM")
                  && lbReserveFormula.Text.Contains(" min × ") && lbReserveFormula.Text.EndsWith(" kg/h"),
                  "45j formules : « " + lbTripFormula.Text + " », « " + lbAlternateFormula.Text + " », « " + lbReserveFormula.Text + " »");
            Check(yOf(tbArrival) < yOf(tbAlternate) && yOf(tbAlternate) < yOf(nudDistance) && Math.Abs(yOf(lbAlternateInfo) - yOf(tbAlternate)) < tbAlternate.Height,
                  "45k placement : ligne Alternate entre Departure et Distance, distance du dégagement sur la même ligne");
            // capture du 17/12 : la ligne masquée puis réaffichée avait son libellé et sa formule inversés
            int xOf(Control c) => c.Parent.PointToScreen(c.Location).X;
            Check(xOf(lbAlternateCaption) < xOf(lbAlternate) && xOf(lbAlternate) < xOf(lbAlternateFormula)
                  && xOf(lbAlternateFormula) == xOf(lbTripFormula) && xOf(lbReserveFormula) == xOf(lbTripFormula)
                  && Math.Abs(yOf(lbAlternateCaption) - yOf(lbAlternate)) < lbAlternate.Height && Math.Abs(yOf(lbAlternateFormula) - yOf(lbAlternate)) < lbAlternate.Height,
                  "45k ligne « + Alternate » réaffichée : libellé, valeur, formule dans leurs colonnes (x " + xOf(lbAlternateCaption) + ", " + xOf(lbAlternate) + ", " + xOf(lbAlternateFormula) + ")");
            Check(yOf(lbTotal) < yOf(lbTrip) && yOf(lbTrip) < yOf(lbAlternate) && yOf(lbAlternate) < yOf(lbReserve) && yOf(lbReserve) < yOf(lbSum) && yOf(lbSum) < yOf(cbUnit),
                  "45k addition sous le gros total, avant l'unité : Trip < Alternate < Reserve < Total < Unit");
            // relecture interface du 17/12 : message vide masqué (environ 26 px de hauteur gagnés)
            Check(!lbMessage.Visible && lbMessage.Text == "", "45p message vide : masqué, ne prend pas de hauteur");
            Check(lbMethod.Text.Contains("alternate", StringComparison.OrdinalIgnoreCase) && !lbMethod.Text.Contains(" x ") && lbMethod.Text.Contains(" × "), "45k phrase Method : le dégagement est expliqué (« " + lbMethod.Text + " »)");

            // invite « optional » en grisé dans le champ vide (JF, 17/12/2026). Le gris système de PlaceholderText
            // (109,109,109) est illisible sur le fond des champs (contraste 1,3) : invite dessinée par l'onglet.
            var hintProp = tbAlternate.GetType().GetProperty("Hint");
            var hintColorProp = tbAlternate.GetType().GetProperty("HintColor");
            Check(hintProp != null && (string)hintProp.GetValue(tbAlternate) == "optional" && string.IsNullOrEmpty(tbAlternate.PlaceholderText),
                  "45q champ Alternate : invite « optional » propre à l'onglet, pas le PlaceholderText système");
            if (hintColorProp != null)
            {
                var hc = (Color)hintColorProp.GetValue(tbAlternate);
                double k = ContrastOf(hc, tbAlternate.BackColor);
                Check(k >= 4.5 && hc.ToArgb() != tbAlternate.ForeColor.ToArgb(), "45q invite lisible (contraste " + k.ToString("0.00") + ") et différente du texte saisi");
                var paint = tbAlternate.GetType().GetMethod("PaintHint", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
                int Pixels()
                {
                    using var bmp = new Bitmap(tbAlternate.Width, tbAlternate.Height);
                    using (var g = Graphics.FromImage(bmp)) { g.Clear(tbAlternate.BackColor); paint.Invoke(tbAlternate, new object[] { g }); }
                    int n = 0;
                    for (int x = 0; x < bmp.Width; x++) for (int y = 0; y < bmp.Height; y++)
                    { var c = bmp.GetPixel(x, y); if (Math.Abs(c.R - hc.R) < 40 && Math.Abs(c.G - hc.G) < 40 && Math.Abs(c.B - hc.B) < 40) n++; }
                    return n;
                }
                string garde = tbAlternate.Text;
                tbAlternate.Text = ""; Pump(30);
                int vide = Pixels();
                tbAlternate.Text = "LFOB"; Pump(30);
                int plein = Pixels();
                tbAlternate.Text = garde; Pump(30);
                Check(vide > 20 && plein == 0, "45q invite dessinée champ vide (" + vide + " pixels), absente dès qu'un aéroport est saisi (" + plein + ")");
            }
            else Check(false, "45q couleur de l'invite exposée (HintColor)");

            // tab : arrivée puis dégagement puis distance
            Control next = ctrl.GetNextControl(tbArrival, true);
            while (next != null && !(next is TextBox || next is NumericUpDown || next is ComboBox)) next = ctrl.GetNextControl(next, true);
            Check(next == tbAlternate, "45k tabulation : Arrival -> Alternate (" + next?.Name + ")");

            // largeur : la fenêtre de SimAddon fait 590 px
            int maxRight = 0;
            string widest = "";
            foreach (var c in All(ctrl))
            {
                if (!c.Visible || c is TableLayoutPanel) continue;
                int right = c.PointToScreen(new Point(c.Width, 0)).X - ctrl.PointToScreen(Point.Empty).X;
                if (right > maxRight) { maxRight = right; widest = c.GetType().Name + " '" + c.Text + "'"; }
            }
            Check(maxRight <= 520, "45k largeur utile ≤ 520 px avec le dégagement (" + maxRight + ", " + widest + ")");

            // litres : formules dans l'unité choisie
            cbUnit.SelectedIndex = 2;
            Pump(50);
            Check(lbTripFormula.Text.EndsWith(" L/NM") && lbAlternateFormula.Text.EndsWith(" L/NM") && lbReserveFormula.Text.EndsWith(" L/h") && lbSum.Text == lbTotal.Text && lbTotal.Text.EndsWith(" L"),
                  "45l litres : formules en L/NM et L/h, total en L (« " + lbTripFormula.Text + " », " + lbSum.Text + ")");
            // défaut de la 6.1.3 vu sur la capture du 17/12 : ligne de densité réaffichée dans le désordre (Default à gauche)
            var lbDensityCaption = Field<Label>(ctrl, "lbDensityCaption");
            var nudDensity = Field<NumericUpDown>(ctrl, "nudDensity");
            var btnReset = Field<Button>(ctrl, "btnResetDensity");
            Check(xOf(lbDensityCaption) < xOf(nudDensity) && xOf(nudDensity) < xOf(btnReset) && xOf(nudDensity) == xOf(nudDistance)
                  && Math.Abs(yOf(lbDensityCaption) - yOf(nudDensity)) < nudDensity.Height,
                  "45o litres : ligne de densité dans l'ordre libellé, champ, Default (x " + xOf(lbDensityCaption) + ", " + xOf(nudDensity) + ", " + xOf(btnReset) + ")");
            cbUnit.SelectedIndex = 0;
            Pump(50);

            // dégagement inconnu : pas compté, dit à l'écran
            tbAlternate.Text = "ZZZZ";
            Pump(50);
            Check(!lbAlternate.Visible && lbAlternateInfo.Text == "not counted" && lbMessage.Text.Contains("ZZZZ") && lbMessage.Visible && lbSum.Text == lbTotal.Text,
                  "45m dégagement inconnu : « not counted », message (« " + lbAlternateInfo.Text + " », « " + lbMessage.Text + " »)");
            // relecture critique du 17/12 : le message masqué au départ avait perdu sa cellule et s'affichait
            // sous « Unit » (kg) ou sous « Update data » (litres). Sa place : entre Margin et DATA.
            var lbMargin = Field<Label>(ctrl, "lbMargin");
            Check(yOf(lbMargin) < yOf(lbMessage) && yOf(lbMessage) < yOf(lbMethod) && xOf(lbMessage) <= xOf(lbMargin) + 3,
                  "45r kg : message entre Margin et DATA (Margin " + yOf(lbMargin) + ", message " + yOf(lbMessage) + ", Method " + yOf(lbMethod) + ")");
            cbUnit.SelectedIndex = 2;
            Pump(50);
            Check(lbMessage.Visible && yOf(lbMargin) < yOf(lbMessage) && yOf(lbMessage) < yOf(lbMethod),
                  "45r litres : message entre Margin et DATA (Margin " + yOf(lbMargin) + ", message " + yOf(lbMessage) + ", Method " + yOf(lbMethod) + ")");
            cbUnit.SelectedIndex = 0;
            Pump(50);
            tbAlternate.Text = "";
            Pump(50);
            Check(!lbAlternate.Visible && lbAlternateInfo.Text == "" && !lbMessage.Text.Contains("ZZZZ") && !lbMessage.Visible, "45m dégagement effacé : ligne et message retirés");

            // hauteur (JF, 18/12/2026 : resserrer) : page de l'onglet de 792 px dans la fenêtre minimale de SimAddon
            // (590 × 870). Pires cas mesurés le 17/12 : 810 et 802 px, bouton « Update data » à moitié coupé.
            var grid = ctrl.Controls[0];
            const int pageHeight = 792;
            cbUnit.SelectedIndex = 2;
            tbAlternate.Text = "LFOB";
            ctrl.ManageSimEvent(null, new SimEventArg { reason = SimEventArg.EventType.SETAIRCRAFT, value = "" });
            Pump(80);
            Check(lbMessage.Visible && lbAlternate.Visible && grid.Height <= pageHeight,
                  "45t litres + dégagement compté + message : contenu " + grid.Height + " px ≤ " + pageHeight);
            tbAlternate.Text = "ZZZZ";
            Pump(80);
            Check(lbMessage.Visible && grid.Height <= pageHeight, "45t litres + dégagement inconnu : contenu " + grid.Height + " px ≤ " + pageHeight);
            ctrl.ManageSimEvent(null, new SimEventArg { reason = SimEventArg.EventType.SETAIRCRAFT, value = "TST A320" });
            cbUnit.SelectedIndex = 0;

            // nouveau vol (JF, 18/12/2026) : un départ différent venu d'un autre onglet vide le dégagement,
            // sinon l'ancien est recalculé depuis la nouvelle arrivée et compté sans rien dire
            tbAlternate.Text = "LFOB";
            Pump(50);
            ctrl.ManageSimEvent(null, new SimEventArg { reason = SimEventArg.EventType.SETDEPARTURE, value = "LFBO" });
            Pump(50);
            Check(tbAlternate.Text == "LFOB" && ctrl.State.Alternate == "LFOB",
                  "45s même départ renvoyé (début de vol du Flight Recorder) : dégagement gardé (« " + tbAlternate.Text + " »)");
            ctrl.ManageSimEvent(null, new SimEventArg { reason = SimEventArg.EventType.SETDEPARTURE, value = " lfbo " });
            Pump(50);
            Check(tbAlternate.Text == "LFOB", "45s même départ en minuscules avec espaces : dégagement gardé");
            ctrl.ManageSimEvent(null, new SimEventArg { reason = SimEventArg.EventType.SETDEPARTURE, value = "LFPG" });
            ctrl.ManageSimEvent(null, new SimEventArg { reason = SimEventArg.EventType.SETDESTINATION, value = "LFBO" });
            Pump(50);
            Check(tbAlternate.Text == "" && ctrl.State.Alternate == "" && !lbAlternate.Visible && lbAlternateInfo.Text == "",
                  "45s nouveau départ : dégagement vidé, pas compté (« " + tbAlternate.Text + " », « " + lbAlternateInfo.Text + " »)");
            Check(tbDeparture.Text == "LFPG" && tbArrival.Text == "LFBO", "45s nouveau départ : départ et arrivée pré-remplis");
            tbAlternate.Text = "LFOB";
            tbDeparture.Text = "LFML";
            Pump(50);
            Check(tbAlternate.Text == "LFOB", "45s départ tapé par le pilote : dégagement gardé");
            tbDeparture.Text = "LFBO";
            tbArrival.Text = "LFPG";
            tbAlternate.Text = "";
            Pump(50);

            // pas de calcul possible : tout à « - »
            ctrl.State.SetManualDistance(0);
            tbArrival.Text = "";
            tbDeparture.Text = "";
            nudDistance.Value = 0;
            Pump(50);
            Check(lbTotal.Text == "-" && lbTrip.Text == "-" && lbSum.Text == "-" && lbTripFormula.Text == "" && lbReserveFormula.Text == "",
                  "45n sans distance : addition vide (« " + lbTrip.Text + " », « " + lbTripFormula.Text + " »)");
        }
        finally
        {
            form?.Close();
            form?.Dispose();
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
