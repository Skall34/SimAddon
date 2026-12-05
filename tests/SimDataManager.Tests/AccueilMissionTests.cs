using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using FlightRecPlugin;
using SimDataManager;

/// <summary>
/// Demandes de JF du 04/12/2026, avant la livraison groupée de SimAddon :
///  - page d'accueil (navigateur) : la carte Simulateur affichait « SimAddon v1.0.0+8c93266d59... »
///    (version informative du SDK + hash du commit) au lieu de la version du titre ;
///  - carte Avion : la ligne « UI : ... » est retirée ;
///  - ACARS : plus de mission par défaut (c'était « Convoyage », première par ordre alphabétique) ;
///    la combo affiche « Choisir votre mission ». Exceptions conservées : ligne régulière
///    (réservation acceptée) et vol de contrôle (avion ControleAFaire=1).
/// </summary>
static class AccueilMissionTests
{
    public static void Run(Action<bool, string> check)
    {
        PageAccueil(check);
        MissionAuLancement(check);
        PlaceholderMission(check);
        Indicatif(check);
    }

    static string BuildHtml(SimAddon.WelcomePage.Data d) =>
        (string)typeof(SimAddon.WelcomePage).GetMethod("BuildHtml", BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, new object[] { d });

    // Appels par réflexion : le fichier compile aussi sur l'ancien code (rouge avant vert à l'exécution).
    static object Appel(Type t, string nom, params object[] args)
    {
        MethodInfo m = t.GetMethod(nom, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        if (m == null) throw new MissingMethodException(t.Name, nom);
        return m.Invoke(null, args);
    }
    static string VersionAffichee(Version v) => (string)Appel(typeof(SimAddon.WelcomePage), "VersionAffichee", v);
    static Mission Initiale(Avion a, List<Mission> l) => (Mission)Appel(typeof(Mission), "Initiale", a, l);

    static void Essai(Action<bool, string> check, string label, Func<bool> f)
    {
        try { check(f(), label); }
        catch (Exception ex) { check(false, label + " (exception : " + (ex.InnerException ?? ex).Message + ")"); }
    }

    static void PageAccueil(Action<bool, string> check)
    {
        Console.WriteLine("== 28. Page d'accueil : version lisible, pas de ligne UI dans la carte Avion ==");
        // Valeur réelle vue par JF sur un SimAddon de release (Application.ProductVersion)
        var d = new SimAddon.WelcomePage.Data
        {
            AppVersion = "1.0.0+8c93266d59789894704da595409f28",
            AircraftType = "C172",
            TailNumber = "F-GRHU",
        };
        // Ancien code : champ AircraftUiName rempli depuis SimBridge (nom X-Plane différent du type) ;
        // posé par réflexion s'il existe encore, pour que « pas de ligne UI » échoue sur l'ancien code.
        typeof(SimAddon.WelcomePage.Data).GetField("AircraftUiName")?.SetValue(d, "Cessna 172 SP Skyhawk");
        string h = BuildHtml(d);
        // Icône du site sur l'onglet du navigateur (JF, 04/12) : même fichier que la page de connexion
        check(h.Contains("<link rel='icon' type='image/png' href='https://skywings.ovh/assets/images/favicon-16x16.png'>"),
            "onglet : icône du site (favicon-16x16.png de skywings.ovh)");
        var dSansSlash = new SimAddon.WelcomePage.Data { SiteUrl = "https://skywings.ovh" };
        check(BuildHtml(dSansSlash).Contains("href='https://skywings.ovh/assets/images/favicon-16x16.png'"),
            "onglet : icône correcte aussi quand l'adresse du site n'a pas de / final");
        Essai(check, "onglet : pas d'icône si l'adresse du site est vide (sinon 404 sur file:///C:/assets toutes les 5 s)",
            () => !BuildHtml(new SimAddon.WelcomePage.Data { SiteUrl = "" }).Contains("rel='icon'"));
        Essai(check, "adresse du site absente (null) : la page se génère quand même, sans icône",
            () => !BuildHtml(new SimAddon.WelcomePage.Data { SiteUrl = null }).Contains("rel='icon'"));
        // Attributs entre apostrophes : une ' dans l'adresse ne doit pas fermer l'attribut
        string hq = BuildHtml(new SimAddon.WelcomePage.Data { SiteUrl = "https://exemple.test/a'b", Callsign = "TST0001" });
        check(!hq.Contains("a'b"), "adresse du site avec apostrophe : échappée partout (icône, liens)");
        check(hq.Contains("href='https://exemple.test/a&#39;b/pages/documentation.php'"), "lien Documentation : adresse échappée");
        // Carte Position sans simulateur : texte d'attente, pas « 0.000000 / 0.000000 — alt 0 ft »
        string hp = BuildHtml(new SimAddon.WelcomePage.Data { SimConnected = false });
        check(!hp.Contains("0.000000 / 0.000000") && hp.Contains("En attente du simulateur"), "carte Position sans simulateur : « En attente du simulateur »");
        string hc = BuildHtml(new SimAddon.WelcomePage.Data { SimConnected = true, Lat = 43.5797, Lon = 3.9594, AltFt = 24, OnGround = true });
        check(hc.Contains("43.579700 / 3.959400") && hc.Contains("au sol"), "carte Position avec simulateur : coordonnées affichées");
        // Couleurs (option B choisie par JF le 04/12 sur l'aperçu) : contrastes >= 4,5
        check(hc.Contains(".card h2{font-size:12px;text-transform:uppercase;letter-spacing:1px;color:#5a6b7d;"), "titres des cartes #5a6b7d (5,5:1 sur blanc)");
        check(hc.Contains("footer{margin-top:24px;font-size:12px;color:#5a6b7d;"), "pied de page #5a6b7d (5,1:1)");
        check(hc.Contains(".links a{background:var(--blue);color:#fff;") && hc.Contains(".links a:hover{background:#002b57;}"), "boutons bleu marine du site (10,3:1)");
        check(hc.Contains(".badge{background:#fff;color:var(--blue);"), "pastille de l'indicatif blanche, texte bleu marine (10,3:1)");
        check(!h.Contains("+8c93266"), "carte Simulateur : pas de hash de commit après la version");
        check(h.Contains("SimAddon v1.0.0<"), "carte Simulateur : la version s'arrête au numéro");
        check(!h.Contains("UI :"), "carte Avion : plus de ligne « UI : »");
        check(h.Contains("C172 · F-GRHU"), "carte Avion : type et immatriculation toujours affichés");

        d.AppVersion = "2.4.1";
        check(BuildHtml(d).Contains("SimAddon v2.4.1<"), "version du titre (AssemblyVersion, 3 chiffres) affichée telle quelle");

        // Form1 doit passer la version du titre (AssemblyVersion, posée par la CI depuis le tag),
        // pas Application.ProductVersion qui reste à 1.0.0+hash en release.
        Essai(check, "VersionAffichee(2.4.1.0) = « 2.4.1 », comme le titre de la fenêtre", () => VersionAffichee(new Version(2, 4, 1, 0)) == "2.4.1");
        Essai(check, "VersionAffichee(null) = vide, pas d'exception", () => VersionAffichee(null) == "");
    }

