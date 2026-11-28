using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace GboardAutocorrect {
    public class DashboardForm : Form {
        private readonly AppSettings _settings;
        private readonly GboardEngine _engine;
        private readonly InputHook _hook;
        private readonly SuggestionBarForm _bar;

        private bool _allowClose = false;

        private Panel _headerPanel;
        private Label _lblTitle;
        private Label _lblSubtitle;
        private Button _btnPower;
        private Label _lblStatToday;
        private Label _lblStatTotal;
        private Label _lblStatUndone;

        private TabControl _tabs;
        private TextBox _sandboxBox;
        private CheckBox _chkBar;
        private CheckBox _chkCapI;
        private CheckBox _chkCapSentence;
        private CheckBox _chkUndo;
        private CheckBox _chkFollowCaret;
        private CheckBox _chkDark;
        private CheckBox _chkStartup;

        private ListBox _dictList;
        private TextBox _dictInput;

        private ListView _shortcutList;
        private TextBox _scKeyInput;
        private TextBox _scValInput;

        private ListBox _excludedList;
        private TextBox _excludedInput;

        public event Action SettingsChanged;

        public DashboardForm(AppSettings settings, GboardEngine engine, InputHook hook, SuggestionBarForm bar) {
            _settings = settings;
            _engine = engine;
            _hook = hook;
            _bar = bar;

            Text = "Gboard Autocorrect for Windows";
            Size = new Size(680, 620);
            MinimumSize = new Size(620, 560);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5f);
            Icon = CreateGboardIcon();

            BuildUi();
            ApplyTheme();
            RefreshAllData();
        }

        public void AllowExit() {
            _allowClose = true;
        }

        public void SyncFromSettings() {
            if (_chkBar == null) return;
            _chkBar.Checked = _settings.ShowSuggestionBar;
            RefreshPowerState();
            RefreshStats();
            RefreshDictionaryList();
        }

        public void RefreshStats() {
            if (_lblStatToday == null) return;
            _lblStatToday.Text = _settings.TodayCorrected.ToString();
            _lblStatTotal.Text = _settings.TotalCorrected.ToString();
            _lblStatUndone.Text = _settings.TotalUndone.ToString();
        }

        public void RefreshPowerState() {
            if (_btnPower == null) return;
            if (_settings.Enabled) {
                _btnPower.Text = "ACTIVE  (Ctrl+Alt+G)";
                _btnPower.BackColor = Color.FromArgb(26, 115, 232);
                _btnPower.ForeColor = Color.White;
                _lblSubtitle.Text = "System-wide autocorrect active  •  Dictionary: " + _engine.ActiveLanguage;
            } else {
                _btnPower.Text = "PAUSED  (Ctrl+Alt+G)";
                _btnPower.BackColor = Color.FromArgb(95, 99, 104);
                _btnPower.ForeColor = Color.White;
                _lblSubtitle.Text = "Autocorrect paused  •  Press Ctrl+Alt+G or click to resume";
            }
        }

        private void BuildUi() {
            // Header
            _headerPanel = new Panel { Dock = DockStyle.Top, Height = 128, Padding = new Padding(20, 16, 20, 12) };

            PictureBox logoBox = new PictureBox {
                Size = new Size(42, 42),
                Location = new Point(20, 16),
                Image = CreateGboardBitmap(42)
            };
            _headerPanel.Controls.Add(logoBox);

            _lblTitle = new Label {
                Text = "Gboard Autocorrect",
                Font = new Font("Segoe UI", 15f, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(72, 13)
            };
            _headerPanel.Controls.Add(_lblTitle);

            _lblSubtitle = new Label {
                Text = "",
                Font = new Font("Segoe UI", 9f),
                AutoSize = true,
                Location = new Point(74, 41)
            };
            _headerPanel.Controls.Add(_lblSubtitle);

            _btnPower = new Button {
                Size = new Size(176, 36),
                Location = new Point(464, 18),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.25f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _btnPower.FlatAppearance.BorderSize = 0;
            _btnPower.Click += delegate {
                _settings.Enabled = !_settings.Enabled;
                if (!_settings.Enabled) {
                    _hook.ResetBuffer();
                    _bar.HideBar();
                }
                SettingsManager.Save(_settings);
                RefreshPowerState();
                if (SettingsChanged != null) SettingsChanged();
            };
            _headerPanel.Controls.Add(_btnPower);

            // Stat strip
            Panel statToday = CreateStatCard("Fixed Today", 20, out _lblStatToday);
            Panel statTotal = CreateStatCard("Total Fixed", 174, out _lblStatTotal);
            Panel statUndone = CreateStatCard("Backspace Undos", 328, out _lblStatUndone);
            _headerPanel.Controls.Add(statToday);
            _headerPanel.Controls.Add(statTotal);
            _headerPanel.Controls.Add(statUndone);

            Controls.Add(_headerPanel);

            // Tabs
            _tabs = new TabControl {
                Dock = DockStyle.Fill,
                Padding = new Point(12, 6)
            };

            _tabs.TabPages.Add(BuildGeneralTab());
            _tabs.TabPages.Add(BuildDictionaryTab());
            _tabs.TabPages.Add(BuildShortcutsTab());
            _tabs.TabPages.Add(BuildExcludedTab());

            Controls.Add(_tabs);
            _tabs.BringToFront();
        }

        private Panel CreateStatCard(string caption, int x, out Label valueLabel) {
            Panel card = new Panel {
                Location = new Point(x, 72),
                Size = new Size(142, 46),
                Tag = "statcard"
            };
            valueLabel = new Label {
                Text = "0",
                Font = new Font("Segoe UI", 12.5f, FontStyle.Bold),
                Location = new Point(10, 4),
                AutoSize = true
            };
            Label cap = new Label {
                Text = caption,
                Font = new Font("Segoe UI", 8f),
                Location = new Point(10, 26),
                AutoSize = true,
                Tag = "muted"
            };
            card.Controls.Add(valueLabel);
            card.Controls.Add(cap);
            return card;
        }

        private TabPage BuildGeneralTab() {
            TabPage page = new TabPage("General & Live Sandbox");
            page.Padding = new Padding(16);

            Label lblTest = new Label {
                Text = "Live Sandbox — type typos below (e.g. \"teh\", \"definately\", \"gppd\", \"dont\", \"i\", \"omw\") + Space:",
                AutoSize = true,
                Location = new Point(16, 14),
                Font = new Font("Segoe UI", 9.25f, FontStyle.Bold)
            };
            page.Controls.Add(lblTest);

            _sandboxBox = new TextBox {
                Multiline = true,
                Location = new Point(16, 40),
                Size = new Size(612, 112),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Font = new Font("Segoe UI", 11f),
                ScrollBars = ScrollBars.Vertical,
                Text = "Try typing here: "
            };
            _sandboxBox.SelectionStart = _sandboxBox.Text.Length;
            page.Controls.Add(_sandboxBox);

            Button btnClearSandbox = new Button {
                Text = "Clear Sandbox",
                Location = new Point(16, 158),
                Size = new Size(116, 28),
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            btnClearSandbox.Click += delegate {
                _sandboxBox.Text = "";
                _sandboxBox.Focus();
                _hook.ResetBuffer();
            };
            page.Controls.Add(btnClearSandbox);

            Label lblTip = new Label {
                Text = "Tip: Press Backspace right after an autocorrect to undo it.",
                Location = new Point(140, 164),
                AutoSize = true,
                Tag = "muted"
            };
            page.Controls.Add(lblTip);

            Button btnSetupUninstall = new Button {
                Text = "Setup / Uninstall...",
                Location = new Point(494, 158),
                Size = new Size(134, 28),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            btnSetupUninstall.Click += delegate {
                try {
                    string arg = InstallerCore.IsInstalled() ? "--uninstall" : "--setup";
                    System.Diagnostics.Process.Start(Application.ExecutablePath, arg);
                } catch { }
            };
            page.Controls.Add(btnSetupUninstall);

            GroupBox grpSettings = new GroupBox {
                Text = "Autocorrect & Behavior",
                Location = new Point(16, 198),
                Size = new Size(612, 224),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            _chkBar = MakeCheck("Show floating Gboard suggestion strip near cursor", 18, 28);
            _chkCapI = MakeCheck("Auto-capitalize standalone \"i\" -> \"I\" and \"i'm\" -> \"I'm\"", 18, 56);
            _chkCapSentence = MakeCheck("Auto-capitalize first word after sentence endings (. ! ? Enter)", 18, 84);
            _chkUndo = MakeCheck("Press Backspace immediately after autocorrect to revert to original word", 18, 112);
            _chkFollowCaret = MakeCheck("Follow active text caret when available (uncheck to keep pinned position)", 18, 140);
            _chkDark = MakeCheck("Material Dark Theme", 18, 168);
            _chkStartup = MakeCheck("Start automatically when Windows signs in", 18, 196);

            _chkBar.CheckedChanged += OnToggleChanged;
            _chkCapI.CheckedChanged += OnToggleChanged;
            _chkCapSentence.CheckedChanged += OnToggleChanged;
            _chkUndo.CheckedChanged += OnToggleChanged;
            _chkFollowCaret.CheckedChanged += OnToggleChanged;
            _chkDark.CheckedChanged += delegate {
                _settings.DarkTheme = _chkDark.Checked;
                SettingsManager.Save(_settings);
                ApplyTheme();
                _bar.Invalidate();
            };
            _chkStartup.CheckedChanged += delegate {
                _settings.StartWithWindows = _chkStartup.Checked;
                SettingsManager.SetStartupEnabled(_settings.StartWithWindows, Application.ExecutablePath);
                SettingsManager.Save(_settings);
            };

            grpSettings.Controls.AddRange(new Control[] {
                _chkBar, _chkCapI, _chkCapSentence, _chkUndo, _chkFollowCaret, _chkDark, _chkStartup
            });
            page.Controls.Add(grpSettings);

            return page;
        }

        private CheckBox MakeCheck(string text, int x, int y) {
            return new CheckBox {
                Text = text,
                Location = new Point(x, y),
                AutoSize = true,
                Cursor = Cursors.Hand
            };
        }

        private void OnToggleChanged(object sender, EventArgs e) {
            _settings.ShowSuggestionBar = _chkBar.Checked;
            _settings.AutoCapI = _chkCapI.Checked;
            _settings.AutoCapSentence = _chkCapSentence.Checked;
            _settings.BackspaceUndo = _chkUndo.Checked;
            _settings.FollowCaret = _chkFollowCaret.Checked;
            if (!_settings.ShowSuggestionBar) _bar.HideBar();
            _engine.ClearCache();
            SettingsManager.Save(_settings);
            if (SettingsChanged != null) SettingsChanged();
        }

        private TabPage BuildDictionaryTab() {
            TabPage page = new TabPage("Personal Dictionary");
            page.Padding = new Padding(16);

            Label lbl = new Label {
                Text = "Words in your Personal Dictionary are never auto-corrected (e.g. names, slang, brand names):",
                Location = new Point(16, 14),
                AutoSize = true
            };
            page.Controls.Add(lbl);

            _dictInput = new TextBox {
                Location = new Point(16, 40),
                Size = new Size(340, 26)
            };
            page.Controls.Add(_dictInput);

            Button btnAdd = new Button {
                Text = "Add Word",
                Location = new Point(366, 39),
                Size = new Size(100, 27),
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            btnAdd.Click += delegate {
                string w = _dictInput.Text.Trim();
                if (w.Length > 0) {
                    _engine.AddPersonalWord(w);
                    SettingsManager.Save(_settings);
                    _dictInput.Text = "";
                    RefreshDictionaryList();
                }
            };
            page.Controls.Add(btnAdd);

            Button btnRemove = new Button {
                Text = "Remove Selected",
                Location = new Point(474, 39),
                Size = new Size(134, 27),
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            btnRemove.Click += delegate {
                if (_dictList.SelectedItem != null) {
                    string w = _dictList.SelectedItem.ToString();
                    _settings.PersonalWords.Remove(w);
                    _engine.ClearCache();
                    SettingsManager.Save(_settings);
                    RefreshDictionaryList();
                }
            };
            page.Controls.Add(btnRemove);

            _dictList = new ListBox {
                Location = new Point(16, 78),
                Size = new Size(612, 336),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                Font = new Font("Segoe UI", 10f)
            };
            page.Controls.Add(_dictList);

            return page;
        }

        private TabPage BuildShortcutsTab() {
            TabPage page = new TabPage("Text Shortcuts");
            page.Padding = new Padding(16);

            Label lbl = new Label {
                Text = "Instant text expansions — type the shortcut + Space/punctuation to expand:",
                Location = new Point(16, 14),
                AutoSize = true
            };
            page.Controls.Add(lbl);

            Label lblK = new Label { Text = "Shortcut:", Location = new Point(16, 44), AutoSize = true };
            _scKeyInput = new TextBox { Location = new Point(78, 41), Size = new Size(110, 26) };
            Label lblV = new Label { Text = "Expands to:", Location = new Point(198, 44), AutoSize = true };
            _scValInput = new TextBox { Location = new Point(274, 41), Size = new Size(190, 26) };

            Button btnAdd = new Button {
                Text = "Save",
                Location = new Point(472, 40),
                Size = new Size(72, 27),
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            btnAdd.Click += delegate {
                string k = _scKeyInput.Text.Trim();
                string v = _scValInput.Text.Trim();
                if (k.Length > 0 && v.Length > 0) {
                    _settings.Shortcuts[k] = v;
                    _engine.ClearCache();
                    SettingsManager.Save(_settings);
                    _scKeyInput.Text = "";
                    _scValInput.Text = "";
                    RefreshShortcutsList();
                }
            };

            Button btnDel = new Button {
                Text = "Delete",
                Location = new Point(552, 40),
                Size = new Size(76, 27),
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            btnDel.Click += delegate {
                if (_shortcutList.SelectedItems.Count > 0) {
                    string k = _shortcutList.SelectedItems[0].Text;
                    _settings.Shortcuts.Remove(k);
                    _engine.ClearCache();
                    SettingsManager.Save(_settings);
                    RefreshShortcutsList();
                }
            };

            _shortcutList = new ListView {
                Location = new Point(16, 78),
                Size = new Size(612, 336),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true
            };
            _shortcutList.Columns.Add("Shortcut", 160);
            _shortcutList.Columns.Add("Expands To", 430);

            page.Controls.AddRange(new Control[] { lbl, lblK, _scKeyInput, lblV, _scValInput, btnAdd, btnDel, _shortcutList });
            return page;
        }

        private TabPage BuildExcludedTab() {
            TabPage page = new TabPage("Excluded Apps");
            page.Padding = new Padding(16);

            Label lbl = new Label {
                Text = "Autocorrect pauses automatically in these processes (process name without .exe, e.g. \"WindowsTerminal\", \"Code\"):",
                Location = new Point(16, 14),
                AutoSize = true
            };
            page.Controls.Add(lbl);

            _excludedInput = new TextBox {
                Location = new Point(16, 40),
                Size = new Size(340, 26)
            };
            page.Controls.Add(_excludedInput);

            Button btnAdd = new Button {
                Text = "Exclude App",
                Location = new Point(366, 39),
                Size = new Size(106, 27),
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            btnAdd.Click += delegate {
                string proc = _excludedInput.Text.Trim();
                if (proc.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) {
                    proc = proc.Substring(0, proc.Length - 4);
                }
                if (proc.Length > 0) {
                    _settings.ExcludedApps.Add(proc);
                    SettingsManager.Save(_settings);
                    _excludedInput.Text = "";
                    RefreshExcludedList();
                }
            };
            page.Controls.Add(btnAdd);

            Button btnRemove = new Button {
                Text = "Remove Selected",
                Location = new Point(480, 39),
                Size = new Size(134, 27),
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            btnRemove.Click += delegate {
                if (_excludedList.SelectedItem != null) {
                    string proc = _excludedList.SelectedItem.ToString();
                    _settings.ExcludedApps.Remove(proc);
                    SettingsManager.Save(_settings);
                    RefreshExcludedList();
                }
            };
            page.Controls.Add(btnRemove);

            _excludedList = new ListBox {
                Location = new Point(16, 78),
                Size = new Size(612, 336),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                Font = new Font("Segoe UI", 10f)
            };
            page.Controls.Add(_excludedList);

            return page;
        }

        private void RefreshAllData() {
            _chkBar.Checked = _settings.ShowSuggestionBar;
            _chkCapI.Checked = _settings.AutoCapI;
            _chkCapSentence.Checked = _settings.AutoCapSentence;
            _chkUndo.Checked = _settings.BackspaceUndo;
            _chkFollowCaret.Checked = _settings.FollowCaret;
            _chkDark.Checked = _settings.DarkTheme;
            _chkStartup.Checked = _settings.StartWithWindows;

            RefreshPowerState();
            RefreshStats();
            RefreshDictionaryList();
            RefreshShortcutsList();
            RefreshExcludedList();
        }

        private void RefreshDictionaryList() {
            _dictList.Items.Clear();
            List<string> words = new List<string>(_settings.PersonalWords);
            words.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string w in words) _dictList.Items.Add(w);
        }

        private void RefreshShortcutsList() {
            _shortcutList.Items.Clear();
            List<string> keys = new List<string>(_settings.Shortcuts.Keys);
            keys.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string k in keys) {
                ListViewItem item = new ListViewItem(k);
                item.SubItems.Add(_settings.Shortcuts[k]);
                _shortcutList.Items.Add(item);
            }
        }

        private void RefreshExcludedList() {
            _excludedList.Items.Clear();
            List<string> apps = new List<string>(_settings.ExcludedApps);
            apps.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string a in apps) _excludedList.Items.Add(a);
        }

        private void ApplyTheme() {
            bool dark = _settings.DarkTheme;
            Color bg = dark ? Color.FromArgb(24, 27, 33) : Color.FromArgb(246, 248, 252);
            Color headerBg = dark ? Color.FromArgb(30, 34, 42) : Color.FromArgb(255, 255, 255);
            Color cardBg = dark ? Color.FromArgb(40, 45, 56) : Color.FromArgb(238, 242, 249);
            Color inputBg = dark ? Color.FromArgb(34, 38, 46) : Color.FromArgb(255, 255, 255);
            Color fg = dark ? Color.FromArgb(232, 236, 244) : Color.FromArgb(32, 33, 36);
            Color muted = dark ? Color.FromArgb(158, 167, 184) : Color.FromArgb(95, 99, 104);
            Color btnBg = dark ? Color.FromArgb(48, 54, 68) : Color.FromArgb(228, 233, 242);

            BackColor = bg;
            ForeColor = fg;
            _headerPanel.BackColor = headerBg;

            ApplyThemeRecursive(this, bg, headerBg, cardBg, inputBg, fg, muted, btnBg);
            RefreshPowerState();
        }

        private void ApplyThemeRecursive(Control parent, Color bg, Color headerBg, Color cardBg, Color inputBg, Color fg, Color muted, Color btnBg) {
            foreach (Control c in parent.Controls) {
                if (c == _btnPower) continue;
                string tag = c.Tag as string;

                if (c is TabPage) {
                    c.BackColor = bg;
                    c.ForeColor = fg;
                } else if (c is Panel && tag == "statcard") {
                    c.BackColor = cardBg;
                    c.ForeColor = fg;
                } else if (c is TextBox || c is ListBox || c is ListView) {
                    c.BackColor = inputBg;
                    c.ForeColor = fg;
                } else if (c is Button) {
                    c.BackColor = btnBg;
                    c.ForeColor = fg;
                } else if (c is GroupBox || c is CheckBox) {
                    c.BackColor = bg;
                    c.ForeColor = fg;
                } else if (c is Label) {
                    c.ForeColor = (tag == "muted") ? muted : fg;
                }

                if (c.HasChildren) {
                    ApplyThemeRecursive(c, bg, headerBg, cardBg, inputBg, fg, muted, btnBg);
                }
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e) {
            if (!_allowClose && e.CloseReason == CloseReason.UserClosing) {
                e.Cancel = true;
                Hide();
                return;
            }
            base.OnFormClosing(e);
        }

        public static Bitmap CreateGboardBitmap(int size) {
            Bitmap bmp = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bmp)) {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                using (SolidBrush bg = new SolidBrush(Color.FromArgb(26, 115, 232))) {
                    g.FillEllipse(bg, 1, 1, size - 2, size - 2);
                }

                using (Pen arcBlue = new Pen(Color.FromArgb(138, 180, 248), Math.Max(2f, size * 0.08f))) {
                    g.DrawArc(arcBlue, 3, 3, size - 6, size - 6, -40, 290);
                }

                using (Font f = new Font("Segoe UI", size * 0.48f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (SolidBrush white = new SolidBrush(Color.White)) {
                    StringFormat sf = new StringFormat {
                        Alignment = StringAlignment.Center,
                        LineAlignment = StringAlignment.Center
                    };
                    g.DrawString("G", f, white, new RectangleF(0, -size * 0.02f, size, size), sf);
                }
            }
            return bmp;
        }

        public static Icon CreateGboardIcon() {
            using (Bitmap bmp = CreateGboardBitmap(32)) {
                IntPtr hIcon = bmp.GetHicon();
                Icon temp = Icon.FromHandle(hIcon);
                return (Icon)temp.Clone();
            }
        }
    }
}
