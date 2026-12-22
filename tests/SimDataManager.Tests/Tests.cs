// Tests de non-regression SimAddon (branche poc/simbridge-client).
// A lancer AVANT toute distribution : dotnet run -c Release dans ce dossier.
// Les tests utilisent un port UDP isole (49195 par defaut, surchargeable via
// SIMBRIDGE_TEST_PORT) : ils passent meme si SimAddon ou X-Plane tournent encore.
//
// Garanties couvertes :
//  1. LocalPlanesDB : les cles sont normalisees (Trim) -> une ancienne association
//     faite sous XPUIPC ("Cessna 172 SP GTN REP " avec espace final) est retrouvee
//     quand le pont SimBridge envoie "Cessna 172 SP GTN REP" (sans espace). Ca marche
//     pour TOUS les utilisateurs, quel que soit le nom exact de l'avion.
//  2. Sans trame SimBridge (MSFS/FSUIPC, ou X-Plane sans le plugin) : UsingBridge
//     reste false -> 100% du code existant FSUIPC/XUIPC, AUCUNE regression possible.
//  3. Avec trames SimBridge (X-Plane 12 + plugin) : le pont devient la source en mode
//     auto, le stall reflete la trame AVEC le guard au sol (pas de faux stall au parking).
//  4. Mode "fsuipc" force : meme avec des trames, UsingBridge reste false (protection MSFS).
//
// Zero dependance NuGet (runner maison). Exit 0 = PASS, 1 = FAIL.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using FlightRecPlugin;
using SimDataManager;

static class Tests
{
    static int _fails = 0, _total = 0;
    static long _dernierProgres = Environment.TickCount64;
    static string _dernierTest = "(aucun)";
    static void Check(bool cond, string label)
    {
        _total++;
        Console.WriteLine((cond ? "  ok   " : "  FAIL ") + label);
        if (!cond) _fails++;
        _dernierTest = label;
        _dernierProgres = Environment.TickCount64;
    }

    /// <summary>
    /// Chien de garde (22/12/2026) : la CI GitHub est restée bloquée 6 h sur un test d'interface sans rien dire.
    /// Si aucun test n'a rendu de résultat depuis 3 minutes (la plus longue section reste sous une minute),
    /// on écrit le dernier test passé et on sort en échec : un blocage devient un rouge localisé en 3 minutes.
    /// </summary>
    static void DemarrerChienDeGarde()
    {
        var th = new Thread(() =>
        {
            while (true)
            {
                Thread.Sleep(5000);
                long silence = (Environment.TickCount64 - Interlocked.Read(ref _dernierProgres)) / 1000;
                if (silence > 180)
                {
                    Console.WriteLine();
                    Console.WriteLine($"FAIL — CHIEN DE GARDE : aucun test depuis {silence} s, la suite est bloquée après : {_dernierTest}");
                    DiagFenetres.Ecrire("état au moment du blocage");
                    Console.Out.Flush();
                    Environment.Exit(3);
                }
            }
        });
        th.IsBackground = true;
        th.Name = "chien de garde";
        th.Start();
    }

    // ---------------------------------------------------------------- LocalPlanesDB
    static void LocalPlanesDBTests()
    {
        Console.WriteLine("== 1. LocalPlanesDB : normalisation des cles (compat historique XPUIPC) ==");
        string tmp = Path.Combine(Path.GetTempPath(), "simaddon-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            // Simule une vieille base ecrite sous XPUIPC (espace final dans la cle)
            File.WriteAllText(Path.Combine(tmp, "planesdb.json"),
                "{ \"Cessna 172 SP GTN REP \": [\"OK-PRW\", \"F-GVHR\"] }");
            LocalPlanesDB.SetStorageFolderForTests(tmp);

            var a = LocalPlanesDB.GetPlaneName("Cessna 172 SP GTN REP");   // sans espace (pont SimBridge)
            Check(a != null && a.Contains("OK-PRW"), "cle historique avec espace final retrouvee sans espace");
            var b = LocalPlanesDB.GetPlaneName("Cessna 172 SP GTN REP ");  // avec espace (XPUIPC)
            Check(b != null && b.Contains("OK-PRW"), "cle avec espace final fonctionne toujours");

            LocalPlanesDB.SetPlane("Beechcraft Baron 58 REP ", "P2NTJ");
            Check(LocalPlanesDB.GetPlaneName("Beechcraft Baron 58 REP") != null, "SetPlane trimme la cle a l'ecriture");
            LocalPlanesDB.RemovePlane("Beechcraft Baron 58 REP", "P2NTJ");
            Check(LocalPlanesDB.GetPlaneName("Beechcraft Baron 58 REP") == null, "RemovePlane fonctionne apres trim");
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    // ---------------------------------------------------------------- simData bridge
    static int TestPort
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("SIMBRIDGE_TEST_PORT");
            return int.TryParse(env, out var p) ? p : 49195;
        }
    }

