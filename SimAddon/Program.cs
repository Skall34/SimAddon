using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using SimAddonLogger;

namespace SimAddon
{
    internal static class Program
    {
        private static Mutex singleInstanceMutex;

        // S-29 : une exception non rattrapée dans l'interface (plugin, minuterie, clic) ne ferme plus
        // SimAddon : elle est écrite dans le log et signalée, au plus une fois toutes les 30 s.
        private static DateTime lastErrorShown = DateTime.MinValue;
        private static bool showingError = false;

        private static void OnUiThreadException(object sender, ThreadExceptionEventArgs e)
        {
            try
            {
                Logger.WriteLine("Unhandled UI exception (SimAddon keeps running) : " + e.Exception);
            }
            catch { }
            if (showingError || (DateTime.Now - lastErrorShown).TotalSeconds < 30)
                return;
            showingError = true;
            lastErrorShown = DateTime.Now;
            try
            {
                MessageBox.Show("An unexpected error occurred :\n" + e.Exception.Message +
                    "\n\nIt has been written to SimAddon.log. SimAddon keeps running.",
                    "SimAddon", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                showingError = false;
            }
        }

        /// <summary>
        ///  The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main()
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += OnUiThreadException;
            TaskScheduler.UnobservedTaskException += (s, e) =>
            {
                try { Logger.WriteLine("Unobserved task exception : " + e.Exception); } catch { }
                e.SetObserved();
            };
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                // hors du fil d'affichage : on ne peut pas empêcher la fermeture, mais on garde une trace
                try { Logger.WriteLine("Fatal unhandled exception : " + e.ExceptionObject); } catch { }
            };

            // Vérification instance unique
            bool createdNew = false;
            singleInstanceMutex = new Mutex(true, "SimAddonSingleInstanceMutex", out createdNew);
            
            if (!createdNew)
            {
                MessageBox.Show("Another instance is already running", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return; // Sortie propre de l'application
            }

            // To customize application configuration such as set high DPI settings or default font,
            // see https://aka.ms/applicationconfiguration.
            //System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
            //ApplicationConfiguration.Initialize();
            
            try
            {
                Application.Run(new Form1());
            }
            finally
            {
                // Libérer le mutex à la fermeture
                if (singleInstanceMutex != null)
                {
                    singleInstanceMutex.ReleaseMutex();
                    singleInstanceMutex.Dispose();
                }
            }
        }
    }
}