    static readonly List<Mission> Missions = new List<Mission>
    {
        new Mission { Libelle = "Convoyage", Active = 1, EstControle = 0, TypesAutorises = "*" },
        new Mission { Libelle = "Lignes Régulières", Active = 2, EstControle = 0, TypesAutorises = "*" },
        new Mission { Libelle = "Loisir", Active = 1, EstControle = 0, TypesAutorises = "*" },
        new Mission { Libelle = "Mission De Contrôle", Active = 1, EstControle = 1, TypesAutorises = "*" },
    };

    static void MissionAuLancement(Action<bool, string> check)
    {
        Console.WriteLine("== 29. Mission au lancement de l'ACARS : aucune par défaut, sauf vol de contrôle ==");
        var normal = new Avion { Immat = "F-GRHU", ControleAFaire = 0 };
        var enControle = new Avion { Immat = "OK-PRW", ControleAFaire = 1 };
        Essai(check, "avion normal : aucune mission (plus de « Convoyage » par défaut)", () => Initiale(normal, Missions) == null);
        Essai(check, "aucun avion restauré : aucune mission", () => Initiale(null, Missions) == null);
        Essai(check, "avion en attente de contrôle : mission de contrôle posée", () => { var c = Initiale(enControle, Missions); return c != null && c.EstControle == 1; });
        Essai(check, "liste des missions pas encore chargée : null, pas d'exception", () => Initiale(enControle, null) == null);
        Essai(check, "avion en contrôle mais aucune mission de contrôle sur le site : aucune mission (pas de repli sur Convoyage)",
            () => Initiale(enControle, new List<Mission> { Missions[0] }) == null);
    }

