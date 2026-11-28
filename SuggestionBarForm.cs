using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace GboardAutocorrect {
    public class SuggestionBarForm : Form {
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_TOPMOST = 0x00000008;
        private const int WM_MOUSEACTIVATE = 0x0021;
        private const int MA_NOACTIVATE = 3;

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;

        private readonly AppSettings _settings;
        private SuggestionResult _current;
        private readonly Rectangle[] _chipRects = new Rectangle[3];
        private readonly string[] _chipTexts = new string[3];
        private int _chipCount = 0;
        private int _hoverIndex = -1;

        private bool _dragging = false;
        private Point _dragStartMouse;
        private Point _dragStartForm;
        private bool _movedDuringDrag = false;
        private bool _hasUserPin = false;

        private readonly Timer _hideTimer;

        public event Action<string, bool> ChipClicked; // (word, addToDict)
        public event Action OpenSettingsRequested;
        public event Action HideBarRequested;

        public SuggestionBarForm(AppSettings settings) {
            _settings = settings;
            _hasUserPin = (_settings.BarX >= 0 && _settings.BarY >= 0);

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Size = new Size(340, 44);
            BackColor = Color.FromArgb(27, 30, 36);

            _hideTimer = new Timer();
            _hideTimer.Interval = 4000;
            _hideTimer.Tick += delegate {
                _hideTimer.Stop();
                HideBar();
            };

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Open Gboard Settings", null, delegate {
                if (OpenSettingsRequested != null) OpenSettingsRequested();
            });
            menu.Items.Add("Reset Position (Follow Caret)", null, delegate {
                _hasUserPin = false;
                _settings.BarX = -1;
                _settings.BarY = -1;
                SettingsManager.Save(_settings);
            });
            menu.Items.Add("Hide Floating Bar", null, delegate {
                if (HideBarRequested != null) HideBarRequested();
            });
            ContextMenuStrip = menu;
        }

        protected override bool ShowWithoutActivation {
            get { return true; }
        }

        protected override CreateParams CreateParams {
            get {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST;
                return cp;
            }
        }

        protected override void WndProc(ref Message m) {
            if (m.Msg == WM_MOUSEACTIVATE) {
                m.Result = (IntPtr)MA_NOACTIVATE;
                return;
            }
            base.WndProc(ref m);
        }

        public void UpdateSuggestion(SuggestionResult result, Point anchor, bool hasCaret) {
            if (!_settings.Enabled || !_settings.ShowSuggestionBar || result == null ||
                result.Chips == null || result.Chips.Length == 0) {
                HideBar();
                return;
            }

            _current = result;
            _chipCount = Math.Min(3, result.Chips.Length);
            for (int i = 0; i < 3; i++) {
                _chipTexts[i] = i < _chipCount ? result.Chips[i] : "";
                _chipRects[i] = Rectangle.Empty;
            }
            _hoverIndex = -1;

            RecalculateSizeAndLayout();
            PositionNearAnchor(anchor, hasCaret);

            if (!Visible) {
                SetWindowPos(Handle, HWND_TOPMOST, Left, Top, Width, Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
                Visible = true;
            } else {
                SetWindowPos(Handle, HWND_TOPMOST, Left, Top, Width, Height, SWP_NOACTIVATE | SWP_NOSIZE);
            }

            _hideTimer.Stop();
            _hideTimer.Start();
            Invalidate();
        }

        public void HideBar() {
            _hideTimer.Stop();
            _current = null;
            _chipCount = 0;
            if (Visible) {
                Visible = false;
            }
        }

        private void RecalculateSizeAndLayout() {
            int padX = 10;
            int gap = 6;
            int badgeW = 24;
            int totalW = padX + badgeW + gap;

            using (Graphics g = CreateGraphics())
            using (Font normalFont = new Font("Segoe UI", 9.75f, FontStyle.Regular))
            using (Font boldFont = new Font("Segoe UI", 9.75f, FontStyle.Bold)) {
                for (int i = 0; i < _chipCount; i++) {
                    bool isCenterHighlight = (i == 1 && _current != null && _current.CenterIsAutoCorrect);
                    string label = FormatChipLabel(i, _chipTexts[i]);
                    SizeF sz = g.MeasureString(label, isCenterHighlight ? boldFont : normalFont);
                    int chipW = Math.Max(64, (int)Math.Ceiling(sz.Width) + 22);
                    if (chipW > 180) chipW = 180;
                    _chipRects[i] = new Rectangle(totalW, 6, chipW, 32);
                    totalW += chipW + gap;
                }
            }

            totalW += padX - gap;
            if (totalW < 180) totalW = 180;
            Size = new Size(totalW, 44);
            ApplyRoundedRegion(16);
        }

        private string FormatChipLabel(int idx, string text) {
            if (idx == 0 && _current != null && !_current.IsValidWord && _current.CenterIsAutoCorrect) {
                return "\"" + text + "\"";
            }
            return text;
        }

        private void ApplyRoundedRegion(int radius) {
            using (GraphicsPath path = CreateRoundedRectPath(new Rectangle(0, 0, Width, Height), radius)) {
                Region = new Region(path);
            }
        }

        private void PositionNearAnchor(Point anchor, bool hasCaret) {
            Point target;
            if (_hasUserPin && !_settings.FollowCaret) {
                target = new Point(_settings.BarX, _settings.BarY);
            } else if (_hasUserPin && !hasCaret) {
                target = new Point(_settings.BarX, _settings.BarY);
            } else if (hasCaret) {
                target = new Point(anchor.X - 24, anchor.Y + 8);
            } else if (anchor != Point.Empty) {
                target = new Point(anchor.X - Width / 2, anchor.Y - Height - 16);
            } else {
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                target = new Point(wa.Left + (wa.Width - Width) / 2, wa.Bottom - Height - 32);
            }

            Screen scr = Screen.FromPoint(target);
            Rectangle area = scr.WorkingArea;
            int x = Math.Max(area.Left + 8, Math.Min(target.X, area.Right - Width - 8));
            int y = target.Y;

            if (hasCaret && y + Height > area.Bottom - 8) {
                // Flip above caret if near bottom edge
                y = anchor.Y - Height - 28;
            }
            y = Math.Max(area.Top + 8, Math.Min(y, area.Bottom - Height - 8));

            Location = new Point(x, y);
        }

        protected override void OnPaint(PaintEventArgs e) {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            bool dark = _settings.DarkTheme;
            Color bg = dark ? Color.FromArgb(28, 31, 38) : Color.FromArgb(242, 244, 248);
            Color border = dark ? Color.FromArgb(58, 65, 80) : Color.FromArgb(208, 214, 224);
            Color pillBg = dark ? Color.FromArgb(43, 48, 59) : Color.FromArgb(255, 255, 255);
            Color pillHover = dark ? Color.FromArgb(58, 65, 80) : Color.FromArgb(232, 238, 248);
            Color centerBg = dark ? Color.FromArgb(36, 59, 99) : Color.FromArgb(211, 227, 253);
            Color centerBorder = dark ? Color.FromArgb(102, 157, 246) : Color.FromArgb(27, 110, 243);
            Color textNormal = dark ? Color.FromArgb(228, 232, 240) : Color.FromArgb(32, 33, 36);
            Color textCenter = dark ? Color.FromArgb(174, 203, 250) : Color.FromArgb(11, 87, 208);
            Color textMuted = dark ? Color.FromArgb(164, 173, 190) : Color.FromArgb(95, 99, 104);

            Rectangle full = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath bgPath = CreateRoundedRectPath(full, 16))
            using (SolidBrush bgBrush = new SolidBrush(bg))
            using (Pen borderPen = new Pen(border, 1.2f)) {
                g.FillPath(bgBrush, bgPath);
                g.DrawPath(borderPen, bgPath);
            }

            // Gboard mini 'G' badge on the left (also acts as drag grip)
            Rectangle badgeRect = new Rectangle(10, 10, 24, 24);
            using (SolidBrush badgeBrush = new SolidBrush(Color.FromArgb(26, 115, 232)))
            using (Font gFont = new Font("Segoe UI", 9.5f, FontStyle.Bold))
            using (SolidBrush whiteBrush = new SolidBrush(Color.White)) {
                g.FillEllipse(badgeBrush, badgeRect);
                StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString("G", gFont, whiteBrush, new RectangleF(badgeRect.X, badgeRect.Y - 0.5f, badgeRect.Width, badgeRect.Height), sf);
            }

            using (Font normalFont = new Font("Segoe UI", 9.5f, FontStyle.Regular))
            using (Font boldFont = new Font("Segoe UI", 9.5f, FontStyle.Bold)) {
                StringFormat sf = new StringFormat {
                    Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Center,
                    Trimming = StringTrimming.EllipsisCharacter,
                    FormatFlags = StringFormatFlags.NoWrap
                };

                for (int i = 0; i < _chipCount; i++) {
                    Rectangle r = _chipRects[i];
                    bool isCenterAuto = (i == 1 && _current != null && _current.CenterIsAutoCorrect);
                    bool isHovered = (_hoverIndex == i);

                    Color fill = isCenterAuto ? centerBg : (isHovered ? pillHover : pillBg);
                    Color fg = isCenterAuto ? textCenter : (i == 0 && _current != null && !_current.IsValidWord ? textMuted : textNormal);

                    using (GraphicsPath cp = CreateRoundedRectPath(r, 12))
                    using (SolidBrush pb = new SolidBrush(fill)) {
                        g.FillPath(pb, cp);
                        if (isCenterAuto) {
                            using (Pen pPen = new Pen(centerBorder, 1.2f)) {
                                g.DrawPath(pPen, cp);
                            }
                        } else if (!dark) {
                            using (Pen pPen = new Pen(Color.FromArgb(222, 226, 232), 1f)) {
                                g.DrawPath(pPen, cp);
                            }
                        }
                    }

                    string label = FormatChipLabel(i, _chipTexts[i]);
                    using (SolidBrush tb = new SolidBrush(fg)) {
                        g.DrawString(label, isCenterAuto ? boldFont : normalFont, tb, r, sf);
                    }
                }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            if (_dragging) {
                int dx = Cursor.Position.X - _dragStartMouse.X;
                int dy = Cursor.Position.Y - _dragStartMouse.Y;
                if (Math.Abs(dx) > 3 || Math.Abs(dy) > 3) {
                    _movedDuringDrag = true;
                    Location = new Point(_dragStartForm.X + dx, _dragStartForm.Y + dy);
                }
                return;
            }

            int hit = HitTestChip(e.Location);
            if (hit != _hoverIndex) {
                _hoverIndex = hit;
                Cursor = hit >= 0 ? Cursors.Hand : Cursors.SizeAll;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e) {
            base.OnMouseLeave(e);
            if (_hoverIndex != -1) {
                _hoverIndex = -1;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) {
                _dragging = true;
                _movedDuringDrag = false;
                _dragStartMouse = Cursor.Position;
                _dragStartForm = Location;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e) {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left) {
                bool wasMoved = _movedDuringDrag;
                _dragging = false;
                _movedDuringDrag = false;

                if (wasMoved) {
                    _hasUserPin = true;
                    _settings.BarX = Location.X;
                    _settings.BarY = Location.Y;
                    SettingsManager.Save(_settings);
                    return;
                }

                int hit = HitTestChip(e.Location);
                if (hit >= 0 && hit < _chipCount) {
                    string word = _chipTexts[hit];
                    bool addToDict = (hit == 0 && _current != null && !_current.IsValidWord && _current.CenterIsAutoCorrect);
                    if (ChipClicked != null) {
                        ChipClicked(word, addToDict);
                    }
                }
            }
        }

        private int HitTestChip(Point pt) {
            for (int i = 0; i < _chipCount; i++) {
                if (_chipRects[i].Contains(pt)) return i;
            }
            return -1;
        }

        private static GraphicsPath CreateRoundedRectPath(Rectangle bounds, int radius) {
            int d = radius * 2;
            GraphicsPath path = new GraphicsPath();
            if (d > bounds.Width) d = bounds.Width;
            if (d > bounds.Height) d = bounds.Height;
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