    static string Frame(int onGround, double ias, int stall, double alpha)
    {
        return "{\"type\":\"simbridge\",\"v\":2,\"ts_ms\":" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() +
               ",\"on_ground\":" + onGround + ",\"ias_kt\":" + ias.ToString(System.Globalization.CultureInfo.InvariantCulture) +
               ",\"stall_warning\":" + stall + ",\"stall_warning_ratio\":0.0,\"alpha\":" +
               alpha.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"stall_alpha\":12.0," +
               "\"num_engines\":1,\"eng_running\":[1],\"eng_n1_pct\":[0.0],\"eng_ff_kg_s\":[0.0]}";
    }

    static void SendLoop(UdpClient tx, System.Net.IPEndPoint dest, Func<string> frame, int ms, ref bool stop)
    {
        while (!stop)
        {
            byte[] b = Encoding.UTF8.GetBytes(frame());
            try { tx.Send(b, b.Length, dest); } catch { }
            Thread.Sleep(ms);
        }
    }

    static void SimDataBridgeTests()
    {
        Console.WriteLine("== 2. simData SANS trame SimBridge : reste sur FSUIPC/XUIPC (MSFS inchange) ==");
        var sd = new simData("https://skywings.ovh/", TestPort);
        Thread.Sleep(400); // laisse le récepteur UDP demarrer (aucune trame recue)
        Check(!sd.IsSimBridgeActive, "sans trame : IsSimBridgeActive == false");
        Check(!sd.UsingBridge, "sans trame : UsingBridge == false (mode auto) -> FSUIPC/XUIPC, rien ne change");

        Console.WriteLine("== 3. AVEC trames SimBridge : pont actif en auto, stall avec guard au sol ==");
        using var tx = new UdpClient();
        var dest = new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, TestPort);
        bool stop = false;
        // phase 1 : au sol, faux stall (alpha wrappe, flag parasite) -> GetStallWarning doit etre 0
        var th = new Thread(() => SendLoop(tx, dest, () => Frame(1, 0.0, 1, 179.1), 100, ref stop)) { IsBackground = true };
        th.Start();
        Thread.Sleep(1200); // laisse arriver quelques trames
        Check(sd.IsSimBridgeActive, "avec trames : IsSimBridgeActive == true");
        Check(sd.UsingBridge, "mode auto + trames : UsingBridge == true (pont actif)");
        Check(sd.GetStallWarning() == 0, "au sol avec stall brut=1 (alpha=179) : GetStallWarning == 0 (guard)");
        stop = true; th.Join(500);

        // phase 2 : en vol, vrai stall -> 1
        stop = false;
        th = new Thread(() => SendLoop(tx, dest, () => Frame(0, 68.0, 1, 16.5), 100, ref stop)) { IsBackground = true };
        th.Start();
        Thread.Sleep(1200);
        Check(sd.GetStallWarning() == 1, "en vol avec stall=1 : GetStallWarning == 1");
        stop = true; th.Join(500);

        Console.WriteLine("== 4. Mode 'fsuipc' force : meme avec trames, on reste sur FSUIPC (protection MSFS) ==");
        stop = false;
        th = new Thread(() => SendLoop(tx, dest, () => Frame(0, 68.0, 1, 16.5), 100, ref stop)) { IsBackground = true };
        th.Start();
        Thread.Sleep(800);
        sd.SetSimConnector("fsuipc");
        Check(sd.IsSimBridgeActive, "trames reçues : IsSimBridgeActive == true");
        Check(!sd.UsingBridge, "mode fsuipc force : UsingBridge == false malgre les trames");
        stop = true; th.Join(500);

