using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace GboardAutocorrect {
    public enum WizardStartMode {
        Auto,
        Setup,
        Uninstall
    }

    public class SetupUninstallForm : Form {
        private enum ScreenPage {
            Setup,
            Maintenance,
            Uninstall,
            Progress,
            Complete
        }

        private ScreenPage _page;
        private readonly bool _isPayloadMode; // true when running inside GboardAutocorrectSetup.exe
        private string _installedDir;
        private bool _wasUninstallAction = false;
        private bool _needsSelfDelete = false;
        private bool _launchOnFinish = false;
        private string _installedExePath = null;

        private Panel _headerPanel;
        private Label _hdrTitle;
        private Label _hdrSub;
        private Panel _contentPanel;
        private Panel _footerPanel;

        // Setup controls
        private TextBox _txtPath;
        private CheckBox _chkDesktop;
        private CheckBox _chkStartMenu;
        private CheckBox _chkStartup;
        private CheckBox _chkLaunch;

        // Uninstall controls
        private CheckBox _chkRemoveUserData;

        // Progress / Complete controls
        private ProgressBar _progressBar;
        private Label _lblProgressStatus;
        private Label _lblCompleteTitle;
        private Label _lblCompleteDetail;

        // Footer buttons
        private Button _btnPrimary;
        private Button _btnSecondary;

        public SetupUninstallForm(WizardStartMode mode, bool isPayloadMode) {
            _isPayloadMode = isPayloadMode;
            _installedDir = InstallerCore.GetInstalledLocation();

            Text = "Gboard Autocorrect Setup";
            Size = new Size(560, 470);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Color.FromArgb(24, 27, 33);
            ForeColor = Color.FromArgb(232, 236, 244);
            Icon = CreateWizardIcon();

            BuildChrome();

            if (mode == WizardStartMode.Uninstall) {
                ShowPage(ScreenPage.Uninstall);
            } else if (mode == WizardStartMode.Setup) {
                ShowPage(ScreenPage.Setup);
            } else {
                if (_installedDir != null) {
                    ShowPage(ScreenPage.Maintenance);
                } else {
                    ShowPage(ScreenPage.Setup);
                }
            }
        }

        private void BuildChrome() {
            _headerPanel = new Panel {
                Dock = DockStyle.Top,
                Height = 84,
                BackColor = Color.FromArgb(30, 34, 42)
            };

            PictureBox logo = new PictureBox {
                Size = new Size(42, 42),
                Location = new Point(22, 21),
                Image = CreateLogoBitmap(42)
            };
            _headerPanel.Controls.Add(logo);

            _hdrTitle = new Label {
                Text = "Gboard Autocorrect",
                Font = new Font("Segoe UI", 14f, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(76, 17),
                AutoSize = true
            };
            _headerPanel.Controls.Add(_hdrTitle);

            _hdrSub = new Label {
                Text = "v" + InstallerCore.AppVersion + "  •  System-wide smart autocorrect for Windows",
                Font = new Font("Segoe UI", 9f),
                ForeColor = Color.FromArgb(164, 173, 190),
                Location = new Point(78, 46),
                AutoSize = true
            };
            _headerPanel.Controls.Add(_hdrSub);

            _footerPanel = new Panel {
                Dock = DockStyle.Bottom,
                Height = 62,
                BackColor = Color.FromArgb(30, 34, 42)
            };

            _btnPrimary = new Button {
                Size = new Size(146, 34),
                Location = new Point(390, 14),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                BackColor = Color.FromArgb(26, 115, 232),
                ForeColor = Color.White,
                Cursor = Cursors.Hand
            };
            _btnPrimary.FlatAppearance.BorderSize = 0;

            _btnSecondary = new Button {
                Size = new Size(106, 34),
                Location = new Point(274, 14),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5f),
                BackColor = Color.FromArgb(48, 54, 68),
                ForeColor = Color.FromArgb(232, 236, 244),
                Cursor = Cursors.Hand
            };
            _btnSecondary.FlatAppearance.BorderSize = 0;

            _footerPanel.Controls.Add(_btnPrimary);
            _footerPanel.Controls.Add(_btnSecondary);

            _contentPanel = new Panel {
                Dock = DockStyle.Fill,
                Padding = new Padding(24, 18, 24, 14),
                BackColor = Color.FromArgb(24, 27, 33)
            };

            Controls.Add(_contentPanel);
            Controls.Add(_footerPanel);
            Controls.Add(_headerPanel);
        }

        private void ClearFooterHandlers() {
            _footerPanel.Controls.Remove(_btnPrimary);
            _footerPanel.Controls.Remove(_btnSecondary);

            _btnPrimary = new Button {
                Size = _btnPrimary.Size,
                Location = _btnPrimary.Location,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                BackColor = Color.FromArgb(26, 115, 232),
                ForeColor = Color.White,
                Cursor = Cursors.Hand
            };
            _btnPrimary.FlatAppearance.BorderSize = 0;

            _btnSecondary = new Button {
                Size = _btnSecondary.Size,
                Location = _btnSecondary.Location,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5f),
                BackColor = Color.FromArgb(48, 54, 68),
                ForeColor = Color.FromArgb(232, 236, 244),
                Cursor = Cursors.Hand
            };
            _btnSecondary.FlatAppearance.BorderSize = 0;

            _footerPanel.Controls.Add(_btnPrimary);
            _footerPanel.Controls.Add(_btnSecondary);
        }

        private void ShowPage(ScreenPage page) {
            _page = page;
            _contentPanel.Controls.Clear();
            ClearFooterHandlers();

            switch (page) {
                case ScreenPage.Setup:
                    BuildSetupPage();
                    break;
                case ScreenPage.Maintenance:
                    BuildMaintenancePage();
                    break;
                case ScreenPage.Uninstall:
                    BuildUninstallPage();
                    break;
                case ScreenPage.Progress:
                    BuildProgressPage();
                    break;
                case ScreenPage.Complete:
                    BuildCompletePage();
                    break;
            }
        }

        private void BuildSetupPage() {
            Text = "Gboard Autocorrect — Setup";
            _hdrTitle.Text = "Install Gboard Autocorrect";
            _hdrSub.Text = "Choose destination and shortcuts to install on your PC";

            Label lblFeatures = new Label {
                Text = "Includes QWERTY proximity autocorrect, floating suggestion bar, Backspace-to-Undo,\npersonal dictionary, text shortcuts, and Windows SpellChecker integration.",
                Location = new Point(24, 16),
                Size = new Size(496, 40),
                ForeColor = Color.FromArgb(184, 192, 208)
            };
            _contentPanel.Controls.Add(lblFeatures);

            Label lblPath = new Label {
                Text = "Install Location:",
                Location = new Point(24, 68),
                AutoSize = true,
                Font = new Font("Segoe UI", 9.25f, FontStyle.Bold)
            };
            _contentPanel.Controls.Add(lblPath);

            _txtPath = new TextBox {
                Text = _installedDir ?? InstallerCore.DefaultInstallDir,
                Location = new Point(24, 92),
                Size = new Size(400, 26),
                BackColor = Color.FromArgb(34, 38, 46),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle
            };
            _contentPanel.Controls.Add(_txtPath);

            Button btnBrowse = new Button {
                Text = "Browse...",
                Location = new Point(432, 91),
                Size = new Size(88, 26),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(48, 54, 68),
                ForeColor = Color.White,
                Cursor = Cursors.Hand
            };
            btnBrowse.FlatAppearance.BorderSize = 0;
            btnBrowse.Click += delegate {
                using (FolderBrowserDialog fbd = new FolderBrowserDialog()) {
                    fbd.SelectedPath = _txtPath.Text;
                    fbd.Description = "Select folder to install Gboard Autocorrect";
                    if (fbd.ShowDialog(this) == DialogResult.OK) {
                        _txtPath.Text = Path.Combine(fbd.SelectedPath, "GboardAutocorrect");
                    }
                }
            };
            _contentPanel.Controls.Add(btnBrowse);

            _chkDesktop = MakeCheck("Create Desktop shortcut", 24, 138, true);
            _chkStartMenu = MakeCheck("Create Start Menu shortcuts (App & Uninstall)", 24, 168, true);
            _chkStartup = MakeCheck("Start Gboard Autocorrect automatically with Windows", 24, 198, true);
            _chkLaunch = MakeCheck("Launch Gboard Autocorrect when setup finishes", 24, 228, true);

            _contentPanel.Controls.AddRange(new Control[] {
                _chkDesktop, _chkStartMenu, _chkStartup, _chkLaunch
            });

            _btnPrimary.Text = "Install";
            _btnPrimary.Click += delegate { StartInstall(); };

            _btnSecondary.Text = "Cancel";
            _btnSecondary.Click += delegate { Close(); };
        }

        private void BuildMaintenancePage() {
            Text = "Gboard Autocorrect — Setup & Maintenance";
            _hdrTitle.Text = "Gboard Autocorrect is Already Installed";
            _hdrSub.Text = "Installed at: " + _installedDir;

            Label lblIntro = new Label {
                Text = "Select an action below to repair/update your installation or uninstall Gboard Autocorrect.",
                Location = new Point(24, 20),
                Size = new Size(496, 36),
                ForeColor = Color.FromArgb(184, 192, 208)
            };
            _contentPanel.Controls.Add(lblIntro);

            Panel cardRepair = MakeActionCard(
                "Repair / Reinstall",
                "Re-extract the latest GboardAutocorrect.exe and refresh Desktop, Start Menu, and Apps entries.",
                Color.FromArgb(26, 115, 232),
                24, 72
            );
            cardRepair.Click += delegate { ShowPage(ScreenPage.Setup); };
            foreach (Control c in cardRepair.Controls) {
                c.Click += delegate { ShowPage(ScreenPage.Setup); };
            }

            Panel cardUninstall = MakeActionCard(
                "Uninstall Gboard Autocorrect",
                "Remove program files, shortcuts, startup entry, and Windows Installed Apps registration.",
                Color.FromArgb(217, 48, 37),
                24, 164
            );
            cardUninstall.Click += delegate { ShowPage(ScreenPage.Uninstall); };
            foreach (Control c in cardUninstall.Controls) {
                c.Click += delegate { ShowPage(ScreenPage.Uninstall); };
            }

            _contentPanel.Controls.Add(cardRepair);
            _contentPanel.Controls.Add(cardUninstall);

            _btnPrimary.Visible = false;
            _btnSecondary.Text = "Close";
            _btnSecondary.Location = new Point(430, 14);
            _btnSecondary.Click += delegate { Close(); };
        }

        private Panel MakeActionCard(string title, string desc, Color accent, int x, int y) {
            Panel card = new Panel {
                Location = new Point(x, y),
                Size = new Size(496, 76),
                BackColor = Color.FromArgb(34, 38, 46),
                Cursor = Cursors.Hand
            };
            Panel stripe = new Panel {
                Dock = DockStyle.Left,
                Width = 6,
                BackColor = accent
            };
            Label lblT = new Label {
                Text = title,
                Font = new Font("Segoe UI", 11f, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(18, 12),
                AutoSize = true
            };
            Label lblD = new Label {
                Text = desc,
                Font = new Font("Segoe UI", 8.75f),
                ForeColor = Color.FromArgb(170, 178, 194),
                Location = new Point(18, 38),
                Size = new Size(462, 32)
            };
            card.Controls.Add(stripe);
            card.Controls.Add(lblT);
            card.Controls.Add(lblD);
            return card;
        }

        private void BuildUninstallPage() {
            Text = "Uninstall Gboard Autocorrect";
            _hdrTitle.Text = "Uninstall Gboard Autocorrect";
            _hdrSub.Text = _installedDir != null
                ? "Location: " + _installedDir
                : "Remove Gboard Autocorrect from your computer";

            Panel infoBox = new Panel {
                Location = new Point(24, 20),
                Size = new Size(496, 134),
                BackColor = Color.FromArgb(34, 38, 46)
            };
            Label lblWarn = new Label {
                Text = "The following items will be removed:",
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(16, 14),
                AutoSize = true
            };
            Label lblItems = new Label {
                Text = "• Running Gboard Autocorrect background service\n" +
                       "• Application files (" + (_installedDir ?? InstallerCore.DefaultInstallDir) + ")\n" +
                       "• Desktop and Start Menu shortcuts\n" +
                       "• Windows Startup & Installed Apps registry entries",
                Font = new Font("Segoe UI", 9f),
                ForeColor = Color.FromArgb(184, 192, 208),
                Location = new Point(16, 42),
                Size = new Size(464, 80)
            };
            infoBox.Controls.Add(lblWarn);
            infoBox.Controls.Add(lblItems);
            _contentPanel.Controls.Add(infoBox);

            _chkRemoveUserData = MakeCheck(
                "Also delete my personal dictionary, text shortcuts, and saved settings",
                24, 174, false
            );
            _contentPanel.Controls.Add(_chkRemoveUserData);

            Label lblDataPath = new Label {
                Text = "User data folder: " + InstallerCore.UserDataDir,
                Location = new Point(46, 202),
                AutoSize = true,
                Font = new Font("Segoe UI", 8.5f),
                ForeColor = Color.FromArgb(148, 156, 172)
            };
            _contentPanel.Controls.Add(lblDataPath);

            _btnPrimary.Text = "Uninstall";
            _btnPrimary.BackColor = Color.FromArgb(217, 48, 37);
            _btnPrimary.Click += delegate { StartUninstall(); };

            _btnSecondary.Text = _isPayloadMode && _installedDir != null ? "Back" : "Cancel";
            _btnSecondary.Click += delegate {
                if (_isPayloadMode && _installedDir != null) {
                    ShowPage(ScreenPage.Maintenance);
                } else {
                    Close();
                }
            };
        }

        private void BuildProgressPage() {
            _hdrTitle.Text = _wasUninstallAction ? "Uninstalling..." : "Installing...";
            _hdrSub.Text = "Please wait while changes are applied";

            _lblProgressStatus = new Label {
                Text = "Preparing...",
                Location = new Point(24, 72),
                Size = new Size(496, 28),
                Font = new Font("Segoe UI", 10f),
                ForeColor = Color.White
            };
            _contentPanel.Controls.Add(_lblProgressStatus);

            _progressBar = new ProgressBar {
                Location = new Point(24, 108),
                Size = new Size(496, 22),
                Minimum = 0,
                Maximum = 100,
                Value = 5
            };
            _contentPanel.Controls.Add(_progressBar);

            _btnPrimary.Enabled = false;
            _btnPrimary.Text = "Working...";
            _btnSecondary.Enabled = false;
        }

        private bool _selfDeleteScheduled = false;

        protected override void OnFormClosed(FormClosedEventArgs e) {
            if (_wasUninstallAction && _needsSelfDelete && !_selfDeleteScheduled) {
                _selfDeleteScheduled = true;
                InstallerCore.ScheduleSelfDelete(_installedDir);
            }
            base.OnFormClosed(e);
        }

        private void BuildCompletePage() {
            _hdrTitle.Text = _wasUninstallAction ? "Uninstall Complete" : "Setup Complete";
            _hdrSub.Text = _wasUninstallAction
                ? "Gboard Autocorrect has been removed"
                : "Gboard Autocorrect is ready to use";

            _lblCompleteTitle = new Label {
                Text = _wasUninstallAction
                    ? "Gboard Autocorrect was successfully uninstalled."
                    : "Gboard Autocorrect was successfully installed!",
                Font = new Font("Segoe UI", 12f, FontStyle.Bold),
                ForeColor = _wasUninstallAction ? Color.FromArgb(164, 214, 168) : Color.FromArgb(138, 180, 248),
                Location = new Point(24, 34),
                Size = new Size(496, 32)
            };
            _contentPanel.Controls.Add(_lblCompleteTitle);

            string detail = _wasUninstallAction
                ? "All shortcuts, startup entries, and program files have been cleaned up."
                : "Installed to: " + Path.GetDirectoryName(_installedExePath) +
                  "\n\nTip: Press Ctrl + Alt + G anytime to pause or resume autocorrect.";

            _lblCompleteDetail = new Label {
                Text = detail,
                Font = new Font("Segoe UI", 9.5f),
                ForeColor = Color.FromArgb(196, 204, 220),
                Location = new Point(24, 76),
                Size = new Size(496, 120)
            };
            _contentPanel.Controls.Add(_lblCompleteDetail);

            _btnSecondary.Visible = false;
            _btnPrimary.Text = "Finish";
            _btnPrimary.Location = new Point(390, 14);
            _btnPrimary.Click += delegate {
                if (_wasUninstallAction && _needsSelfDelete && !_selfDeleteScheduled) {
                    _selfDeleteScheduled = true;
                    InstallerCore.ScheduleSelfDelete(_installedDir);
                } else if (!_wasUninstallAction && _launchOnFinish && !string.IsNullOrEmpty(_installedExePath) && File.Exists(_installedExePath)) {
                    try { Process.Start(_installedExePath); } catch { }
                }
                Close();
            };
        }

        private CheckBox MakeCheck(string text, int x, int y, bool isChecked) {
            return new CheckBox {
                Text = text,
                Location = new Point(x, y),
                AutoSize = true,
                Checked = isChecked,
                ForeColor = Color.FromArgb(228, 232, 240),
                Cursor = Cursors.Hand
            };
        }

        private void StartInstall() {
            InstallOptions opts = new InstallOptions {
                InstallDir = _txtPath.Text.Trim(),
                CreateDesktopShortcut = _chkDesktop.Checked,
                CreateStartMenuShortcut = _chkStartMenu.Checked,
                StartWithWindows = _chkStartup.Checked,
                LaunchAfterInstall = _chkLaunch.Checked
            };
            if (string.IsNullOrEmpty(opts.InstallDir)) {
                opts.InstallDir = InstallerCore.DefaultInstallDir;
            }

            _wasUninstallAction = false;
            _launchOnFinish = opts.LaunchAfterInstall;
            _installedExePath = Path.Combine(opts.InstallDir, InstallerCore.ExeFileName);
            ShowPage(ScreenPage.Progress);

            Thread worker = new Thread(delegate () {
                try {
                    InstallerCore.PerformInstall(opts, ReportProgressSafe);
                    _installedDir = opts.InstallDir;
                    BeginInvoke((MethodInvoker)delegate {
                        ShowPage(ScreenPage.Complete);
                    });
                } catch (Exception ex) {
                    BeginInvoke((MethodInvoker)delegate {
                        MessageBox.Show(this, "Installation failed:\n" + ex.Message, "Setup Error",
                            MessageBoxButtons.OK, MessageBoxIcon.Error);
                        ShowPage(ScreenPage.Setup);
                    });
                }
            });
            worker.IsBackground = true;
            worker.Start();
        }

        private void StartUninstall() {
            UninstallOptions opts = new UninstallOptions {
                RemoveUserData = _chkRemoveUserData != null && _chkRemoveUserData.Checked
            };

            _wasUninstallAction = true;
            string dirToRemove = _installedDir;
            ShowPage(ScreenPage.Progress);

            Thread worker = new Thread(delegate () {
                try {
                    bool selfDel;
                    InstallerCore.PerformUninstall(dirToRemove, opts, ReportProgressSafe, out selfDel);
                    _needsSelfDelete = selfDel;
                    BeginInvoke((MethodInvoker)delegate {
                        ShowPage(ScreenPage.Complete);
                    });
                } catch (Exception ex) {
                    BeginInvoke((MethodInvoker)delegate {
                        MessageBox.Show(this, "Uninstall failed:\n" + ex.Message, "Uninstall Error",
                            MessageBoxButtons.OK, MessageBoxIcon.Error);
                        ShowPage(ScreenPage.Uninstall);
                    });
                }
            });
            worker.IsBackground = true;
            worker.Start();
        }

        private void ReportProgressSafe(int percent, string message) {
            if (IsDisposed) return;
            try {
                BeginInvoke((MethodInvoker)delegate {
                    if (_progressBar != null && !_progressBar.IsDisposed) {
                        _progressBar.Value = Math.Max(0, Math.Min(100, percent));
                    }
                    if (_lblProgressStatus != null && !_lblProgressStatus.IsDisposed) {
                        _lblProgressStatus.Text = message;
                    }
                });
            } catch { }
        }

        private static Bitmap CreateLogoBitmap(int size) {
            Bitmap bmp = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bmp)) {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                using (SolidBrush bg = new SolidBrush(Color.FromArgb(26, 115, 232))) {
                    g.FillEllipse(bg, 1, 1, size - 2, size - 2);
                }
                using (Pen arc = new Pen(Color.FromArgb(138, 180, 248), Math.Max(2f, size * 0.08f))) {
                    g.DrawArc(arc, 3, 3, size - 6, size - 6, -40, 290);
                }
                using (Font f = new Font("Segoe UI", size * 0.48f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (SolidBrush w = new SolidBrush(Color.White)) {
                    StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    g.DrawString("G", f, w, new RectangleF(0, -size * 0.02f, size, size), sf);
                }
            }
            return bmp;
        }

        private static Icon CreateWizardIcon() {
            using (Bitmap bmp = CreateLogoBitmap(32)) {
                IntPtr hIcon = bmp.GetHicon();
                return (Icon)Icon.FromHandle(hIcon).Clone();
            }
        }
    }
}
