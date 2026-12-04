using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using FlightRecPlugin;
using SimDataManager;

/// <summary>
/// Section 31 (testeur, 04/12/2026) : parcours réel dans le vrai contrôle FlightRecCtrl, hébergé
/// dans une fenêtre (handle créé, comme dans SimAddon), pas seulement Mission.Initiale :
/// lancement avec la dernière immat restaurée (RemplirComboMissions puis ApplyMissionInitiale,
/// comme init()), réservation acceptée ensuite, avion en attente de contrôle, et dessin de la
/// zone d'édition demandé par Windows (index -1) quand rien n'est choisi.
/// Appels par réflexion : le fichier compile aussi sur l'ancien code (rouge avant vert).
/// </summary>
static class AcarsMissionParcoursTests
{
    const BindingFlags I = BindingFlags.NonPublic | BindingFlags.Instance;

    static List<Mission> Missions() => new List<Mission>
    {
        new Mission { Libelle = "Convoyage", Active = 1, EstControle = 0, TypesAutorises = "*" },
        new Mission { Libelle = "Lignes Régulières", Active = 2, EstControle = 0, TypesAutorises = "*" },
        new Mission { Libelle = "Loisir", Active = 1, EstControle = 0, TypesAutorises = "*" },
        new Mission { Libelle = "Mission De Contrôle", Active = 1, EstControle = 1, TypesAutorises = "*" },
    };

    static int Port()
    {
        var env = Environment.GetEnvironmentVariable("SIMBRIDGE_TEST_PORT");
        return int.TryParse(env, out var p) ? p + 1 : 49196;
    }

    sealed class Banc : IDisposable
    {
        public FlightRecCtrl Ctrl; public ComboBox CbMission, CbImmat; public Form F;
        public Banc(Avion restaure)
        {
            Ctrl = new FlightRecCtrl();
            var sd = new simData("https://site.invalid/", Port());
            sd.missions.AddRange(Missions());
            sd.avions.Add(restaure);
            typeof(FlightRecCtrl).GetField("data", I).SetValue(Ctrl, sd);
            CbMission = (ComboBox)typeof(FlightRecCtrl).GetField("cbMission", I).GetValue(Ctrl);
            CbImmat = (ComboBox)typeof(FlightRecCtrl).GetField("cbImmat", I).GetValue(Ctrl);
            F = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000), ShowInTaskbar = false, Size = new Size(800, 700) };
            F.Controls.Add(Ctrl);
            F.Show();
            Application.DoEvents();
            // immat restaurée sans le filtre réseau des missions (CbImmat_SelectedIndexChanged)
            var h = (EventHandler)Delegate.CreateDelegate(typeof(EventHandler), Ctrl, "CbImmat_SelectedIndexChanged");
            CbImmat.SelectedIndexChanged -= h;
            CbImmat.Items.Add(restaure);
            CbImmat.SelectedItem = restaure;
            CbImmat.SelectedIndexChanged += h;
            typeof(FlightRecCtrl).GetMethod("RemplirComboMissions", I).Invoke(Ctrl, null);
            typeof(FlightRecCtrl).GetMethod("ApplyMissionInitiale", I).Invoke(Ctrl, null);
            Application.DoEvents();
        }
        public bool EstControle => (bool)typeof(FlightRecCtrl).GetProperty("MissionCouranteEstControle", I).GetValue(Ctrl);
        public void Dispose() { try { F.Close(); F.Dispose(); } catch { } }
    }

    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("== 31. ACARS réel (fenêtre) : lancement, réservation, vol de contrôle, dessin de la combo ==");

        try
        {
            using (var b = new Banc(new Avion { Immat = "F-TSTA", Type = "Monomoteur", ControleAFaire = 0 }))
            {
                check(b.CbMission.SelectedItem == null, "31a lancement, avion normal : aucune mission sélectionnée (avant : « Convoyage »)");
                check(b.CbMission.Text == "", "31a lancement, avion normal : texte mission vide (la boîte d'envoi demandera la mission)");
                check(!b.EstControle, "31a lancement, avion normal : pas en vol de contrôle");

                // Windows dessine la zone d'édition avec l'index -1 (hors écran : WM_PRINT via DrawToBitmap)
                var vus = new List<int>();
                b.CbMission.DrawItem += (s, e) => vus.Add(e.Index);
                using (var bmp = new Bitmap(b.CbMission.Width, b.CbMission.Height))
                    b.CbMission.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                check(vus.Contains(-1), "31b combo réelle, rien de choisi : Windows demande le dessin de la zone d'édition (index -1), où l'invite est dessinée");

                // réservation de ligne acceptée après le lancement : exception gardée
                typeof(FlightRecCtrl).GetField("reservationStatus", I).SetValue(b.Ctrl, ReservationMgr.ReservationStatus.Accepted);
                b.CbImmat.Enabled = false; // pas de filtre réseau des avions
                typeof(FlightRecCtrl).GetMethod("SelectMissionLignesRegulieres", I).Invoke(b.Ctrl, new object[] { "test" });
                check(b.CbMission.Text == "Lignes Régulières", "31c réservation acceptée : « Lignes Régulières » posée");
            }
        }
        catch (Exception ex) { check(false, "31a-c exception " + (ex.InnerException ?? ex).Message); }

        try
        {
            using (var b = new Banc(new Avion { Immat = "F-TSTC", Type = "Monomoteur", ControleAFaire = 1 }))
            {
                check(b.CbMission.SelectedItem is Mission m && m.EstControle == 1, "31d lancement, avion en contrôle : mission de contrôle sélectionnée");
                check(b.CbMission.Text == "Mission De Contrôle", "31d lancement, avion en contrôle : texte envoyé = mission de contrôle");
                check(b.EstControle, "31d lancement, avion en contrôle : vol de contrôle reconnu");
            }
        }
        catch (Exception ex) { check(false, "31d exception " + (ex.InnerException ?? ex).Message); }
    }
}
