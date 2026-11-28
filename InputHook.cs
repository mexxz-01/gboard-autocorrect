using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace GboardAutocorrect {
    public class UndoRecord {
        public string OriginalWord;
        public string ReplacedWord;
        public int DelimiterLen;
        public DateTime Timestamp;
    }

    public class HookStatusEventArgs : EventArgs {
        public SuggestionResult Suggestion;
        public Point AnchorScreenPoint;
        public bool HasCaretPoint;
    }

    public class InputHook : IDisposable {
        private const int WH_KEYBOARD_LL = 13;
        private const int WH_MOUSE_LL = 14;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_RBUTTONDOWN = 0x0204;

        private const int VK_BACK = 0x08;
        private const int VK_TAB = 0x09;
        private const int VK_RETURN = 0x0D;
        private const int VK_SHIFT = 0x10;
        private const int VK_CONTROL = 0x11;
        private const int VK_MENU = 0x12;
        private const int VK_CAPITAL = 0x14;
        private const int VK_ESCAPE = 0x1B;
        private const int VK_SPACE = 0x20;
        private const int VK_PRIOR = 0x21;
        private const int VK_NEXT = 0x22;
        private const int VK_END = 0x23;
        private const int VK_HOME = 0x24;
        private const int VK_LEFT = 0x25;
        private const int VK_UP = 0x26;
        private const int VK_RIGHT = 0x27;
        private const int VK_DOWN = 0x28;
        private const int VK_DELETE = 0x2E;
        private const int VK_LWIN = 0x5B;
        private const int VK_RWIN = 0x5C;

        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_UNICODE = 0x0004;
        private const uint MAPVK_VK_TO_VSC = 0;

        private static readonly UIntPtr InjectedTag = new UIntPtr(0x47424F41u); // "GBOA"

        private delegate IntPtr LowLevelProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT {
            public uint type;
            public INPUTUNION U;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct INPUTUNION {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HARDWAREINPUT {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamR;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct GUITHREADINFO {
            public int cbSize;
            public int flags;
            public IntPtr hwndActive;
            public IntPtr hwndFocus;
            public IntPtr hwndCapture;
            public IntPtr hwndMenuOwner;
            public IntPtr hwndMoveSize;
            public IntPtr hwndCaret;
            public RECT rcCaret;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern short GetKeyState(int nVirtKey);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern IntPtr GetKeyboardLayout(uint idThread);

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKeyEx(uint uCode, uint uMapType, IntPtr dwhkl);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int ToUnicodeEx(uint wVirtKey, uint wScanCode, byte[] lpKeyState,
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pwszBuff, int cchBuff, uint wFlags, IntPtr dwhkl);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        private static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        private readonly AppSettings _settings;
        private readonly GboardEngine _engine;
        private readonly Control _uiInvoker;

        private LowLevelProc _kbdProc;
        private LowLevelProc _mouseProc;
        private IntPtr _kbdHook = IntPtr.Zero;
        private IntPtr _mouseHook = IntPtr.Zero;

        private readonly StringBuilder _wordBuffer = new StringBuilder();
        private bool _skipCurrentToken = false;
        private bool _afterSentenceEnd = true;
        private char _prevBoundaryChar = ' ';
        private UndoRecord _lastUndo = null;

        private IntPtr _cachedHwnd = IntPtr.Zero;
        private string _cachedProcName = "";
        private DateTime _cachedProcTime = DateTime.MinValue;
        private IntPtr _suggestionBarHandle = IntPtr.Zero;

        public event EventHandler<HookStatusEventArgs> SuggestionsUpdated;
        public event EventHandler ToggleRequested;
        public event EventHandler StatsChanged;

        public InputHook(AppSettings settings, GboardEngine engine, Control uiInvoker) {
            _settings = settings;
            _engine = engine;
            _uiInvoker = uiInvoker;
        }

        public void SetSuggestionBarHandle(IntPtr handle) {
            _suggestionBarHandle = handle;
        }

        public void Install() {
            _kbdProc = KeyboardCallback;
            _mouseProc = MouseCallback;
            using (Process curProc = Process.GetCurrentProcess())
            using (ProcessModule curMod = curProc.MainModule) {
                IntPtr hMod = GetModuleHandle(curMod.ModuleName);
                _kbdHook = SetWindowsHookEx(WH_KEYBOARD_LL, _kbdProc, hMod, 0);
                _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, hMod, 0);
            }
        }

        public void ResetBuffer() {
            _wordBuffer.Clear();
            _skipCurrentToken = false;
            _lastUndo = null;
            NotifySuggestions(null);
        }

        public void ApplyChipSuggestion(string chosenWord) {
            if (string.IsNullOrEmpty(chosenWord)) return;
            string current = _wordBuffer.ToString();
            if (current.Length == 0) return;

            _lastUndo = new UndoRecord {
                OriginalWord = current,
                ReplacedWord = chosenWord,
                DelimiterLen = 1,
                Timestamp = DateTime.UtcNow
            };

            _wordBuffer.Clear();
            _skipCurrentToken = false;
            _afterSentenceEnd = false;
            _prevBoundaryChar = ' ';

            SendReplacement(current.Length, chosenWord, true, ' ', false);
            RecordCorrectionStat();
            NotifySuggestions(null);
        }

        private IntPtr MouseCallback(int nCode, IntPtr wParam, IntPtr lParam) {
            if (nCode >= 0) {
                int msg = wParam.ToInt32();
                if (msg == WM_LBUTTONDOWN || msg == WM_RBUTTONDOWN) {
                    // If clicking inside our own floating suggestion bar, don't reset buffer before click handler runs
                    IntPtr fg = GetForegroundWindow();
                    if (_suggestionBarHandle == IntPtr.Zero || !IsMouseOverSuggestionBar()) {
                        if (_wordBuffer.Length > 0 || _lastUndo != null) {
                            _wordBuffer.Clear();
                            _skipCurrentToken = false;
                            _lastUndo = null;
                            BeginNotifySuggestions(null);
                        }
                    }
                }
            }
            return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        private bool IsMouseOverSuggestionBar() {
            if (_suggestionBarHandle == IntPtr.Zero) return false;
            RECT r;
            if (!GetWindowRect(_suggestionBarHandle, out r)) return false;
            Point pt = Cursor.Position;
            return pt.X >= r.Left && pt.X <= r.Right && pt.Y >= r.Top && pt.Y <= r.Bottom;
        }

        private IntPtr KeyboardCallback(int nCode, IntPtr wParam, IntPtr lParam) {
            if (nCode < 0) {
                return CallNextHookEx(_kbdHook, nCode, wParam, lParam);
            }

            int msg = wParam.ToInt32();
            if (msg != WM_KEYDOWN && msg != WM_SYSKEYDOWN) {
                return CallNextHookEx(_kbdHook, nCode, wParam, lParam);
            }

            KBDLLHOOKSTRUCT kb = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));

            // Ignore keystrokes injected by GboardAutocorrect itself
            if (kb.dwExtraInfo == InjectedTag) {
                return CallNextHookEx(_kbdHook, nCode, wParam, lParam);
            }

            uint vk = kb.vkCode;
            bool ctrlDown = IsKeyDown(VK_CONTROL);
            bool altDown = IsKeyDown(VK_MENU);
            bool winDown = IsKeyDown(VK_LWIN) || IsKeyDown(VK_RWIN);

            // Global Hotkey: Ctrl + Alt + G toggles active state
            if (ctrlDown && altDown && !winDown && vk == (uint)Keys.G) {
                if (ToggleRequested != null) {
                    _uiInvoker.BeginInvoke(ToggleRequested, this, EventArgs.Empty);
                }
                return (IntPtr)1;
            }

            if (!_settings.Enabled) {
                return CallNextHookEx(_kbdHook, nCode, wParam, lParam);
            }

            // Skip modifier-only keys
            if (vk == VK_SHIFT || vk == 0xA0 || vk == 0xA1 ||
                vk == VK_CONTROL || vk == 0xA2 || vk == 0xA3 ||
                vk == VK_MENU || vk == 0xA4 || vk == 0xA5 ||
                vk == VK_LWIN || vk == VK_RWIN || vk == VK_CAPITAL) {
                return CallNextHookEx(_kbdHook, nCode, wParam, lParam);
            }

            // Skip if foreground process is in ExcludedApps
            if (IsForegroundExcluded()) {
                if (_wordBuffer.Length > 0 || _lastUndo != null) {
                    _wordBuffer.Clear();
                    _skipCurrentToken = false;
                    _lastUndo = null;
                    BeginNotifySuggestions(null);
                }
                return CallNextHookEx(_kbdHook, nCode, wParam, lParam);
            }

            // Any Ctrl / Alt / Win shortcut resets buffer
            if (ctrlDown || altDown || winDown) {
                _wordBuffer.Clear();
                _skipCurrentToken = false;
                _lastUndo = null;
                BeginNotifySuggestions(null);
                return CallNextHookEx(_kbdHook, nCode, wParam, lParam);
            }

            // Navigation keys reset buffer
            if (vk == VK_LEFT || vk == VK_RIGHT || vk == VK_UP || vk == VK_DOWN ||
                vk == VK_HOME || vk == VK_END || vk == VK_PRIOR || vk == VK_NEXT ||
                vk == VK_DELETE || vk == VK_ESCAPE || vk == VK_TAB) {
                _wordBuffer.Clear();
                _skipCurrentToken = false;
                _lastUndo = null;
                if (vk == VK_ESCAPE) _afterSentenceEnd = false;
                BeginNotifySuggestions(null);
                return CallNextHookEx(_kbdHook, nCode, wParam, lParam);
            }

            // Backspace handling + Gboard Backspace-to-Undo
            if (vk == VK_BACK) {
                if (_settings.BackspaceUndo && _lastUndo != null &&
                    (DateTime.UtcNow - _lastUndo.Timestamp).TotalSeconds <= 6.0) {
                    UndoRecord undo = _lastUndo;
                    _lastUndo = null;
                    _engine.MarkSessionIgnored(undo.OriginalWord);
                    _wordBuffer.Clear();
                    _wordBuffer.Append(undo.OriginalWord);
                    _skipCurrentToken = false;

                    int deleteCount = undo.ReplacedWord.Length + undo.DelimiterLen;
                    string restore = undo.OriginalWord;
                    SendReplacement(deleteCount, restore, false, '\0', false);
                    _uiInvoker.BeginInvoke((MethodInvoker)delegate {
                        _settings.TotalUndone++;
                        if (StatsChanged != null) StatsChanged(this, EventArgs.Empty);
                        UpdateSuggestionsNow();
                    });
                    return (IntPtr)1;
                }

                _lastUndo = null;
                if (_wordBuffer.Length > 0) {
                    _wordBuffer.Remove(_wordBuffer.Length - 1, 1);
                    if (_wordBuffer.Length == 0) {
                        _skipCurrentToken = false;
                        BeginNotifySuggestions(null);
                    } else {
                        BeginUpdateSuggestions();
                    }
                } else {
                    BeginNotifySuggestions(null);
                }
                return CallNextHookEx(_kbdHook, nCode, wParam, lParam);
            }

            // Translate VK to character in foreground layout
            char ch;
            bool isEnter = (vk == VK_RETURN);
            if (isEnter) {
                ch = '\n';
            } else if (vk == VK_SPACE) {
                ch = ' ';
            } else {
                if (!TryTranslateKey(vk, kb.scanCode, out ch)) {
                    return CallNextHookEx(_kbdHook, nCode, wParam, lParam);
                }
            }

            // Word characters: letters, digits (mark skip), internal apostrophe
            if (!isEnter && (char.IsLetterOrDigit(ch) || (ch == '\'' && _wordBuffer.Length > 0))) {
                _lastUndo = null;
                if (_wordBuffer.Length == 0 && (_prevBoundaryChar == '@' || _prevBoundaryChar == '/' || _prevBoundaryChar == '\\' || _prevBoundaryChar == '_')) {
                    _skipCurrentToken = true;
                }
                if (char.IsDigit(ch)) {
                    _skipCurrentToken = true;
                }

                if (_wordBuffer.Length < 40) {
                    _wordBuffer.Append(ch);
                } else {
                    _skipCurrentToken = true;
                }

                if (!_skipCurrentToken) {
                    BeginUpdateSuggestions();
                } else {
                    BeginNotifySuggestions(null);
                }
                return CallNextHookEx(_kbdHook, nCode, wParam, lParam);
            }

            // Delimiters that trigger autocorrect
            bool isCommitDelim = isEnter || ch == ' ' || ch == '.' || ch == ',' || ch == '!' ||
                                 ch == '?' || ch == ';' || ch == ':';

            if (isCommitDelim) {
                string token = _wordBuffer.ToString();
                bool canCheck = token.Length > 0 && !_skipCurrentToken;
                bool sentenceStart = _afterSentenceEnd;

                // Reset word state immediately
                _wordBuffer.Clear();
                _skipCurrentToken = false;
                _prevBoundaryChar = ch;

                if (ch == '.' || ch == '!' || ch == '?' || isEnter) {
                    _afterSentenceEnd = true;
                } else if (ch != ' ') {
                    _afterSentenceEnd = false;
                } else {
                    // Space keeps _afterSentenceEnd if it was already true (". ")
                }

                if (canCheck) {
                    CommitResult commit = _engine.EvaluateForCommit(token, sentenceStart);
                    if (commit.ShouldReplace) {
                        _lastUndo = new UndoRecord {
                            OriginalWord = token,
                            ReplacedWord = commit.Replacement,
                            DelimiterLen = 1,
                            Timestamp = DateTime.UtcNow
                        };

                        char delimChar = ch;
                        bool sendEnter = isEnter;
                        int backCount = token.Length;
                        string repText = commit.Replacement;

                        SendReplacement(backCount, repText, true, delimChar, sendEnter);
                        _uiInvoker.BeginInvoke((MethodInvoker)delegate {
                            RecordCorrectionStat();
                            NotifySuggestions(null);
                        });
                        return (IntPtr)1;
                    }
                }

                _lastUndo = null;
                BeginNotifySuggestions(null);
                return CallNextHookEx(_kbdHook, nCode, wParam, lParam);
            }

            // Any other punctuation/symbol (@, /, \, _, -, etc.)
            _wordBuffer.Clear();
            _skipCurrentToken = false;
            _lastUndo = null;
            _prevBoundaryChar = ch;
            _afterSentenceEnd = false;
            BeginNotifySuggestions(null);
            return CallNextHookEx(_kbdHook, nCode, wParam, lParam);
        }

        private void RecordCorrectionStat() {
            string today = DateTime.Now.ToString("yyyy-MM-dd");
            if (_settings.TodayDate != today) {
                _settings.TodayDate = today;
                _settings.TodayCorrected = 0;
            }
            _settings.TotalCorrected++;
            _settings.TodayCorrected++;
            if (StatsChanged != null) {
                StatsChanged(this, EventArgs.Empty);
            }
        }

        private void BeginUpdateSuggestions() {
            if (!_settings.ShowSuggestionBar) return;
            _uiInvoker.BeginInvoke((MethodInvoker)delegate {
                UpdateSuggestionsNow();
            });
        }

        private void UpdateSuggestionsNow() {
            if (!_settings.ShowSuggestionBar || _wordBuffer.Length == 0 || _skipCurrentToken) {
                NotifySuggestions(null);
                return;
            }
            string w = _wordBuffer.ToString();
            SuggestionResult res = _engine.Evaluate(w);
            NotifySuggestions(res);
        }

        private void BeginNotifySuggestions(SuggestionResult res) {
            _uiInvoker.BeginInvoke((MethodInvoker)delegate {
                NotifySuggestions(res);
            });
        }

        private void NotifySuggestions(SuggestionResult res) {
            if (SuggestionsUpdated == null) return;
            Point anchor;
            bool hasCaret = TryGetCaretOrWindowAnchor(out anchor);
            SuggestionsUpdated(this, new HookStatusEventArgs {
                Suggestion = res,
                AnchorScreenPoint = anchor,
                HasCaretPoint = hasCaret
            });
        }

        private bool TryGetCaretOrWindowAnchor(out Point pt) {
            pt = Point.Empty;
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;

            uint pid;
            uint tid = GetWindowThreadProcessId(fg, out pid);
            GUITHREADINFO gui = new GUITHREADINFO();
            gui.cbSize = Marshal.SizeOf(typeof(GUITHREADINFO));
            if (GetGUIThreadInfo(tid, ref gui) && gui.hwndCaret != IntPtr.Zero) {
                if (gui.rcCaret.Right > gui.rcCaret.Left || gui.rcCaret.Bottom > gui.rcCaret.Top) {
                    POINT p = new POINT { X = gui.rcCaret.Left, Y = gui.rcCaret.Bottom };
                    if (ClientToScreen(gui.hwndCaret, ref p)) {
                        pt = new Point(p.X, p.Y);
                        return true;
                    }
                }
            }

            RECT wr;
            if (GetWindowRect(fg, out wr) && wr.Right > wr.Left && wr.Bottom > wr.Top) {
                pt = new Point((wr.Left + wr.Right) / 2, wr.Bottom - 24);
                return false;
            }
            return false;
        }

        private bool IsForegroundExcluded() {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;

            DateTime now = DateTime.UtcNow;
            if (fg != _cachedHwnd || (now - _cachedProcTime).TotalMilliseconds > 600) {
                _cachedHwnd = fg;
                _cachedProcTime = now;
                _cachedProcName = "";
                try {
                    uint pid;
                    GetWindowThreadProcessId(fg, out pid);
                    if (pid != 0) {
                        using (Process p = Process.GetProcessById((int)pid)) {
                            _cachedProcName = p.ProcessName;
                        }
                    }
                } catch {
                    _cachedProcName = "";
                }
            }

            if (string.IsNullOrEmpty(_cachedProcName)) return false;
            return _settings.ExcludedApps.Contains(_cachedProcName);
        }

        private static bool IsKeyDown(int vk) {
            return (GetAsyncKeyState(vk) & 0x8000) != 0;
        }

        private bool TryTranslateKey(uint vk, uint scanCode, out char ch) {
            ch = '\0';
            IntPtr fg = GetForegroundWindow();
            uint pid;
            uint tid = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out pid) : 0;
            IntPtr layout = GetKeyboardLayout(tid);

            byte[] keyState = new byte[256];
            if (IsKeyDown(VK_SHIFT) || IsKeyDown(0xA0) || IsKeyDown(0xA1)) {
                keyState[VK_SHIFT] = 0x80;
            }
            if ((GetKeyState(VK_CAPITAL) & 0x0001) != 0) {
                keyState[VK_CAPITAL] = 0x01;
            }

            uint sc = scanCode != 0 ? scanCode : MapVirtualKeyEx(vk, MAPVK_VK_TO_VSC, layout);
            StringBuilder sb = new StringBuilder(4);
            // Bit 2 (0x04) in wFlags prevents modifying dead-key state on Windows 10 1607+
            int rc = ToUnicodeEx(vk, sc, keyState, sb, sb.Capacity, 0x04, layout);
            if (rc == 1 && sb.Length == 1) {
                ch = sb[0];
                return true;
            }
            return false;
        }

        private static void SendReplacement(int backspaceCount, string replacement, bool sendDelimiter, char delimiter, bool isEnter) {
            List<INPUT> inputs = new List<INPUT>(backspaceCount * 2 + replacement.Length * 2 + 4);

            for (int i = 0; i < backspaceCount; i++) {
                inputs.Add(MakeVkInput(VK_BACK, false));
                inputs.Add(MakeVkInput(VK_BACK, true));
            }

            for (int i = 0; i < replacement.Length; i++) {
                char c = replacement[i];
                inputs.Add(MakeUnicodeInput(c, false));
                inputs.Add(MakeUnicodeInput(c, true));
            }

            if (sendDelimiter) {
                if (isEnter) {
                    inputs.Add(MakeVkInput(VK_RETURN, false));
                    inputs.Add(MakeVkInput(VK_RETURN, true));
                } else if (delimiter == ' ') {
                    inputs.Add(MakeVkInput(VK_SPACE, false));
                    inputs.Add(MakeVkInput(VK_SPACE, true));
                } else {
                    inputs.Add(MakeUnicodeInput(delimiter, false));
                    inputs.Add(MakeUnicodeInput(delimiter, true));
                }
            }

            if (inputs.Count > 0) {
                INPUT[] arr = inputs.ToArray();
                SendInput((uint)arr.Length, arr, Marshal.SizeOf(typeof(INPUT)));
            }
        }

        private static INPUT MakeVkInput(ushort vk, bool keyUp) {
            INPUT inp = new INPUT();
            inp.type = INPUT_KEYBOARD;
            inp.U.ki.wVk = vk;
            inp.U.ki.wScan = 0;
            inp.U.ki.dwFlags = keyUp ? KEYEVENTF_KEYUP : 0;
            inp.U.ki.time = 0;
            inp.U.ki.dwExtraInfo = InjectedTag;
            return inp;
        }

        private static INPUT MakeUnicodeInput(char ch, bool keyUp) {
            INPUT inp = new INPUT();
            inp.type = INPUT_KEYBOARD;
            inp.U.ki.wVk = 0;
            inp.U.ki.wScan = (ushort)ch;
            inp.U.ki.dwFlags = KEYEVENTF_UNICODE | (keyUp ? KEYEVENTF_KEYUP : 0);
            inp.U.ki.time = 0;
            inp.U.ki.dwExtraInfo = InjectedTag;
            return inp;
        }

        public void Dispose() {
            if (_kbdHook != IntPtr.Zero) {
                UnhookWindowsHookEx(_kbdHook);
                _kbdHook = IntPtr.Zero;
            }
            if (_mouseHook != IntPtr.Zero) {
                UnhookWindowsHookEx(_mouseHook);
                _mouseHook = IntPtr.Zero;
            }
        }
    }
}
