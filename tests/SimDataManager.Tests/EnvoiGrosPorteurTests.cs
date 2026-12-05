using System;
using System.Reflection;
using System.Windows.Forms;
using FlightRecPlugin;
using SimDataManager;

/// <summary>
/// Section 34 (05/12/2026) : vol de SKY0021 en A340-600 (OPQS -> WSSS) impossible à envoyer :
/// 102 662 kg de carburant au départ, alors que la fenêtre d'envoi plafonnait à 99 999
/// (« La valeur '102662' n'est pas valide pour 'Value' »), et la fenêtre ne s'ouvrait pas.
/// Le vrai SaveFlightDialog est construit et rempli comme le fait FlightRecCtrl.saveFlight().
/// </summary>
static class EnvoiGrosPorteurTests
{
    static int Port()
    {
        var env = Environment.GetEnvironmentVariable("SIMBRIDGE_TEST_PORT");
        return int.TryParse(env, out var p) ? p + 3 : 49198;
    }

    static string Remplir(double depFuel, double arrFuel, double cargo, out SaveFlightDialog dlg)
    {
        dlg = null;
        try
        {
            var sd = new simData("https://site.invalid/", Port());
            dlg = new SaveFlightDialog(new FlightRecCtrl(), sd);
            dlg.Cargo = cargo;
            dlg.DepartureFuel = depFuel;
            dlg.ArrivalFuel = arrFuel;
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("== 34. Fenêtre d'envoi : gros porteurs (carburant et charge au-delà de 99 999 kg) ==");

        // valeurs exactes de l'écran de SKY0021 (05/12/2026)
        string err = Remplir(102662.00, 37082.00, 73578.41, out var d);
        check(err == null, "34a A340-600 de SKY0021 (102 662 kg au départ) : la fenêtre se remplit sans exception" + (err == null ? "" : " | " + err));
        if (d != null && err == null)
        {
            check(Math.Abs(d.DepartureFuel - 102662) < 0.01, "34b carburant au départ envoyé tel quel (102 662)");
            check(Math.Abs(d.ArrivalFuel - 37082) < 0.01, "34c carburant à l'arrivée envoyé tel quel (37 082)");
            check(Math.Abs(d.Cargo - 73578.41) < 1, "34d charge envoyée telle quelle (73 578)");
        }
        d?.Dispose();

        // A380 plein (~254 t) et charge d'un cargo lourd (An-124 ~150 t)
        err = Remplir(254000, 20000, 150000, out d);
        check(err == null, "34e A380 plein (254 000 kg) et charge de 150 000 kg : pas d'exception" + (err == null ? "" : " | " + err));
        if (d != null && err == null)
        {
            check(Math.Abs(d.DepartureFuel - 254000) < 0.01, "34f 254 000 kg gardés");
            check(Math.Abs(d.Cargo - 150000) < 1, "34g 150 000 kg de charge gardés");
        }
        d?.Dispose();

        // valeur aberrante lue au simulateur : la fenêtre doit quand même s'ouvrir (le pilote corrige à la main)
        err = Remplir(5000000, 1000, 0, out d);
        check(err == null, "34h valeur aberrante (5 000 000 kg) : la fenêtre s'ouvre quand même" + (err == null ? "" : " | " + err));
        if (d != null && err == null)
            check(Math.Abs(d.DepartureFuel - 999999) < 0.01, "34h2 valeur aberrante ramenée au plafond de 999 999 kg (visible par le pilote avant l'envoi)");
        d?.Dispose();
        err = Remplir(double.NaN, -3, double.NaN, out d);
        check(err == null, "34i NaN et négatif lus au simulateur : pas d'exception" + (err == null ? "" : " | " + err));
        if (d != null && err == null)
            check(d.ArrivalFuel == 0 && d.DepartureFuel == 0, "34j NaN et négatif ramenés à 0");
        d?.Dispose();
    }
}
