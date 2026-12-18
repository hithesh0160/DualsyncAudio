using System;
using System.Threading;
using System.Windows.Forms;

namespace DualSyncAudio
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (args != null && args.Length > 0 &&
                string.Equals(args[0], "--self-test", StringComparison.OrdinalIgnoreCase))
            {
                RunSelfTest();
                return;
            }

            bool createdNew;
            using (var mutex = new Mutex(true, "DualSyncAudio_SingleInstance_Mutex", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show(
                        "DualSync Audio — Surround Sound is already running (check your system tray — right-click the tray icon and choose Stop & Exit before launching a newer version).",
                        "DualSync Audio — Surround Sound",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }

                NativeMethods.SetProcessDPIAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                AppSettings settings = SettingsStore.Load();
                using (var engine = new AudioSyncEngine())
                {
                    AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                    {
                        try { engine.RestorePreviousDefaultDevice(); } catch { }
                    };
                    Application.ApplicationExit += (s, e) =>
                    {
                        try { engine.Stop(); } catch { }
                    };

                    using (var form = new MainForm(engine, settings))
                    {
                        Application.Run(form);
                    }
                }
            }
        }

        private static void RunSelfTest()
        {
            NativeMethods.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            Console.WriteLine(AudioSyncEngine.RunDiagnosticsSelfTest());
            var settings = SettingsStore.Load();
            using (var engine = new AudioSyncEngine())
            using (var form = new MainForm(engine, settings))
            {
                Console.WriteLine(form.VerifyLayoutForTest());
            }
        }
    }
}
