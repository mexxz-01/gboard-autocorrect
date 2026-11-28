using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace GboardAutocorrect {
    public class AppSettings {
        public bool Enabled { get; set; }
        public bool ShowSuggestionBar { get; set; }
        public bool DarkTheme { get; set; }
        public bool AutoCapI { get; set; }
        public bool AutoCapSentence { get; set; }
        public bool BackspaceUndo { get; set; }
        public bool FollowCaret { get; set; }
        public bool StartWithWindows { get; set; }
        public int BarX { get; set; }
        public int BarY { get; set; }
        public int TotalCorrected { get; set; }
        public int TodayCorrected { get; set; }
        public int TotalUndone { get; set; }
        public string TodayDate { get; set; }
        public HashSet<string> ExcludedApps { get; private set; }
        public HashSet<string> PersonalWords { get; private set; }
        public Dictionary<string, string> Shortcuts { get; private set; }

        public AppSettings() {
            Enabled = true;
            ShowSuggestionBar = true;
            DarkTheme = true;
            AutoCapI = true;
            AutoCapSentence = false;
            BackspaceUndo = true;
            FollowCaret = true;
            StartWithWindows = false;
            BarX = -1;
            BarY = -1;
            TodayDate = DateTime.Now.ToString("yyyy-MM-dd");

            ExcludedApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
                "cmd",
                "powershell",
                "pwsh",
                "windowsterminal",
                "conhost",
                "code",
                "devenv",
                "mintty",
                "putty"
            };

            PersonalWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
                "gboard",
                "autocorrect",
                "chatgpt",
                "github",
                "vscode",
                "wifi"
            };

            Shortcuts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
                { "omw", "On my way!" },
                { "brb", "Be right back" },
                { "idk", "I don't know" },
                { "tbh", "to be honest" },
                { "ty", "Thank you" }
            };
        }
    }

    public static class SettingsManager {
        private static readonly string AppDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "GboardAutocorrect"
        );
        private static readonly string SettingsPath = Path.Combine(AppDir, "settings.ini");
        private static readonly string PersonalPath = Path.Combine(AppDir, "personal_words.txt");
        private static readonly string ShortcutsPath = Path.Combine(AppDir, "shortcuts.txt");

        private const string RunRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "GboardAutocorrect";

        public static AppSettings Load() {
            AppSettings s = new AppSettings();
            try {
                if (!Directory.Exists(AppDir)) {
                    Directory.CreateDirectory(AppDir);
                }

                if (File.Exists(SettingsPath)) {
                    string[] lines = File.ReadAllLines(SettingsPath, Encoding.UTF8);
                    foreach (string raw in lines) {
                        int idx = raw.IndexOf('=');
                        if (idx <= 0) continue;
                        string key = raw.Substring(0, idx).Trim();
                        string val = raw.Substring(idx + 1).Trim();
                        switch (key) {
                            case "Enabled": s.Enabled = ParseBool(val, true); break;
                            case "ShowSuggestionBar": s.ShowSuggestionBar = ParseBool(val, true); break;
                            case "DarkTheme": s.DarkTheme = ParseBool(val, true); break;
                            case "AutoCapI": s.AutoCapI = ParseBool(val, true); break;
                            case "AutoCapSentence": s.AutoCapSentence = ParseBool(val, false); break;
                            case "BackspaceUndo": s.BackspaceUndo = ParseBool(val, true); break;
                            case "FollowCaret": s.FollowCaret = ParseBool(val, true); break;
                            case "StartWithWindows": s.StartWithWindows = ParseBool(val, false); break;
                            case "BarX": s.BarX = ParseInt(val, -1); break;
                            case "BarY": s.BarY = ParseInt(val, -1); break;
                            case "TotalCorrected": s.TotalCorrected = ParseInt(val, 0); break;
                            case "TodayCorrected": s.TodayCorrected = ParseInt(val, 0); break;
                            case "TotalUndone": s.TotalUndone = ParseInt(val, 0); break;
                            case "TodayDate": s.TodayDate = val; break;
                            case "ExcludedApps":
                                s.ExcludedApps.Clear();
                                if (!string.IsNullOrEmpty(val)) {
                                    string[] parts = val.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                                    foreach (string p in parts) {
                                        string clean = p.Trim();
                                        if (clean.Length > 0) s.ExcludedApps.Add(clean);
                                    }
                                }
                                break;
                        }
                    }
                }

                string today = DateTime.Now.ToString("yyyy-MM-dd");
                if (s.TodayDate != today) {
                    s.TodayDate = today;
                    s.TodayCorrected = 0;
                }

                if (File.Exists(PersonalPath)) {
                    s.PersonalWords.Clear();
                    foreach (string line in File.ReadAllLines(PersonalPath, Encoding.UTF8)) {
                        string w = line.Trim();
                        if (w.Length > 0) s.PersonalWords.Add(w);
                    }
                }

                if (File.Exists(ShortcutsPath)) {
                    s.Shortcuts.Clear();
                    foreach (string line in File.ReadAllLines(ShortcutsPath, Encoding.UTF8)) {
                        int sep = line.IndexOf('\t');
                        if (sep <= 0) sep = line.IndexOf('=');
                        if (sep > 0) {
                            string k = line.Substring(0, sep).Trim();
                            string v = line.Substring(sep + 1).Trim();
                            if (k.Length > 0 && v.Length > 0) {
                                s.Shortcuts[k] = v;
                            }
                        }
                    }
                }

                s.StartWithWindows = IsStartupEnabled();
            } catch {
                // Keep defaults on IO failure
            }
            return s;
        }

        public static void Save(AppSettings s) {
            try {
                if (!Directory.Exists(AppDir)) {
                    Directory.CreateDirectory(AppDir);
                }

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("Enabled=" + (s.Enabled ? "1" : "0"));
                sb.AppendLine("ShowSuggestionBar=" + (s.ShowSuggestionBar ? "1" : "0"));
                sb.AppendLine("DarkTheme=" + (s.DarkTheme ? "1" : "0"));
                sb.AppendLine("AutoCapI=" + (s.AutoCapI ? "1" : "0"));
                sb.AppendLine("AutoCapSentence=" + (s.AutoCapSentence ? "1" : "0"));
                sb.AppendLine("BackspaceUndo=" + (s.BackspaceUndo ? "1" : "0"));
                sb.AppendLine("FollowCaret=" + (s.FollowCaret ? "1" : "0"));
                sb.AppendLine("StartWithWindows=" + (s.StartWithWindows ? "1" : "0"));
                sb.AppendLine("BarX=" + s.BarX);
                sb.AppendLine("BarY=" + s.BarY);
                sb.AppendLine("TotalCorrected=" + s.TotalCorrected);
                sb.AppendLine("TodayCorrected=" + s.TodayCorrected);
                sb.AppendLine("TotalUndone=" + s.TotalUndone);
                sb.AppendLine("TodayDate=" + s.TodayDate);
                List<string> apps = new List<string>(s.ExcludedApps);
                apps.Sort(StringComparer.OrdinalIgnoreCase);
                sb.AppendLine("ExcludedApps=" + string.Join(",", apps.ToArray()));
                File.WriteAllText(SettingsPath, sb.ToString(), Encoding.UTF8);

                List<string> words = new List<string>(s.PersonalWords);
                words.Sort(StringComparer.OrdinalIgnoreCase);
                File.WriteAllLines(PersonalPath, words.ToArray(), Encoding.UTF8);

                List<string> scLines = new List<string>();
                foreach (KeyValuePair<string, string> kv in s.Shortcuts) {
                    scLines.Add(kv.Key + "\t" + kv.Value);
                }
                scLines.Sort(StringComparer.OrdinalIgnoreCase);
                File.WriteAllLines(ShortcutsPath, scLines.ToArray(), Encoding.UTF8);
            } catch {
            }
        }

        public static void SetStartupEnabled(bool enable, string exePath) {
            try {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegKey, true)) {
                    if (key == null) return;
                    if (enable) {
                        key.SetValue(RunValueName, "\"" + exePath + "\"");
                    } else {
                        if (key.GetValue(RunValueName) != null) {
                            key.DeleteValue(RunValueName, false);
                        }
                    }
                }
            } catch {
            }
        }

        public static bool IsStartupEnabled() {
            try {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegKey, false)) {
                    if (key == null) return false;
                    object val = key.GetValue(RunValueName);
                    return val != null && val.ToString().Length > 0;
                }
            } catch {
                return false;
            }
        }

        private static bool ParseBool(string v, bool fallback) {
            if (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
            if (v == "0" || v.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
            return fallback;
        }

        private static int ParseInt(string v, int fallback) {
            int res;
            return int.TryParse(v, out res) ? res : fallback;
        }
    }
}