        sd.SetSimConnector("auto");
    }

    // ---------------------------------------------------------------- FlightEventsLog
    static SimAddonPlugin.situation Sit(int onGround, byte stall, byte over, double ias, uint flaps, bool anyFiring, bool anyCut)
    {
        var s = new SimAddonPlugin.situation();
        s.timestamp = new DateTime(2026, 11, 14, 15, 19, 52);
        s.onGround = (short)onGround;
        s.stallWarning = stall;
        s.overSpeedWarning = over;
        s.airSpeed = ias;
        s.flapsPosition = flaps;
        s.isAtLeastOneEngineFiring = anyFiring;
        s.isAnyEngineCut = anyCut;
        return s;
    }

    static void FlightEventsTests()
    {
        Console.WriteLine("== 5. FlightEventsLog : transitions moteurs / stall / overspeed ==");
        var log = new FlightEventsLog();
        log.Update(Sit(1, 0, 0, 0, 0, false, false), new[] { 0 });
        log.Update(Sit(1, 0, 0, 0, 0, true, false), new[] { 1 });
        Check(log.Events.Count == 1 && log.Events[0].Text.Contains("Démarrage"), "démarrage moteurs détecté");
        log.Update(Sit(0, 0, 0, 120, 0, true, false), new[] { 1 });
        log.Update(Sit(0, 0, 0, 110, 0, false, true), new[] { 0 });
        Check(log.Events.Any(e => e.Text.Contains("Coupure moteur 1")), "coupure moteur 1 en vol détectée");
        log.Update(Sit(0, 0, 0, 115, 0, true, false), new[] { 1 });
        Check(log.Events.Any(e => e.Text.Contains("Redémarrage moteur 1")), "redémarrage moteur 1 détecté");
        log.Update(Sit(0, 1, 0, 48, 0, true, false), new[] { 1 });
        Check(log.Events.Any(e => e.Text.Contains("Décrochage") && e.Text.Contains("48") && e.Text.Contains("lisse")), "stall lisse Vs=48 kt détecté");
        log.Update(Sit(0, 0, 0, 60, 0, true, false), new[] { 1 });
        log.Update(Sit(0, 1, 0, 42, 16383, true, false), new[] { 1 });
        Check(log.Events.Any(e => e.Text.Contains("volets sortis") && e.Text.Contains("42")), "stall volets sortis Vs=42 kt détecté");
        log.Update(Sit(0, 0, 1, 210, 0, true, false), new[] { 1 });
        Check(log.Events.Any(e => e.Text.Contains("Overspeed")), "overspeed détecté en vol");
        Check(System.Text.RegularExpressions.Regex.IsMatch(log.Events[0].ToDisplayString(), @"^\d{2}/\d{2}/\d{4} \d{2}:\d{2} — "), "timestamp au format JJ/MM/AAAA HH:mm (heure locale réelle)");

        var log2 = new FlightEventsLog();
        log2.Update(Sit(1, 0, 0, 0, 0, true, false), new[] { 1 });
        log2.Update(Sit(1, 1, 0, 0, 0, true, false), new[] { 1 });
        Check(!log2.Events.Any(e => e.Text.Contains("Décrochage")), "pas de stall enregistré au sol");

        var alerts = log.GetActiveAlerts(Sit(0, 1, 1, 200, 0, true, true));
        Check(alerts.Contains("STALL") && alerts.Contains("OVERSPEED") && alerts.Contains("COUPURE MOTEUR"), "alertes en cours STALL+OVERSPEED+COUPURE MOTEUR");

        // fallback FSUIPC (engRunning == null) via agrégats
        var log3 = new FlightEventsLog();
        log3.Update(Sit(1, 0, 0, 0, 0, false, false), null);
        log3.Update(Sit(1, 0, 0, 0, 0, true, false), null);
        log3.Update(Sit(0, 0, 0, 120, 0, true, false), null);
        log3.Update(Sit(0, 0, 0, 110, 0, true, true), null);
        Check(log3.Events.Any(e => e.Text == "Démarrage moteurs") && log3.Events.Any(e => e.Text == "Coupure moteur"), "fallback FSUIPC : démarrage + coupure via agrégats");

        string block = log.ToCommentBlock();
        Check(block.StartsWith("Événements du vol :") && block.Contains("Décrochage") && block.Contains("Overspeed")
            && block.Split('\n').Count(l => l.Contains(" — ")) == log.Events.Count,
            "ToCommentBlock : en-tête + une ligne horodatée par événement");
        Check(new FlightEventsLog().ToCommentBlock() == string.Empty, "ToCommentBlock : vide si aucun événement");
    }

    // ---------------------------------------------------------------- FlightPerfs note
    static void FlightNoteTests()
    {
        Console.WriteLine("== 6. FlightPerfs : note de vol, vol de contrôle exclu de l'estimation ==");
        var fp = new FlightPerfs();
        fp.stallWarning = true;
        fp.engineCut = true;
        fp.overspeed = true;
        Check(fp.getFlightNote() < 10, "vol classique avec stall+overspeed : note < 10");
        Check(fp.getFlightNote(true) == 10, "vol de contrôle (même avec stall/coupure) : note = 10");
        var fp2 = new FlightPerfs();
        Check(fp2.getFlightNote() == 10 && fp2.getFlightNote(true) == 10, "vol clean : note = 10 dans les deux cas");
    }

    // ---------------------------------------------------------------- Mission.ParDefaut
    // Section 7 retirée le 04/12/2026 : plus de mission par défaut au lancement (JF).
    // Remplacée par Mission.Initiale, testée dans AccueilMissionTests (section 29).

    // ---------------------------------------------------------------- GPSRecorder
    static void GPSRecorderTests()
    {
        Console.WriteLine("== 8. GPSRecorder : rejet des positions invalides (regression trace GPS en ligne droite) ==");
        var rec = new GPSRecorder();
        // Point quasi (0,0) envoye par le pont quand X-Plane est au menu (vol 39332, 15/11/2026)
        rec.AddPoint(0.0004074437048703452, 0.013974497317858605, 3.83, DateTime.Now);
        Check(rec.GPSPoints.Count == 0, "point quasi (0,0) rejete (pont SimBridge au menu X-Plane, vol 39332)");
        rec.AddPoint(0.0, 0.0, 0.0, DateTime.Now);
        Check(rec.GPSPoints.Count == 0, "point exactement (0,0) rejete");
        rec.AddPoint(0.5, 0.5, 100.0, DateTime.Now);
        Check(rec.GPSPoints.Count == 0, "point dans le carre 1°x1° autour de (0,0) rejete (ocean, aucun aeroport)");
        rec.AddPoint(91.0, 10.0, 0.0, DateTime.Now);
        rec.AddPoint(10.0, 181.0, 0.0, DateTime.Now);
        rec.AddPoint(double.NaN, 10.0, 0.0, DateTime.Now);
        Check(rec.GPSPoints.Count == 0, "lat>90, lon>180 et NaN rejetes");
        // points valides acceptes, y compris proches de l'equateur / meridien de Greenwich
        rec.AddPoint(43.579725641469494, 3.959425440653446, 24.5, DateTime.Now);
        rec.AddPoint(0.5, 5.0, 100.0, DateTime.Now);   // golfe de Guinee cote ouest-africaine : hors du carre
        rec.AddPoint(-2.0, 0.03, 200.0, DateTime.Now); // traverse l'equateur pres de Greenwich : OK
        Check(rec.GPSPoints.Count == 3, "points valides acceptes (y compris proches de 0°N/0°E mais hors carre)");
        // la trace optimisee ne recree pas de point invalide
        rec.OptimizeTraceRamerDouglasPeucker(0.0001);
        Check(rec.GPSPoints.All(p => !(Math.Abs(p.Lat) < 1.0 && Math.Abs(p.Long) < 1.0)), "apres RDP : aucun point du carre (0,0) dans la trace");
        Check(System.Text.Json.JsonSerializer.Deserialize<List<GPSPoint>>(rec.GetTraceJSON()).Count == rec.GPSPoints.Count, "GetTraceJSON serialise la trace filtree");
    }

    // ---------------------------------------------------------------- Mission après changement d'avion
    static void MissionChangementAvionTests()
    {
        Console.WriteLine("== 9. Mission.ApresChangementAvion : reset de la mission de contrôle quand l'immat change pour un avion normal ==");
        var missions = new List<Mission>
        {
            new Mission { Libelle = "Op Liner", Active = 1, EstControle = 0, TypesAutorises = "Liner" },
            new Mission { Libelle = "Mission De Contrôle", Active = 1, EstControle = 1, TypesAutorises = "*" },
            new Mission { Libelle = "Loisir", Active = 1, EstControle = 0, TypesAutorises = "*" },
        };
        var controle = missions[1];
        var avionControle = new Avion { Immat = "OK-PRW", ControleAFaire = 1 };
        var avionNormal = new Avion { Immat = "F-GRHU", ControleAFaire = 0 };

        var r1 = Mission.ApresChangementAvion(controle, avionNormal, missions);
        Check(r1 == null, "mission contrôle + nouvel avion normal -> aucune mission (« Choisir votre mission », JF 04/12)");
        var r2 = Mission.ApresChangementAvion(controle, avionControle, missions);
        Check(r2 != null && r2.EstControle == 1, "mission contrôle + avion encore en attente de contrôle -> inchangée");
        var r3 = Mission.ApresChangementAvion(missions[0], avionNormal, missions);
        Check(r3 != null && r3.Libelle == "Op Liner", "mission normale + avion normal -> inchangée");
        Check(Mission.ApresChangementAvion(null, avionNormal, missions) == null, "aucune mission courante -> null (rien ne change)");
        var r5 = Mission.ApresChangementAvion(controle, null, missions);
        Check(r5 == null, "mission contrôle + avion null -> aucune mission");
    }

    // ---------------------------------------------------------------- Fieldset vol de contrôle (SaveFlightDialog)
    static void ChampControleActifTests()
    {
        Console.WriteLine("== 10. SaveFlightDialog.ChampControleActif : fieldset dégrisé uniquement pour une immat concernée + mission contrôle ==");
        Check(SaveFlightDialog.ChampControleActif(true, true), "mission contrôle + immat ControleAFaire=1 -> dégrisé");
        Check(!SaveFlightDialog.ChampControleActif(true, false), "mission contrôle + immat normale -> grisé");
        Check(!SaveFlightDialog.ChampControleActif(false, true), "mission normale + immat concernée -> grisé");
        Check(!SaveFlightDialog.ChampControleActif(false, false), "mission normale + immat normale -> grisé");
    }

    // ---------------------------------------------------------------- Page du navigateur après connexion (SiteConnection)
    static void PageConnexionTests()
    {
        Console.WriteLine("== 11. SiteConnection.BuildLoginSuccessHtml : logo, icône, photo, adresse du site protégée ==");
        string h = SiteConnection.BuildLoginSuccessHtml("https://skywings.ovh/", 0);
        Check(h.Contains("src=\"https://skywings.ovh/assets/images/logo.png\""), "logo du site");
        Check(h.Contains("rel=\"icon\"") && h.Contains("https://skywings.ovh/assets/images/favicon-16x16.png"), "icône d'onglet");
        Check(h.Contains("class=\"photo\" src=\"https://skywings.ovh/assets/images/A319.jpg\""), "photo d'avion (tirage 0)");
        Check(SiteConnection.BuildLoginSuccessHtml("https://skywings.ovh/", 1).Contains("Toliss%20A321.jpg"), "nom de photo avec espace encodé");
        Check(SiteConnection.BuildLoginSuccessHtml("https://skywings.ovh/", -7).Contains("class=\"photo\""), "tirage négatif sans erreur");
        Check(h.Contains("Connexion réussie") && h.Contains("revenir à SimAddon"), "message conservé");
        Check(SiteConnection.BuildLoginSuccessHtml("https://skywings.ovh", 0).Contains("https://skywings.ovh/assets/images/logo.png"), "adresse sans / final");
        Check(SiteConnection.BuildLoginSuccessHtml("https://exemple.test/skywings/", 0).Contains("https://exemple.test/skywings/assets/images/logo.png"), "site en sous-dossier");
        string sansSite = SiteConnection.BuildLoginSuccessHtml("", 0);
        Check(!sansSite.Contains("<img") && !sansSite.Contains("rel=\"icon\"") && sansSite.Contains("Connexion réussie"), "adresse vide : page sans image");
        Check(!SiteConnection.BuildLoginSuccessHtml("javascript:alert(1)", 0).Contains("javascript:"), "adresse non http refusée");
        string piege = SiteConnection.BuildLoginSuccessHtml("https://a.test/\"><script>x</script>/", 0);
        Check(!piege.Contains("<script") && !piege.Contains("\"><s") && !piege.Contains("x</"), "pas d'injection HTML par l'adresse du site");
    }

    // ---------------------------------------------------------------- Durée sans pause (flight_time_seconds)
    static void FlightTimeTests()
    {
        Console.WriteLine("== 12. Durée du vol sans les pauses (S-23) ==");
        var d = new DateTime(2026, 11, 27, 10, 0, 0);
        Check(FlightTimeCalc.FlightSecondsWithoutPause(d, d.AddHours(1), TimeSpan.Zero) == 3600, "1 h sans pause -> 3600 s");
        Check(FlightTimeCalc.FlightSecondsWithoutPause(d, d.AddHours(1), TimeSpan.FromMinutes(10)) == 3000, "1 h dont 10 min de pause -> 3000 s");
        Check(FlightTimeCalc.FlightSecondsWithoutPause(d, d.AddSeconds(3725), TimeSpan.Zero) == 3725, "secondes gardées (le site les perdait)");
        Check(FlightTimeCalc.FlightSecondsWithoutPause(d, d.AddSeconds(100.6), TimeSpan.Zero) == 101, "arrondi à la seconde");
        var nuit = new DateTime(2026, 11, 27, 23, 30, 0);
        Check(FlightTimeCalc.FlightSecondsWithoutPause(nuit, new DateTime(2026, 11, 27, 0, 30, 0), TimeSpan.Zero) == 3600, "arrivée avant le départ (heures modifiées, même date) -> lendemain");
        Check(FlightTimeCalc.FlightSecondsWithoutPause(nuit, nuit.AddHours(1), TimeSpan.Zero) == 3600, "vol de nuit avec les vraies dates");
        Check(FlightTimeCalc.FlightSecondsWithoutPause(d, d.AddHours(1), TimeSpan.FromHours(2)) == null, "pause plus longue que le vol -> pas de champ");
        Check(FlightTimeCalc.FlightSecondsWithoutPause(d, d.AddHours(1), TimeSpan.FromMinutes(-5)) == 3600, "pause négative ignorée");
        Check(FlightTimeCalc.FlightSecondsWithoutPause(DateTime.UnixEpoch, d, TimeSpan.Zero) == null, "départ non détecté -> pas de champ");
        Check(FlightTimeCalc.FlightSecondsWithoutPause(d, d.AddDays(2), TimeSpan.Zero) == null, "plus d'une journée -> pas de champ");
        Check(FlightTimeCalc.TotalPause(TimeSpan.FromMinutes(5), false, DateTime.MinValue, d) == TimeSpan.FromMinutes(5), "pauses terminées seules");
        Check(FlightTimeCalc.TotalPause(TimeSpan.FromMinutes(5), true, d, d.AddMinutes(3)) == TimeSpan.FromMinutes(8), "pause en cours à la fin du vol comptée");
        Check(FlightTimeCalc.TotalPause(TimeSpan.Zero, true, d.AddMinutes(1), d) == TimeSpan.Zero, "début de pause après la fin : ignoré");
        var f = System.Text.Json.JsonSerializer.Deserialize<Flight>("{\"immatriculation\":\"F-TEST\"}");
        Check(f != null && f.pauseSeconds == 0, "ancien carnet local sans pauseSeconds : 0");
    }

    // ---------------------------------------------------------------- Corrections de l'audit du 27/11 (S-01, S-06, S-32)
    static void CorrectionsAuditTests()
    {
        Console.WriteLine("== 13. Réponse du site, heures envoyées, fréquences COM1 ==");
        // S-01 : vol rejeté
        Check(simData.InterpretFlightResponse(200, "{\"status\":\"success\",\"message\":\"Thank you\"}").Item1, "HTTP 200 + success -> accepté");
        var rej = simData.InterpretFlightResponse(200, "{\"status\":\"error\",\"message\":\"Vol doublon\"}");
        Check(!rej.Item1 && rej.Item2 == "Vol doublon", "HTTP 200 + error (ancien site) -> refusé avec le motif");
        var r422 = simData.InterpretFlightResponse(422, "{\"status\":\"error\",\"message\":\"Heure illisible\"}");
        Check(!r422.Item1 && r422.Item2 == "Heure illisible", "HTTP 422 -> refusé avec le motif");
        Check(!simData.InterpretFlightResponse(401, "{\"status\":\"error\",\"message\":\"Session\"}").Item1, "HTTP 401 -> refusé");
        Check(!simData.InterpretFlightResponse(500, "").Item1, "HTTP 500 sans corps -> refusé, sans exception");
        var html = simData.InterpretFlightResponse(200, "<html><body>Maintenance</body></html>");
        Check(!html.Item1 && html.Item2.Contains("local flightbook"), "page HTML (maintenance) -> refusé, vol gardé en local");
        Check(!simData.InterpretFlightResponse(200, "{\"message\":\"ok\"}").Item1, "status absent -> refusé");

        // S-06 : heure envoyée indépendante de la langue de Windows
        var saved = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            var t = new DateTime(2026, 11, 27, 14, 30, 59);
            foreach (var c in new[] { "en-US", "fr-CA", "fi-FI", "ko-KR", "fr-FR" })
            {
                System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo(c);
                Check(SaveFlightDialog.FormatFlightTime(t) == "14:30", "heure en " + c + " -> 14:30");
            }
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("en-US");
            Check(SaveFlightDialog.FormatFlightTime(new DateTime(2026, 11, 27, 0, 5, 0)) == "00:05", "minuit et 5 en en-US -> 00:05 (pas 12:05 AM)");
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = saved;
        }

        // S-32 : toutes les fréquences au pas de 25 kHz, passées en float comme le fait le plugin Comm
        int decal = 0;
        for (int khz = 118000; khz < 137000; khz += 25)
        {
            float f = khz / 1000f;
            short bcd = simData.FrequencyToBcd(f);
            int lu = ((bcd >> 12) & 0xF) * 1000 + ((bcd >> 8) & 0xF) * 100 + ((bcd >> 4) & 0xF) * 10 + (bcd & 0xF);
            if (lu != (khz - 100000) / 10) decal++;
        }
        Check(decal == 0, $"760 fréquences 118.000-136.975 : aucune décalée (avant : 152), décalées = {decal}");
        Check(simData.FrequencyToBcd(121.5f) == 0x2150, "121.500 -> 0x2150");
        Check(simData.FrequencyToBcd(118.1f) == 0x1810, "118.100 -> 0x1810 (avant : 0x1809)");
        Check(simData.FrequencyToBcd(122.8f) == 0x2280, "122.800 (UNICOM) -> 0x2280");
        Check(simData.FrequencyToBcd(136.975f) == 0x3697, "136.975 -> 0x3697 (25 kHz abandonnés, normal pour 0x311A)");
    }

    // ---------------------------------------------------------------- S-03 à S-05 note et remise à zéro
    static void NoteRemiseAZeroTests()
    {
        Console.WriteLine("== 15. Note de vol : crash en vol de contrôle, remise à zéro entre deux vols (S-03 à S-05) ==");
        var c = new FlightPerfs { crashed = true };
        Check(c.getFlightNote(true) == 1, "S-03 : crash pendant un vol de contrôle -> note 1 (avant : 10)");
        var r = new FlightPerfs { overRunwayCrashed = true };
        Check(r.getFlightNote(true) == 2, "S-03 : sortie de piste pendant un vol de contrôle -> note 2");
        var ok = new FlightPerfs { stallWarning = true, engineCut = true };
        Check(ok.getFlightNote(true) == 10, "S-03 : vol de contrôle sans crash -> toujours 10");

        var fp = new FlightPerfs { flapsDownSpeed = 160, gearDownSpeed = 170 };
        Check(fp.getFlightNote() == 8, "train et volets trop rapides -> 8");
        fp.reset();
        Check(fp.flapsDownSpeed == 0 && fp.gearDownSpeed == 0, "S-04 : reset efface les vitesses de sortie train et volets");
        Check(fp.getFlightNote() == 10, "S-04 : vol suivant propre -> 10 (avant : 8 jusqu'au redémarrage)");

        var perfs = new FlightPerfs { stallWarning = true, engineCut = true, overspeed = true, crashed = true };
        perfs.landingVSpeed = -700;
        var gps = new GPSRecorder();
        gps.AddPoint(43.58, 3.96, 24.5, DateTime.Now);
        var evts = new FlightEventsLog();
        evts.Update(Sit(1, 0, 0, 0, 0, false, false), new[] { 0 });
        evts.Update(Sit(1, 0, 0, 0, 0, true, false), new[] { 1 });
        var param = new FlightParamsRecorder();
        param.GetRecordedFlightParams().Add(new FLightParamsSample());
        bool avant = gps.GPSPoints.Count == 1 && evts.Events.Count == 1 && param.GetRecordedFlightParams().Count == 1;
        FlightRecCtrl.EffacerEnregistrementsDuVol(perfs, gps, evts, param);
        Check(avant, "préparation : un point GPS, un événement, un échantillon enregistrés");
        Check(!perfs.stallWarning && !perfs.engineCut && !perfs.overspeed && !perfs.crashed && perfs.landingVSpeed == 0,
              "S-05 : décrochage, arrêt moteur, overspeed, crash et VS du vol précédent effacés");
        Check(gps.GPSPoints.Count == 0, "S-05 : trace GPS du vol précédent effacée");
        Check(evts.Events.Count == 0, "S-05 : événements du vol précédent effacés");
        Check(param.GetRecordedFlightParams().Count == 0, "S-05 : paramètres enregistrés effacés");
    }

    // ---------------------------------------------------------------- S-37 chargeur de plugins
    abstract class PluginAbstrait : FlightRecCtrl { }
    class PluginAvecParametre : FlightRecCtrl { public PluginAvecParametre(int x) { } }
    class PluginGenerique<T> : FlightRecCtrl { }

    static void ChargeurPluginsTests()
    {
        Console.WriteLine("== 14. S-37 : le chargeur n'instancie que les vrais plugins ==");
        Check(SimAddonPlugin.PluginTypes.EstUnPlugin(typeof(FlightRecCtrl)), "FlightRecCtrl (vrai plugin) : retenu");
        Check(!SimAddonPlugin.PluginTypes.EstUnPlugin(typeof(FlightPerfs)), "classe utilitaire (FlightPerfs) : ignorée, pas instanciée");
        Check(!SimAddonPlugin.PluginTypes.EstUnPlugin(typeof(string)), "type d'une dépendance (string) : ignoré");
        Check(!SimAddonPlugin.PluginTypes.EstUnPlugin(typeof(SimAddonPlugin.ISimAddonPluginCtrl)), "l'interface elle-même : ignorée");
        Check(!SimAddonPlugin.PluginTypes.EstUnPlugin(typeof(PluginAbstrait)), "plugin abstrait : ignoré");
        Check(!SimAddonPlugin.PluginTypes.EstUnPlugin(typeof(PluginAvecParametre)), "plugin sans constructeur vide : ignoré");
        Check(!SimAddonPlugin.PluginTypes.EstUnPlugin(typeof(PluginGenerique<>)), "plugin générique ouvert : ignoré");
        Check(!SimAddonPlugin.PluginTypes.EstUnPlugin(null), "null : ignoré (pas d'exception)");
    }

    static int Main()
    {
        DemarrerChienDeGarde();
        DiagFenetres.DesactiverSaisieWindows();
        DiagFenetres.Echec = texte => Check(false, texte);
        // Une exception levée dans le traitement d'un message de fenêtre (fermeture d'un formulaire, peinture...) ouvre la
        // boîte « Microsoft .NET » de WinForms et attend un clic que personne ne donne sur la CI (diagnostic du 22/12/2026 :
        // c'était le blocage de la section 26). On la fait remonter : elle est écrite dans le journal et la suite s'arrête.
        System.Windows.Forms.Application.SetUnhandledExceptionMode(System.Windows.Forms.UnhandledExceptionMode.ThrowException);
        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
        {
            Console.WriteLine();
            Console.WriteLine("FAIL — EXCEPTION NON GÉRÉE (dernier test passé : " + _dernierTest + ") : " + e.ExceptionObject);
            Console.Out.Flush();
            Environment.Exit(4);
        };
        Console.WriteLine("Tests SimAddon (poc/simbridge-client) — port UDP de test : " + TestPort);
        if (Environment.GetEnvironmentVariable("SIMADDON_SECTION_47_SEULE") == "1")
        {
            // essai rapide de la section 47 (testeur) : ne remplace pas la suite complète du hook pre-push
            VolNormalNonRegressionTests.Run(Check);
            Console.WriteLine(_fails == 0 ? $"PASS — {_total}/{_total} tests OK (section 47 seule)" : $"FAIL — {_fails}/{_total} en echec (section 47 seule)");
            return _fails == 0 ? 0 : 1;
        }
        LocalPlanesDBTests();
        SimDataBridgeTests();
        FlightEventsTests();
        FlightNoteTests();
        GPSRecorderTests();
        MissionChangementAvionTests();
        ChampControleActifTests();
        PageConnexionTests();
        FlightTimeTests();
        CorrectionsAuditTests();
        ChargeurPluginsTests();
        NoteRemiseAZeroTests();
        FuelPlannerTests.Run(Check);
        FuelTesteurTests.Run(Check); FuelInterfaceTests.Run(Check);
        AccueilMissionTests.Run(Check); AcarsMissionParcoursTests.Run(Check); IndicatifParcoursTests.Run(Check);
        EnvoiGrosPorteurTests.Run(Check);
        StatutVolTests.Run(Check);
        FlotteAffichageTests.Run(Check);
        ConfirmationStallTests.Run(Check);
        VolControleEnchaineTests.Run(Check);
        FuelDegagementTests.Run(Check);
        ReservationMissionTests.Run(Check);
        VolNormalNonRegressionTests.Run(Check);
        Console.WriteLine();
        Console.WriteLine(_fails == 0 ? $"PASS — {_total}/{_total} tests OK" : $"FAIL — {_fails}/{_total} en echec");
        return _fails == 0 ? 0 : 1;
    }
}
