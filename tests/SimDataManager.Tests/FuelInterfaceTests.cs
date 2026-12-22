using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FuelPlannerPlugin;
using SimAddonPlugin;

/// <summary>
/// Onglet Fuel : lisibilité dans le vrai SimAddon (02/12/2026 : JF ne voyait pas les libellés,
/// blancs sur fond clair, car la fenêtre principale a son texte en blanc), densité masquée
/// pour les unités de masse, téléchargement en cours affiché.
/// Ces tests n'utilisent que des membres privés lus par réflexion : ils compilent aussi sur
/// l'ancien onglet, pour le voir échouer (rouge avant vert).
/// </summary>
static class FuelInterfaceTests
{
    static Action<bool, string> Check;

    public static void Run(Action<bool, string> check)
    {
        Check = check;
        Exception error = null;
        var th = new Thread(() =>
        {
            try
            {
                DiagFenetres.SurveillerFil();
                WindowsFormsSynchronizationContext.AutoInstall = false;
                Body();
            }
            catch (Exception ex) { error = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Check(error == null, "tests de l'interface Fuel sans exception" + (error != null ? " : " + error : ""));
        RunSta(NonRegressionBody, "section 27 sans exception");
    }

    /// <summary>Comme SimAddon : contexte de synchronisation WinForms installé, accès croisé entre threads interdit.</summary>
    static void RunSta(Action body, string label)
    {
        Exception error = null;
        bool before = Control.CheckForIllegalCrossThreadCalls;
        var th = new Thread(() =>
        {
            try
            {
                // Application.Run(new Form1()) installe ce contexte ; ici, sans boucle de messages, il faut le poser
                // (02/12/2026 : sans lui, la suite d'un await revenait sur le fil du réseau)
                DiagFenetres.SurveillerFil();
                _ctx27 = new WindowsFormsSynchronizationContext();
                SynchronizationContext.SetSynchronizationContext(_ctx27);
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

    /// <summary>Termine la réponse du site depuis un autre thread, comme HttpClient.</summary>
    static void CompleteFromOtherThread(Action a)
    {
        var t = new Thread(() => a());
        t.Start();
        t.Join();
    }

    static bool Has(string s, string what) => s != null && s.Contains(what, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Ce que la refonte de l'onglet ne doit pas changer : requêtes, boutons, densité saisie,
    /// message « less than a minute », ordre de tabulation ; et le « Downloading » dans les cas
    /// réels (copie de la veille, échec du site, bouton Update), réponse reçue sur un autre thread.
    /// Membres privés lus par réflexion : la section compile aussi sur l'ancien onglet.
    /// </summary>
    static void NonRegressionBody()
    {
        Console.WriteLine("== 27. Fuel : nouvelle interface, parcours du pilote inchangés ==");
        string dir = Path.Combine(Path.GetTempPath(), "simaddon-fuel-ui27-" + Guid.NewGuid().ToString("N"));
        string dir2 = Path.Combine(Path.GetTempPath(), "simaddon-fuel-ui27b-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        Directory.CreateDirectory(dir2);
        DateTime now = new DateTime(2026, 12, 2, 18, 0, 0, DateTimeKind.Utc);
        // copie locale de la veille (30 h) : le cas courant, le pilote revient le lendemain
        File.WriteAllText(Path.Combine(dir, FuelStatsCache.FileName),
            "{\"source_url\":\"https://skywings.ovh/api/api_fuel_stats.php\",\"downloaded_at_utc\":\"" + now.AddHours(-30).ToString("o") + "\",\"payload\":" + FuelTesteurTests.PhpPayload + "}");
        var tcs = new TaskCompletionSource<string>();
        int calls = 0;
        Func<string, CancellationToken, Task<string>> site = (u, ct) => { Interlocked.Increment(ref calls); return tcs.Task; };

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
            var recorder = new TabPage { Text = "Recorder" };
            tabs.TabPages.Add(recorder);
            var ctrl = new FuelPlannerCtrl();
            ctrl.SetCacheForTests(new FuelStatsCache(dir, "https://skywings.ovh/", site, () => now));
            TabPage fuelPage = ctrl.registerPage();
            tabs.TabPages.Add(fuelPage);
            form.Show();
            Pump27();
            var data = (SimDataManager.simData)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SimDataManager.simData));
            ctrl.init(ref data);
            var lbDataStatus = Field<Label>(ctrl, "lbDataStatus");
            var lbMessage = Field<Label>(ctrl, "lbMessage");
            var lbTotal = Field<Label>(ctrl, "lbTotal");
            var btnUpdate = Field<Button>(ctrl, "btnUpdate");
            var btnReset = Field<Button>(ctrl, "btnResetDensity");
            var cbAircraft = Field<ComboBox>(ctrl, "cbAircraft");
            var cbUnit = Field<ComboBox>(ctrl, "cbUnit");
            var nudDensity = Field<NumericUpDown>(ctrl, "nudDensity");

            // 27a. ordre de tabulation inchangé (départ et arrivée sont maintenant dans un sous-panneau)
            var order = new List<string>();
            var names = new[] { "cbAircraft", "tbDeparture", "tbArrival", "tbAlternate", "nudDistance", "nudReserve", "cbUnit", "nudDensity", "btnResetDensity", "btnUpdate" };
            var byRef = new Dictionary<Control, string>();
            foreach (var n in names) byRef[Field<Control>(ctrl, n)] = n;
            Control cur = ctrl;
            int guard = 0;
            while ((cur = ctrl.GetNextControl(cur, true)) != null && guard++ < 500)
                if (byRef.TryGetValue(cur, out var nm) && !order.Contains(nm)) order.Add(nm);
            Check(string.Join(",", order) == string.Join(",", names), "27a ordre de tabulation : avion, départ, arrivée, dégagement, distance, réserve, unité, densité, Default, Update (" + string.Join(",", order) + ")");

            // 27a2. (JF, 03/12) l'unité est sous le gros total orange, dans FUEL TO LOAD, pas dans FLIGHT ;
            // la densité la suit (elle n'a de sens que pour l'unité choisie)
            cbUnit.SelectedIndex = 2; Pump27(50); // litres : densité visible
            int yOf(Control c) => c.Parent.PointToScreen(c.Location).Y;
            var lbTrip = Field<Label>(ctrl, "lbTrip");
            var nudReserve = Field<NumericUpDown>(ctrl, "nudReserve");
            // 17/12/2026 (option C) : l'addition Trip / Alternate / Reserve / Total est juste sous le gros total, avant l'unité
            Check(yOf(nudReserve) < yOf(lbTotal) && yOf(lbTotal) < yOf(lbTrip) && yOf(lbTrip) < yOf(cbUnit) && yOf(cbUnit) < yOf(nudDensity),
                  "27a2 placement : réserve < total < Trip < unité < densité (" + yOf(nudReserve) + ", " + yOf(lbTotal) + ", " + yOf(lbTrip) + ", " + yOf(cbUnit) + ", " + yOf(nudDensity) + ")");
            cbUnit.SelectedIndex = 0; Pump27(50);

            // 27b. copie de la veille, site lent : copie affichée tout de suite, calcul possible, Update grisé
            tabs.SelectedTab = fuelPage;
            Pump27();
            Check(calls == 1, "27b ouverture de l'onglet, copie de 30 h : une requête (" + calls + ")");
            Check(cbAircraft.Items.Count == 5, "27b liste des avions remplie depuis la copie locale pendant le téléchargement (" + cbAircraft.Items.Count + ")");
            Check(!btnUpdate.Enabled, "27b bouton Update désactivé pendant le téléchargement");
            ctrl.ManageSimEvent(null, new SimEventArg { reason = SimEventArg.EventType.SETAIRCRAFT, value = "TST A320" });
            Field<NumericUpDown>(ctrl, "nudDistance").Value = 300;
            Pump27(50);
            string totalPendant = lbTotal.Text;
            Check(totalPendant.EndsWith(" kg") && !Has(lbMessage.Text, "Downloading"),
                  "27b copie de la veille : calcul affiché pendant le téléchargement, pas masqué par « Downloading » (" + totalPendant + " / « " + lbMessage.Text + " »)");
            // va-et-vient pendant le téléchargement : pas de deuxième requête
            tabs.SelectedTab = recorder; Pump27(50);
            tabs.SelectedTab = fuelPage; Pump27(50);
            Check(calls == 1 && !btnUpdate.Enabled, "27b va-et-vient entre onglets pendant le téléchargement : une seule requête, Update toujours grisé (" + calls + ")");

            // réponse reçue sur un autre thread (HttpClient), reprise sur le thread de la fenêtre
            CompleteFromOtherThread(() => tcs.SetResult(FuelTesteurTests.PhpPayload));
            Pump27(300);
            Check(lbDataStatus.Text.StartsWith("Fuel data of") && !Has(lbDataStatus.Text, "old copy") && !Has(lbDataStatus.Text, "Downloading"),
                  "27b réponse reçue (autre thread) : date du jour affichée (« " + lbDataStatus.Text + " »)");
            Check(btnUpdate.Enabled && lbTotal.Text == totalPendant, "27b après la réponse : Update réactivé, même total (" + lbTotal.Text + ")");

            // 27b2. (JF, 03/12) source et méthode dites au pilote
            var lbRef = Field<Label>(ctrl, "lbReference");
            int refRight(Label l) => ctrl.PointToClient(l.Parent.PointToScreen(l.Location)).X + l.Width;
            Check(lbRef.Text.StartsWith("average of ") && Has(lbRef.Text, "flights with this type") && lbRef.Text.EndsWith("from Skywings database") && refRight(lbRef) <= 520,
                  "27b2 Based on : « average of N flights with this type, from Skywings database », dans la largeur (« " + lbRef.Text + " », bord droit " + refRight(lbRef) + ")");
            ctrl.ManageSimEvent(null, new SimEventArg { reason = SimEventArg.EventType.SETAIRCRAFT, value = "Unknown type XYZ" }); Pump27(50);
            Check(lbRef.Text.StartsWith("average of all ") && Has(lbRef.Text, "fleet flights") && !Has(lbRef.Text, "none") && lbRef.Text.EndsWith("from Skywings database") && refRight(lbRef) <= 520,
                  "27b2 type sans vols : moyenne de toute la flotte, même mention, sans « none with this type » (faux si aucun type ou conso écartée) (« " + lbRef.Text + " », bord droit " + refRight(lbRef) + ")");
            // singulier pour un seul vol
            var refText = typeof(FuelPlannerCtrl).GetMethod("ReferenceText", BindingFlags.NonPublic | BindingFlags.Static);
            string one = refText?.Invoke(null, new object[] { new ConsoChoice { KgPerNm = 1, NbVols = 1, GlobalFallback = false } }) as string;
            string oneFleet = refText?.Invoke(null, new object[] { new ConsoChoice { KgPerNm = 1, NbVols = 1, GlobalFallback = true } }) as string;
            Check(one == "average of 1 flight with this type, from Skywings database" && oneFleet == "average of all 1 fleet flight, from Skywings database",
                  "27b2 un seul vol : « 1 flight », pas « 1 flights » (« " + one + " » / « " + oneFleet + " »)");
            ctrl.ManageSimEvent(null, new SimEventArg { reason = SimEventArg.EventType.SETAIRCRAFT, value = "TST A320" }); Pump27(50);
            Label method = null;
            var stack = new Stack<Control>(new Control[] { ctrl });
            while (stack.Count > 0) { var c = stack.Pop(); if (c is Label l && l.Text.StartsWith("Method:")) method = l; foreach (Control k in c.Controls) stack.Push(k); }
            Check(method != null && method.Visible && Has(method.Text, "per NM") && Has(method.Text, "per hour")
                  && method.Parent.PointToScreen(method.Location).Y < lbDataStatus.Parent.PointToScreen(lbDataStatus.Location).Y
                  && method.Parent.PointToScreen(method.Location).Y > lbTotal.Parent.PointToScreen(lbTotal.Location).Y
                  && refRight(method) <= 520 && method.ForeColor == FuelTheme.Muted,
                  "27b2 DATA : une phrase « Method: … » (conso par NM, par heure) au-dessus de l'état des données, dans la largeur (« " + method?.Text + " »)");

            // 27c. Update dans la minute : aucune requête, message « less than a minute », pas de « Downloading »
            btnUpdate.PerformClick();
            Pump27(100);
            Check(calls == 1 && Has(lbMessage.Text, "less than a minute") && !Has(lbDataStatus.Text, "Downloading") && btnUpdate.Enabled,
                  "27c Update dans la minute : aucune requête, « less than a minute », bouton réactivé (" + calls + ", « " + lbMessage.Text + " »)");

            // 27d. densité saisie : conservée quand on la masque (kg, lbs) puis la réaffiche (litres)
            string totalKg = lbTotal.Text;
            cbUnit.SelectedIndex = 2; // litres
            Pump27(50);
            Check(nudDensity.Visible && nudDensity.Enabled && !btnReset.Enabled, "27d litres : densité visible et modifiable, Default grisé (densité par défaut)");
            // 27d2. (03/12) onglet affiché : le libellé « Density (kg/L) » est sur la ligne de son champ, sous l'unité, et visible avec lui
            var lbDensityCaption = Field<Label>(ctrl, "lbDensityCaption");
            int yOfD(Control c) => c.Parent.PointToScreen(c.Location).Y;
            Check(lbDensityCaption.Visible && Math.Abs(yOfD(lbDensityCaption) - yOfD(nudDensity)) < nudDensity.Height
                  && yOfD(cbUnit) < yOfD(nudDensity) && yOfD(lbTotal) < yOfD(Field<Label>(ctrl, "lbTrip")) && yOfD(Field<Label>(ctrl, "lbTrip")) < yOfD(cbUnit),
                  "27d2 onglet affiché, litres : total < Trip < unité < densité (libellé sur la même ligne) (" + yOfD(lbTotal) + ", " + yOfD(cbUnit) + ", " + yOfD(nudDensity) + ", libellé " + yOfD(lbDensityCaption) + ")");
            nudDensity.Value = 0.75M;
            Pump27(50);
            string totalL075 = lbTotal.Text;
            Check(ctrl.State.DensityIsManual && ctrl.State.Density == 0.75 && btnReset.Enabled && btnReset.Visible,
                  "27d densité saisie 0,75 : manuelle, Default actif");
            cbUnit.SelectedIndex = 0; Pump27(50);
            Check(!nudDensity.Visible && !btnReset.Visible && lbTotal.Text == totalKg, "27d retour au kg : densité masquée, total en kg inchangé (" + lbTotal.Text + ")");
            Check(!lbDensityCaption.Visible, "27d2 retour au kg : libellé de la densité masqué avec son champ");
            cbUnit.SelectedIndex = 1; Pump27(50);
            Check(!nudDensity.Visible, "27d livres : densité masquée");
            cbUnit.SelectedIndex = 2; Pump27(50);
            Check(nudDensity.Visible && nudDensity.Value == 0.75M && ctrl.State.DensityIsManual && btnReset.Enabled && lbTotal.Text == totalL075,
                  "27d retour aux litres : la densité saisie (0,75) est conservée, même total (" + nudDensity.Value + ", " + lbTotal.Text + ")");
            ctrl.ManageSimEvent(null, new SimEventArg { reason = SimEventArg.EventType.SETAIRCRAFT, value = "TST DC-3" });
            Pump27(50);
            Check(nudDensity.Value == 0.75M && ctrl.State.Density == 0.75, "27d changement d'avion : densité saisie conservée");
            btnReset.PerformClick();
            Pump27(50);
            Check(!ctrl.State.DensityIsManual && nudDensity.Value == (decimal)Math.Round(FuelUnits.AvgasDensityKgPerL, 2) && !btnReset.Enabled,
                  "27d Default : densité de l'avion (Avgas pour le DC-3), bouton regrisé (" + nudDensity.Value + ", manuelle " + ctrl.State.DensityIsManual + ", Default actif " + btnReset.Enabled + ")");
            form.Close();
            form.Dispose();
            form = null;

            // 27e. aucune copie, le site échoue : plus de « Downloading », l'erreur est dite, Update réactivé
            var tcs2 = new TaskCompletionSource<string>();
            int calls2 = 0;
            DateTime now2 = now;
            Func<string, CancellationToken, Task<string>> site2 = (u, ct) => { Interlocked.Increment(ref calls2); return tcs2.Task; };
            form = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000), Size = new Size(600, 700), ForeColor = Color.White };
            tabs = new TabControl { Dock = DockStyle.Fill };
            form.Controls.Add(tabs);
            recorder = new TabPage { Text = "Recorder" };
            tabs.TabPages.Add(recorder);
            var ctrl2 = new FuelPlannerCtrl();
            ctrl2.SetCacheForTests(new FuelStatsCache(dir2, "https://skywings.ovh/", site2, () => now2));
            fuelPage = ctrl2.registerPage();
            tabs.TabPages.Add(fuelPage);
            form.Show();
            Pump27();
            ctrl2.init(ref data);
            tabs.SelectedTab = fuelPage;
            Pump27();
            var st2 = Field<Label>(ctrl2, "lbDataStatus");
            var msg2 = Field<Label>(ctrl2, "lbMessage");
            var up2 = Field<Button>(ctrl2, "btnUpdate");
            CompleteFromOtherThread(() => tcs2.SetException(new System.Net.Http.HttpRequestException("TST timeout")));
            Pump27(300);
            Check(calls2 == 1 && Has(st2.Text, "Last update failed") && !Has(st2.Text, "Downloading") && !Has(msg2.Text, "Downloading") && up2.Enabled,
                  "27e site en panne : erreur affichée, plus de « Downloading », Update réactivé (« " + st2.Text + " » / « " + msg2.Text + " »)");
            // deux minutes plus tard, le pilote clique Update ; le site est lent puis répond
            tcs2 = new TaskCompletionSource<string>();
            now2 = now.AddMinutes(2);
            up2.PerformClick();
            Pump27(100);
            Check(calls2 == 2 && !up2.Enabled, "27e Update après l'échec : une requête, bouton grisé pendant l'attente (" + calls2 + ")");
            CompleteFromOtherThread(() => tcs2.SetResult(FuelTesteurTests.PhpPayload));
            Pump27(300);
            Check(st2.Text.StartsWith("Fuel data of") && !Has(msg2.Text, "Downloading") && up2.Enabled && Field<ComboBox>(ctrl2, "cbAircraft").Items.Count == 5,
                  "27e Update réussi : données chargées, plus de « Downloading », bouton réactivé (« " + st2.Text + " »)");
        }
        finally
        {
            form?.Close();
            form?.Dispose();
            try { Directory.Delete(dir, true); } catch { }
            try { Directory.Delete(dir2, true); } catch { }
        }
    }

    // contraste WCAG 2, calculé ici (indépendant du code testé)
    static double Lum(Color c)
    {
        static double Ch(int v) { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
    }
    static double Contrast(Color a, Color b)
    {
        double x = Lum(a), y = Lum(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    static IEnumerable<Control> All(Control root)
    {
        foreach (Control c in root.Controls)
        {
            yield return c;
            foreach (var d in All(c)) yield return d;
        }
    }

    static T Field<T>(object o, string name) =>
        (T)o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o);

    static WindowsFormsSynchronizationContext _ctx27;
    /// <summary>Application.DoEvents hors Application.Run retire le contexte WinForms : on le remet, comme sous Application.Run.</summary>
    static void Pump27(int ms = 200)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            Application.DoEvents();
            if (!(SynchronizationContext.Current is WindowsFormsSynchronizationContext)) SynchronizationContext.SetSynchronizationContext(_ctx27);
            Thread.Sleep(5);
        }
    }

    static void CouperAutoCompletion(Control racine)
    {
        foreach (Control c in racine.Controls)
        {
            if (c is ComboBox cb) cb.AutoCompleteMode = AutoCompleteMode.None;
            if (c is TextBox tb) tb.AutoCompleteMode = AutoCompleteMode.None;
            CouperAutoCompletion(c);
        }
    }

    static void Pump(int ms = 200)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(5); }
    }

    static void Body()
    {
        Console.WriteLine("== 26. Fuel : interface lisible dans le thème sombre de SimAddon ==");
        string dir = Path.Combine(Path.GetTempPath(), "simaddon-fuel-ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var tcs = new TaskCompletionSource<string>();
        int calls = 0;
        Func<string, CancellationToken, Task<string>> site = (u, ct) => { Interlocked.Increment(ref calls); return tcs.Task; };

        Form form = null;
        try
        {
            // comme Form1 : texte blanc hérité par tous les onglets, fond sombre
            form = new Form
            {
                ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
                Location = new Point(-3000, -3000), Size = new Size(600, 700),
                ForeColor = Color.White, BackColor = Color.FromArgb(37, 37, 38),
            };
            var tabs = new TabControl { Dock = DockStyle.Fill };
            form.Controls.Add(tabs);
            var recorder = new TabPage { Text = "Recorder" };
            tabs.TabPages.Add(recorder);
            var ctrl = new FuelPlannerCtrl();
            ctrl.SetCacheForTests(new FuelStatsCache(dir, "https://skywings.ovh/", site, () => new DateTime(2026, 12, 2, 18, 0, 0, DateTimeKind.Utc)));
            TabPage fuelPage = ctrl.registerPage();
            tabs.TabPages.Add(fuelPage);
            form.Show();
            Pump();
            var data = (SimDataManager.simData)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SimDataManager.simData));
            ctrl.init(ref data);

            // ouverture de l'onglet, site lent (première fois)
            tabs.SelectedTab = fuelPage;
            Pump();
            var lbDataStatus = Field<Label>(ctrl, "lbDataStatus");
            var lbMessage = Field<Label>(ctrl, "lbMessage");
            Check(calls == 1 && lbDataStatus.Text.Contains("Downloading", StringComparison.OrdinalIgnoreCase),
                  "site lent : « Downloading » affiché pendant l'attente (« " + lbDataStatus.Text + " »)");
            Check(lbMessage.Text.Contains("Downloading", StringComparison.OrdinalIgnoreCase),
                  "site lent, aucune copie locale : le message dit que ça télécharge, pas « No fuel data » (« " + lbMessage.Text + " »)");
            // le pilote saisit pendant l'attente : le message ne doit pas redevenir « No fuel data »
            Field<TextBox>(ctrl, "tbDeparture").Text = "LFPG";
            Field<NumericUpDown>(ctrl, "nudReserve").Value = 45;
            Pump(50);
            Check(lbMessage.Text.Contains("Downloading", StringComparison.OrdinalIgnoreCase) && lbDataStatus.Text.Contains("Downloading", StringComparison.OrdinalIgnoreCase),
                  "saisie pendant le téléchargement : toujours « Downloading » (« " + lbMessage.Text + " »)");
            tcs.SetResult(FuelTesteurTests.PhpPayload);
            Pump();
            Check(lbDataStatus.Text.StartsWith("Fuel data of") && !lbMessage.Text.Contains("Downloading"),
                  "réponse reçue : date des données affichée, plus de « Downloading » (« " + lbDataStatus.Text + " »)");

            // un calcul complet pour remplir tous les libellés
            ctrl.ManageSimEvent(null, new SimEventArg { reason = SimEventArg.EventType.SETAIRCRAFT, value = "TST A320" });
            Field<NumericUpDown>(ctrl, "nudDistance").Value = 300;
            Pump(50);
            Check(Field<Label>(ctrl, "lbTotal").Text.EndsWith(" kg") && Field<Label>(ctrl, "lbTotal").Text != "-", "calcul affiché (" + Field<Label>(ctrl, "lbTotal").Text + ")");

            // lisibilité : tout texte doit se détacher de son fond (WCAG : 4,5 minimum)
            int labels = 0, bad = 0;
            string worst = "";
            foreach (var c in All(ctrl))
            {
                if (string.IsNullOrEmpty(c.Text) || c is NumericUpDown || c is Button) continue;
                if (!(c is Label || c is TextBox || c is ComboBox)) continue;
                labels++;
                double k = Contrast(c.ForeColor, c.BackColor);
                if (k < 4.5) { bad++; if (worst.Length < 200) worst += " '" + c.Text + "' " + k.ToString("0.0") + ";"; }
            }
            foreach (var n in new[] { "tbDeparture", "tbArrival", "tbAlternate", "nudDistance", "nudReserve", "nudDensity", "cbUnit", "cbAircraft" })
            {
                var c = Field<Control>(ctrl, n);
                labels++;
                double k = Contrast(c.ForeColor, c.BackColor);
                if (k < 4.5) { bad++; worst += " " + n + " " + k.ToString("0.0") + ";"; }
            }
            Check(labels >= 20 && bad == 0, "texte blanc hérité de SimAddon : " + labels + " textes et champs lisibles (contraste ≥ 4,5)" + (bad > 0 ? " ; illisibles :" + worst : ""));
            Check(Contrast(ctrl.ForeColor, ctrl.BackColor) >= 4.5 && Lum(ctrl.BackColor) < 0.1, "fond de l'onglet sombre, comme les autres onglets de SimAddon");
            // JF (03/12) : « le fond est trop noir » ; choix sur aperçu : bleu ardoise
            Check(ctrl.BackColor.ToArgb() == Color.FromArgb(52, 73, 94).ToArgb() && Contrast(ctrl.BackColor, Color.Black) >= 2.0,
                  "fond bleu ardoise (52,73,94), pas noir (" + ctrl.BackColor + ", " + Contrast(ctrl.BackColor, Color.Black).ToString("0.0") + " contre le noir)");
            foreach (var b in new[] { "btnUpdate", "btnResetDensity" })
            {
                var btn = Field<Button>(ctrl, b);
                Check(btn.FlatStyle == FlatStyle.Flat && Contrast(btn.ForeColor, btn.BackColor) >= 4.5, b + " : bouton plat, texte lisible");
            }
            // bouton plat désactivé : WinForms ignore ForeColor et dessine le texte en ControlPaint.Dark(BackColor)
            Check(Contrast(ControlPaint.Dark(FuelTheme.ButtonDisabled), FuelTheme.ButtonDisabled) >= 4.5,
                  "bouton désactivé : texte réellement dessiné (ControlPaint.Dark) lisible (" + Contrast(ControlPaint.Dark(FuelTheme.ButtonDisabled), FuelTheme.ButtonDisabled).ToString("0.00") + ")");
            Check(Contrast(FuelTheme.Section, FuelTheme.Back) >= 3.0 && Field<Button>(ctrl, "btnUpdate").FlatAppearance.BorderSize >= 1,
                  "boutons : liseré visible sur le fond ardoise");
            foreach (var col in new[] { FuelTheme.Good, FuelTheme.Bad, FuelTheme.Warning, FuelTheme.Accent, FuelTheme.Muted, FuelTheme.Section })
                Check(Contrast(col, FuelTheme.Back) >= 4.5, "couleur " + col + " lisible sur le fond de l'onglet (marge, avertissement, total)");

            // densité : seulement pour les volumes
            var nudDensity = Field<NumericUpDown>(ctrl, "nudDensity");
            var cbUnit = Field<ComboBox>(ctrl, "cbUnit");
            Check(!nudDensity.Visible, "unité kg : densité masquée (inutile)");
            cbUnit.SelectedIndex = cbUnit.Items.Count - 1; // gallons
            Pump(50);
            Check(nudDensity.Visible && nudDensity.Enabled, "unité en volume : densité affichée et modifiable");
            Check(Field<Label>(ctrl, "lbTotal").Text.EndsWith(" gal") || Field<Label>(ctrl, "lbTotal").Text.Contains("gal"), "total converti en gallons (" + Field<Label>(ctrl, "lbTotal").Text + ")");
            cbUnit.SelectedIndex = 0;
            Pump(50);
            Check(!nudDensity.Visible, "retour au kg : densité de nouveau masquée");

            // tout tient dans la largeur de la fenêtre compacte de SimAddon
            int maxRight = 0;
            string widest = "";
            foreach (var c in All(ctrl))
            {
                if (!c.Visible || c is TableLayoutPanel) continue; // la grille prend toute la largeur de l'onglet
                int r = c.PointToScreen(new Point(c.Width, 0)).X - ctrl.PointToScreen(Point.Empty).X;
                if (r > maxRight) { maxRight = r; widest = c.GetType().Name + " '" + c.Text + "'"; }
            }
            Check(maxRight <= 520, "largeur utile de l'onglet ≤ 520 px, la fenêtre de SimAddon en fait 590 (" + maxRight + ", " + widest + ")");
        }
        finally
        {
            // repères (22/12/2026) : la CI GitHub s'est bloquée ici, juste après le dernier test de la section 26
            DiagFenetres.Marquer();
            // précaution (22/12/2026) : l'auto-complétion de la liste des avions (COM du shell Windows) est coupée,
            // et les messages en attente traités, avant de fermer la fenêtre
            try { if (form != null) { CouperAutoCompletion(form); Pump(100); } } catch { }
            DiagFenetres.Ecrire("section 26, avant la fermeture de la fenêtre");
            Console.WriteLine("  ..   section 26 : fermeture de la fenêtre");
            form?.Close();
            Console.WriteLine("  ..   section 26 : fenêtre fermée, libération");
            form?.Dispose();
            Console.WriteLine("  ..   section 26 : fenêtre libérée, nettoyage du dossier");
            try { Directory.Delete(dir, true); } catch { }
            Console.WriteLine("  ..   section 26 : terminée");
        }
    }
}
