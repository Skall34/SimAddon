using System;
using System.Drawing;
using System.Windows.Forms;

namespace FuelPlannerPlugin
{
    /// <summary>
    /// Couleurs de l'onglet. Fond bleu ardoise (choisi par JF le 03/12/2026 sur aperçu : le gris 37,37,38
    /// était « trop noir » ; chaque onglet de SimAddon a sa teinte : Recorder orange, Flight plan brun,
    /// Météo sarcelle). Textes secondaires éclaircis pour garder un contraste ≥ 4,5. Toutes les couleurs sont posées
    /// explicitement : la fenêtre principale a son texte en blanc, qu'un contrôle hérite sinon
    /// (02/12/2026 : libellés blancs sur fond clair, illisibles).
    /// </summary>
    public static class FuelTheme
    {
        public static readonly Color Back = Color.FromArgb(52, 73, 94);
        public static readonly Color Field = Color.FromArgb(74, 95, 116);
        public static readonly Color Text = Color.FromArgb(235, 235, 235);
        public static readonly Color Muted = Color.FromArgb(205, 205, 205);
        public static readonly Color Section = Color.FromArgb(175, 210, 245);
        public static readonly Color Accent = Color.FromArgb(255, 160, 60);
        public static readonly Color Button = Color.FromArgb(0, 122, 204);
        // un bouton plat désactivé ignore ForeColor : WinForms dessine son texte en ControlPaint.Dark(BackColor) ;
        // ce gris-bleu clair lui garde un contraste ≥ 4,5 (relecteur interface, 03/12/2026)
        public static readonly Color ButtonDisabled = Color.FromArgb(140, 158, 176);
        public static readonly Color Good = Color.FromArgb(140, 230, 140);
        public static readonly Color Bad = Color.FromArgb(255, 160, 160);
        public static readonly Color Warning = Color.FromArgb(255, 205, 120);
        public static readonly Color Line = Color.FromArgb(92, 113, 134);
        /// <summary>Invite d'un champ vide (« optional ») : plus pâle que le texte saisi, lisible sur Field (4,6).</summary>
        public static readonly Color Hint = Color.FromArgb(215, 215, 215);

        /// <summary>Rapport de contraste WCAG 2 entre deux couleurs (1 à 21 ; 4,5 minimum pour du texte).</summary>
        public static double Contrast(Color a, Color b)
        {
            double la = Luminance(a), lb = Luminance(b);
            return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
        }

        private static double Luminance(Color c)
        {
            static double Ch(int v)
            {
                double s = v / 255.0;
                return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
        }

        public static void Input(Control c)
        {
            c.BackColor = Field;
            c.ForeColor = Text;
            if (c is TextBox tb) tb.BorderStyle = BorderStyle.FixedSingle;
            if (c is NumericUpDown nud) nud.BorderStyle = BorderStyle.FixedSingle;
            if (c is ComboBox cb) cb.FlatStyle = FlatStyle.Flat;
        }

        public static void Flat(Button b)
        {
            b.FlatStyle = FlatStyle.Flat;
            // liseré clair : le bleu du bouton se détache peu du fond ardoise (contraste 2,1)
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = Section;
            b.BackColor = Button;
            b.ForeColor = Color.White;
            b.UseVisualStyleBackColor = false;
            b.Cursor = Cursors.Hand;
            b.Padding = new Padding(6, 1, 6, 1);
            b.EnabledChanged += (s, e) =>
            {
                b.BackColor = b.Enabled ? Button : ButtonDisabled;
                // désactivé, WinForms dessine le texte en ControlPaint.Dark(BackColor) quel que soit ForeColor :
                // on l'annonce tel quel pour que ForeColor dise la vérité
                b.ForeColor = b.Enabled ? Color.White : ControlPaint.Dark(ButtonDisabled);
            };
        }
    }
}
