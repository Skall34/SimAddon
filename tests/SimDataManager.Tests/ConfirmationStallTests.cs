using System;
using System.IO;
using FlightRecPlugin;
using SimDataManager;

/// <summary>
/// Section 43 (13/12/2026) : vol de contrôle de SKY0014 sur F-GNEO (X-Plane, SimBridge) envoyé
/// sans la case « Limite de décrochage effectuée (stall) » : l'alarme de l'avion n'a pas été vue
/// par SimBridge, le site a rejeté le vol (mails « vol rejeté »), le pilote a coché la case et renvoyé.
/// La fenêtre d'envoi demande maintenant confirmation avant d'envoyer un vol de contrôle sans la case.
/// </summary>
static class ConfirmationStallTests
{
    static int Port()
    {
        var env = Environment.GetEnvironmentVariable("SIMBRIDGE_TEST_PORT");
        return int.TryParse(env, out var p) ? p + 6 : 49201;
    }

    static SaveFlightDialog Fenetre(Avion avion, string mission)
    {
        var sd = new simData("https://site.invalid/", Port());
        sd.missions.Add(new Mission { Libelle = "Convoyage", Active = 1, EstControle = 0, TypesAutorises = "*" });
        sd.missions.Add(new Mission { Libelle = "Mission De Contrôle", Active = 1, EstControle = 1, TypesAutorises = "*" });
        sd.avions.Add(avion);
        var dlg = new SaveFlightDialog(new FlightRecCtrl(), sd);
        dlg.Planes = new System.Collections.Generic.List<string> { avion.Immat };
        dlg.Immat = avion.Immat;
        dlg.Mission = mission;
        return dlg;
    }

    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("== 43. Fenêtre d'envoi : vol de contrôle sans la case stall, confirmation avant l'envoi ==");

        // cas du 13/12 : avion en contrôle, mission de contrôle, case non cochée (décrochage non détecté)
        using (var d = Fenetre(new Avion { Immat = "F-GNEO", Type = "Liner", ControleAFaire = 1 }, "Mission De Contrôle"))
        {
            d.StallOk = false;
            check(d.StallAConfirmer(), "43a vol de contrôle, case stall non cochée : confirmation demandée avant l'envoi");
            d.StallOk = true;
            check(!d.StallAConfirmer(), "43b vol de contrôle, case stall cochée : pas de confirmation");
        }

        // vol normal : la case est grisée, aucune question
        using (var d = Fenetre(new Avion { Immat = "F-TSTA", Type = "Liner", ControleAFaire = 0 }, "Convoyage"))
        {
            check(!d.StallAConfirmer(), "43c vol normal : pas de confirmation");
        }

        string msg = SaveFlightDialog.MessageStallAConfirmer;
        check(msg.Contains("Limite de décrochage effectuée (stall)") && msg.Contains("refusera"),
            "43d le message nomme la case et dit que le site refusera le vol");

        // la question est posée dans le clic « Save », avant l'envoi au site
        string src = File.ReadAllText(Path.Combine(Racine(), "plugins", "FlightRecPlugin", "SaveFlightDialog.cs"));
        int clic = src.IndexOf("private async void btnSave_Click", StringComparison.Ordinal);
        int question = clic < 0 ? -1 : src.IndexOf("StallAConfirmer()", clic, StringComparison.Ordinal);
        int envoi = clic < 0 ? -1 : src.IndexOf("SendFlightDataToPhpAsync", clic, StringComparison.Ordinal);
        check(question > 0 && envoi > question, "43e btnSave_Click pose la question avant SendFlightDataToPhpAsync");
    }

    static string Racine()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "SimAddon.sln"))) dir = dir.Parent;
        return dir?.FullName ?? ".";
    }
}
