using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace GboardAutocorrect {
    internal class GboardAppContext : ApplicationContext {
        private readonly AppSettings _settings;
        private readonly GboardEngine _engine;
        private readonly SuggestionBarForm _bar;
        private readonly InputHook _hook;
        private readonly DashboardForm _dashboard;
        private readonly NotifyIcon _tray;
        private readonly ToolStripMenuItem _miEnable;
        private readonly ToolStripMenuItem _miBar;
        private readonly MessageSinkForm _sink;

        private class MessageSinkForm : Form {
            private readonly uint _showMsg;
            public event Action ShowRequested;

            public MessageSinkForm(uint showMsg) {
                _showMsg = showMsg;
                ShowInTaskbar = false;
                FormBorderStyle = FormBorderStyle.None;
                Size = new Size(1, 1);
                Location = new Point(-32000, -32000);
                CreateHandle();
            }

            protected override void WndProc(ref Message m) {
                if ((uint)m.Msg == _showMsg && ShowRequested != null) {
                    ShowRequested();
                }
                base.WndProc(ref m);
            }
        }

        public GboardAppContext(uint showMsg) {
            _settings = SettingsManager.Load();
            _engine = new GboardEngine(_settings);
            _sink = new MessageSinkForm(showMsg);
            _bar = new SuggestionBarForm(_settings);
            IntPtr barHandle = _bar.Handle; // Force handle creation without showing

            _hook = new InputHook(_settings, _engine, _sink);
            _hook.SetSuggestionBarHandle(barHandle);

            _dashboard = new DashboardForm(_settings, _engine, _hook, _bar);
            _sink.ShowRequested += ShowDashboard;

            _hook.SuggestionsUpdated += delegate (object sender, HookStatusEventArgs e) {
                _bar.UpdateSuggestion(e.Suggestion, e.AnchorScreenPoint, e.HasCaretPoint);
            };

            _hook.ToggleRequested += delegate {
                ToggleEnabled();
            };

            _hook.StatsChanged += delegate {
                _dashboard.RefreshStats();
                SettingsManager.Save(_settings);
            };

            _bar.ChipClicked += delegate (string word, bool addToDict) {
                if (addToDict) {
                    _engine.AddPersonalWord(word);
                    SettingsManager.Save(_settings);
                    _dashboard.SyncFromSettings();
                }
                _hook.ApplyChipSuggestion(word);
            };

            _bar.OpenSettingsRequested += ShowDashboard;
            _bar.HideBarRequested += delegate {
                _settings.ShowSuggestionBar = false;
                _bar.HideBar();
                SettingsManager.Save(_settings);
                _dashboard.SyncFromSettings();
                UpdateTrayMenus();
            };

            _dashboard.SettingsChanged += UpdateTrayMenus;

            // System Tray Icon & Menu
            ContextMenuStrip trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add("Open Gboard Autocorrect", null, delegate { ShowDashboard(); });
            trayMenu.Items.Add(new ToolStripSeparator());

            _miEnable = new ToolStripMenuItem("Enable Autocorrect (Ctrl+Alt+G)");
            _miEnable.Click += delegate { ToggleEnabled(); };
            trayMenu.Items.Add(_miEnable);

            _miBar = new ToolStripMenuItem("Show Floating Suggestion Bar");
            _miBar.Click += delegate {
                _settings.ShowSuggestionBar = !_settings.ShowSuggestionBar;
                if (!_settings.ShowSuggestionBar) _bar.HideBar();
                SettingsManager.Save(_settings);
                _dashboard.SyncFromSettings();
                UpdateTrayMenus();
            };
            trayMenu.Items.Add(_miBar);

            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("Setup / Uninstall...", null, delegate {
                try {
                    string arg = InstallerCore.IsInstalled() ? "--uninstall" : "--setup";
                    System.Diagnostics.Process.Start(Application.ExecutablePath, arg);
                } catch { }
            });
            trayMenu.Items.Add("Exit", null, delegate { ExitApp(); });

            _tray = new NotifyIcon {
                Icon = DashboardForm.CreateGboardIcon(),
                Text = "Gboard Autocorrect (Active)",
                ContextMenuStrip = trayMenu,
                Visible = true
            };
            _tray.DoubleClick += delegate { ShowDashboard(); };

            UpdateTrayMenus();
            _hook.Install();

            // Open Dashboard on launch so user sees the live sandbox & settings right away
            ShowDashboard();
        }

        private void ToggleEnabled() {
            _settings.Enabled = !_settings.Enabled;
            if (!_settings.Enabled) {
                _hook.ResetBuffer();
                _bar.HideBar();
            }
            SettingsManager.Save(_settings);
            _dashboard.RefreshPowerState();
            UpdateTrayMenus();
            _tray.ShowBalloonTip(1500, "Gboard Autocorrect",
                _settings.Enabled ? "Autocorrect is now ACTIVE." : "Autocorrect is PAUSED.",
                ToolTipIcon.Info);
        }

        private void UpdateTrayMenus() {
            _miEnable.Checked = _settings.Enabled;
            _miBar.Checked = _settings.ShowSuggestionBar;
            _tray.Text = _settings.Enabled
                ? "Gboard Autocorrect (Active)"
                : "Gboard Autocorrect (Paused)";
        }

        private void ShowDashboard() {
            if (!_dashboard.Visible) {
                _dashboard.Show();
            }
            if (_dashboard.WindowState == FormWindowState.Minimized) {
                _dashboard.WindowState = FormWindowState.Normal;
            }
            _dashboard.BringToFront();
            _dashboard.Activate();
        }

        private void ExitApp() {
            _tray.Visible = false;
            SettingsManager.Save(_settings);
            _dashboard.AllowExit();
            _dashboard.Close();
            _hook.Dispose();
            _bar.Dispose();
            _engine.Dispose();
            _sink.Dispose();
            _tray.Dispose();
            ExitThread();
        }
    }

    internal static class Program {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern uint RegisterWindowMessage(string lpString);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        private static readonly IntPtr HWND_BROADCAST = new IntPtr(0xFFFF);

        [STAThread]
        static void Main(string[] args) {
            try { SetProcessDPIAware(); } catch { }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (args != null && args.Length > 0) {
                for (int i = 0; i < args.Length; i++) {
                    string a = args[i].Trim().ToLowerInvariant();
                    if (a == "--uninstall" || a == "/uninstall" || a == "-uninstall") {
                        using (SetupUninstallForm f = new SetupUninstallForm(WizardStartMode.Uninstall, false)) {
                            Application.Run(f);
                        }
                        return;
                    }
                    if (a == "--setup" || a == "--install" || a == "/install") {
                        using (SetupUninstallForm f = new SetupUninstallForm(WizardStartMode.Setup, false)) {
                            Application.Run(f);
                        }
                        return;
                    }
                }
            }

            uint showMsg = RegisterWindowMessage("GboardAutocorrect_ShowDashboard");
            bool createdNew;
            using (Mutex mutex = new Mutex(true, "GboardAutocorrect_SingleInstance_Mutex", out createdNew)) {
                if (!createdNew) {
                    PostMessage(HWND_BROADCAST, showMsg, IntPtr.Zero, IntPtr.Zero);
                    return;
                }

                Application.Run(new GboardAppContext(showMsg));
            }
        }
    }
}
