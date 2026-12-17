using System.Drawing;
using System.Windows.Forms;

namespace FuelPlannerPlugin
{
    /// <summary>
    /// Champ texte avec une invite en grisé quand il est vide (ex. « optional »).
    /// PlaceholderText de WinForms dessine l'invite en gris système (109,109,109) : contraste 1,3
    /// sur le fond des champs de l'onglet, illisible. Ici l'invite a sa propre couleur.
    /// </summary>
    public class HintTextBox : TextBox
    {
        private const int WM_PAINT = 0x000F;

        public string Hint { get; set; } = "";
        public Color HintColor { get; set; } = FuelTheme.Hint;

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == WM_PAINT && TextLength == 0 && Hint.Length > 0)
            {
                using var g = CreateGraphics();
                PaintHint(g);
            }
        }

        /// <summary>Dessine l'invite si le champ est vide (séparé de WndProc pour être testé).</summary>
        internal void PaintHint(Graphics g)
        {
            if (TextLength > 0 || string.IsNullOrEmpty(Hint)) return;
            using var font = new Font(Font, FontStyle.Italic);
            // même retrait que le texte saisi (marge gauche du contrôle Edit)
            var rect = new Rectangle(1, 0, ClientSize.Width - 1, ClientSize.Height);
            TextRenderer.DrawText(g, Hint, font, rect, HintColor, BackColor,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }

        protected override void OnTextChanged(System.EventArgs e)
        {
            base.OnTextChanged(e);
            // l'invite apparaît ou disparaît : redessiner tout le champ
            Invalidate();
        }
    }
}
