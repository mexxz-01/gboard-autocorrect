using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace GboardAutocorrect {
    internal static class SetupProgram {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main(string[] args) {
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            WizardStartMode mode = WizardStartMode.Auto;
            if (args != null) {
                for (int i = 0; i < args.Length; i++) {
                    string a = args[i].Trim().ToLowerInvariant();
                    if (a == "--uninstall" || a == "/uninstall" || a == "-uninstall") {
                        mode = WizardStartMode.Uninstall;
                        break;
                    }
                    if (a == "--setup" || a == "--install" || a == "/install") {
                        mode = WizardStartMode.Setup;
                        break;
                    }
                }
            }

            using (SetupUninstallForm form = new SetupUninstallForm(mode, true)) {
                Application.Run(form);
            }
        }
    }
}