    static void PlaceholderMission(Action<bool, string> check)
    {
        Console.WriteLine("== 30. Combo mission de l'ACARS : « Choisir votre mission » quand rien n'est choisi ==");
        FlightRecCtrl ctrl = null;
        try
        {
            ctrl = new FlightRecCtrl();
            var cb = (ComboBox)typeof(FlightRecCtrl).GetField("cbMission", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(ctrl);
            var draw = typeof(FlightRecCtrl).GetMethod("cbMission_DrawItem", BindingFlags.NonPublic | BindingFlags.Instance);
            cb.Items.AddRange(Missions.ToArray());
            cb.SelectedItem = null;

            check(cb.Text == "", "rien de choisi : le texte de la combo (envoyé au site) reste vide");

            int Encre(int index)
            {
                using (var bmp = new Bitmap(200, 20))
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.White);
                    var e = new DrawItemEventArgs(g, cb.Font, new Rectangle(0, 0, 200, 20), index,
                        DrawItemState.ComboBoxEdit, Color.Black, Color.White);
                    draw.Invoke(ctrl, new object[] { cb, e });
                    int n = 0;
                    for (int x = 0; x < bmp.Width; x++)
                        for (int y = 0; y < bmp.Height; y++)
                        {
                            Color p = bmp.GetPixel(x, y);
                            if (p.R < 200 || p.G < 200 || p.B < 200) n++;
                        }
                    return n;
                }
            }
            check(Encre(-1) > 20, "zone d'édition sans sélection : un texte est dessiné (« Choisir votre mission »)");
            check(Encre(0) > 20, "une mission de la liste : son libellé est toujours dessiné");

            // Combo focalisée (Tab) : Windows dessine la zone d'édition en Selected|Focus, fond
            // Highlight (bleu). L'invite doit y rester lisible (contraste >= 4,5).
            int Lisibles()
            {
                using (var bmp = new Bitmap(200, 26))
                using (var g = Graphics.FromImage(bmp))
                {
                    var e = new DrawItemEventArgs(g, cb.Font, new Rectangle(0, 0, 200, 26), -1,
                        DrawItemState.ComboBoxEdit | DrawItemState.Selected | DrawItemState.Focus, Color.Black, Color.White);
                    draw.Invoke(ctrl, new object[] { cb, e });
                    double L(Color c)
                    {
                        double f(int v) { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
                        return 0.2126 * f(c.R) + 0.7152 * f(c.G) + 0.0722 * f(c.B);
                    }
                    double lf = L(SystemColors.Highlight);
                    // Seuil : 4,5, ou le contraste du couple Highlight/HighlightText de Windows s'il est plus bas
                    // (bleu 0,120,215 par défaut : blanc à 4,49:1, aucun texte ne peut faire mieux ; 05/12/2026).
                    double lt = L(SystemColors.HighlightText);
                    double seuil = Math.Max(4.4, Math.Min(4.5, (Math.Max(lt, lf) + 0.05) / (Math.Min(lt, lf) + 0.05) - 0.01));
                    int n = 0;
                    for (int x = 0; x < bmp.Width; x++)
                        for (int y = 0; y < bmp.Height; y++)
                        {
                            double lp = L(bmp.GetPixel(x, y));
                            if ((Math.Max(lp, lf) + 0.05) / (Math.Min(lp, lf) + 0.05) >= seuil) n++;
                        }
                    return n;
                }
            }
            check(Lisibles() > 20, "combo focalisée sans mission : invite lisible sur le fond Highlight (contraste >= 4,5, ou celui du couple Windows Highlight/HighlightText, plancher 4,4)");
            Essai(check, "texte affiché : « Choisir votre mission »", () =>
                (string)typeof(FlightRecCtrl).GetField("TexteChoixMission", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).GetValue(null) == "Choisir votre mission");
        }
        catch (Exception ex)
        {
            check(false, "combo mission : exception " + (ex.InnerException ?? ex).Message);
        }
        finally
        {
            ctrl?.Dispose();
        }
    }

    static string Normalise(string saisie) => (string)Appel(typeof(FlightRecCtrl), "IndicatifNormalise", saisie);

    static void Indicatif(Action<bool, string> check)
    {
        Console.WriteLine("== 32. Indicatif : format contrôlé à « Apply » (cas réel du 02/12 : indicatif mal formé, 194 refus du site) ==");
        Essai(check, "« ts0001 » (une lettre oubliée, minuscules) : refusé", () => Normalise("ts0001") == null);
        Essai(check, "« tst0001 » : accepté et mis en majuscules (TST0001)", () => Normalise("tst0001") == "TST0001");
        Essai(check, "« TST0021 » : accepté tel quel", () => Normalise("TST0021") == "TST0021");
        Essai(check, "espaces autour (« TST0021 ») : retirés", () => Normalise("  TST0021 ") == "TST0021");
        Essai(check, "vide ou null : refusé, sans exception", () => Normalise("") == null && Normalise(null) == null);
        Essai(check, "« TST00211 » (5 chiffres) et « TST 0021 » : refusés", () => Normalise("TST00211") == null && Normalise("TST 0021") == null);
        Essai(check, "chiffres non latins (« TST٠٠٢١ ») : refusés", () => Normalise("TST٠٠٢١") == null);
    }
}
