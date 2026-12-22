using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>
/// Diagnostic des blocages d'interface (22/12/2026) : liste les fenêtres du processus et l'état de chaque fil.
/// Sert au chien de garde de Tests.cs et au repère avant la fermeture de la fenêtre de la section 26
/// (la CI GitHub s'y bloque une fois sur deux, sans rien dire).
/// </summary>
static class DiagFenetres
{
    delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint dwThreadId, EnumWindowsProc lpfn, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr hWnd);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();

    /// <summary>Identifiant système du fil qui a appelé Marquer() : celui dont on veut connaître l'attente.</summary>
    public static uint FilSuivi;

    public static void Marquer() { FilSuivi = GetCurrentThreadId(); }

    [DllImport("imm32.dll")] static extern bool ImmDisableIME(uint idThread);
    [DllImport("imm32.dll")] static extern bool ImmDisableTextFrameService(uint idThread);

    /// <summary>
    /// Précaution des tests (22/12/2026) : coupe l'IME et le service de saisie de Windows (TSF, fenêtres « Default IME »
    /// et « MSCTFIME UI ») pour tous les fils du processus de test, à appeler avant la première fenêtre. Ils font des
    /// échanges de messages entre fils et entre processus à la fermeture d'une fenêtre ; sur la CI, la fermeture de la
    /// fenêtre de la section 26 s'est bloquée une fois sur deux. Sans effet sur SimAddon (le processus de test seul).
    /// </summary>
    public static void DesactiverSaisieWindows()
    {
        try { ImmDisableIME(0xFFFFFFFF); ImmDisableTextFrameService(0xFFFFFFFF); }
        catch (Exception ex) { Console.WriteLine("  ..   saisie Windows non désactivée : " + ex.Message); }
    }

    public static void Ecrire(string titre)
    {
        try
        {
            Console.WriteLine("  ..   [diag] " + titre);
            Console.WriteLine("  ..   [diag] fenêtre au premier plan : 0x" + GetForegroundWindow().ToString("X"));
            int nb = 0;
            foreach (ProcessThread t in Process.GetCurrentProcess().Threads)
            {
                string etat = t.ThreadState.ToString();
                if (t.ThreadState == System.Diagnostics.ThreadState.Wait) etat += "/" + t.WaitReason;
                bool suivi = t.Id == FilSuivi;
                var fenetres = new StringBuilder();
                EnumThreadWindows((uint)t.Id, (h, p) =>
                {
                    var cls = new StringBuilder(128); GetClassName(h, cls, 128);
                    var txt = new StringBuilder(128); GetWindowText(h, txt, 128);
                    fenetres.Append("[0x" + h.ToString("X") + " " + cls + " '" + txt + "' " + (IsWindowVisible(h) ? "visible" : "caché")
                                    + (GetParent(h) == IntPtr.Zero ? ", niveau supérieur" : "") + "] ");
                    nb++;
                    return true;
                }, IntPtr.Zero);
                if (suivi || fenetres.Length > 0)
                    Console.WriteLine("  ..   [diag] fil " + t.Id + (suivi ? " (fil du test)" : "") + " : " + etat + (fenetres.Length > 0 ? " ; fenêtres : " + fenetres : ""));
            }
            Console.WriteLine("  ..   [diag] " + nb + " fenêtre(s) au total dans le processus");
        }
        catch (Exception ex)
        {
            Console.WriteLine("  ..   [diag] impossible : " + ex.Message);
        }
    }
}
