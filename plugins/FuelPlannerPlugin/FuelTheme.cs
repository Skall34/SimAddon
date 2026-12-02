using System;
using System.Drawing;
using System.Windows.Forms;

namespace FuelPlannerPlugin
{
    /// <summary>
    /// Couleurs de l'onglet, reprises du thème sombre de SimAddon (Form1 : fond des onglets 37,37,38,
    /// barre d'état 0,122,204 ; Flight Recorder : orange 255,128,0). Toutes les couleurs sont posées
    /// explicitement : la fenêtre principale a son texte en blanc, qu'un contrôle hérite sinon
    /// (02/12/2026 : libellés blancs sur fond clair, illisibles).
    /// </summary>
    public static class FuelTheme
    {
        public static readonly Color Back = Color.FromArgb(37, 37, 38);
        public static readonly Color Field = Color.FromArgb(51, 51, 55);
        public static readonly Color Text = Color.FromArgb(230, 230, 230);
        public static readonly Color Muted = Color.FromArgb(170, 170, 170);
        public static readonly Color Section = Color.FromArgb(120, 170, 220);
        public static readonly Color Accent = Color.FromArgb(255, 140, 26);
        public static readonly Color Button = Color.FromArgb(0, 122, 204);
        public static readonly Color ButtonDisabled = Color.FromArgb(70, 70, 74);
        public static readonly Color Good = Color.FromArgb(110, 210, 110);
        public static readonly Color Bad = Color.FromArgb(255, 110, 110);
        public static readonly Color Warning = Color.FromArgb(255, 190, 90);
        public static readonly Color Line = Color.FromArgb(70, 70, 74);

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
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = Button;
            b.ForeColor = Color.White;
            b.UseVisualStyleBackColor = false;
            b.Cursor = Cursors.Hand;
            b.Padding = new Padding(6, 1, 6, 1);
            b.EnabledChanged += (s, e) => b.BackColor = b.Enabled ? Button : ButtonDisabled;
        }
    }
}
