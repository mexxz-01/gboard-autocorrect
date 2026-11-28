using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using Microsoft.Win32;

namespace GboardAutocorrect {
    public class InstallOptions {
        public string InstallDir;
        public bool CreateDesktopShortcut;
        public bool CreateStartMenuShortcut;
        public bool StartWithWindows;
        public bool LaunchAfterInstall;
    }

    public class UninstallOptions {
        public bool RemoveUserData;
    }

    public static class InstallerCore {
        public const string AppName = "Gboard Autocorrect";
        public const string ExeFileName = "GboardAutocorrect.exe";
        public const string AppVersion = "1.0.0";
        private const string UninstallRegPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\GboardAutocorrect";
        private const string RunRegPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "GboardAutocorrect";

        public static string DefaultInstallDir {
            get {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "GboardAutocorrect"
                );
            }
        }

        public static string UserDataDir {
            get {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "GboardAutocorrect"
                );
            }
        }

        public static string DesktopShortcutPath {
            get {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    AppName + ".lnk"
                );
            }
        }

        public static string StartMenuFolder {
            get {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                    AppName
                );
            }
        }

        public static string GetInstalledLocation() {
            try {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(UninstallRegPath, false)) {
                    if (key != null) {
                        object loc = key.GetValue("InstallLocation");
                        if (loc != null) {
                            string dir = loc.ToString().Trim();
                            if (Directory.Exists(dir) && File.Exists(Path.Combine(dir, ExeFileName))) {
                                return dir;
                            }
                        }
                    }
                }
            } catch { }

            string defDir = DefaultInstallDir;
            if (File.Exists(Path.Combine(defDir, ExeFileName))) {
                return defDir;
            }
            return null;
        }

        public static bool IsInstalled() {
            return GetInstalledLocation() != null;
        }

        public static void StopRunningInstances() {
            int myPid = Process.GetCurrentProcess().Id;
            Process[] procs = Process.GetProcessesByName("GboardAutocorrect");
            foreach (Process p in procs) {
                try {
                    if (p.Id == myPid) continue;
                    if (!p.HasExited) {
                        try { p.CloseMainWindow(); } catch { }
                        if (!p.WaitForExit(800)) {
                            p.Kill();
                            p.WaitForExit(1500);
                        }
                    }
                } catch {
                } finally {
                    p.Dispose();
                }
            }
            Thread.Sleep(150);
        }

        public static void PerformInstall(InstallOptions opts, Action<int, string> reportProgress) {
            if (opts == null) throw new ArgumentNullException("opts");
            string installDir = opts.InstallDir.Trim();
            if (string.IsNullOrEmpty(installDir)) installDir = DefaultInstallDir;

            reportProgress(10, "Stopping any running Gboard Autocorrect instance...");
            StopRunningInstances();

            reportProgress(28, "Creating installation directory...");
            if (!Directory.Exists(installDir)) {
                Directory.CreateDirectory(installDir);
            }

            string targetExe = Path.Combine(installDir, ExeFileName);
            reportProgress(48, "Extracting " + ExeFileName + "...");
            ExtractOrCopyPayloadExe(targetExe);

            if (opts.CreateDesktopShortcut) {
                reportProgress(65, "Creating Desktop shortcut...");
                CreateShortcut(DesktopShortcutPath, targetExe, "", installDir, "Gboard Autocorrect for Windows");
            }

            if (opts.CreateStartMenuShortcut) {
                reportProgress(78, "Creating Start Menu shortcuts...");
                if (!Directory.Exists(StartMenuFolder)) {
                    Directory.CreateDirectory(StartMenuFolder);
                }
                CreateShortcut(
                    Path.Combine(StartMenuFolder, AppName + ".lnk"),
                    targetExe, "", installDir, "Gboard Autocorrect for Windows"
                );
                CreateShortcut(
                    Path.Combine(StartMenuFolder, "Uninstall " + AppName + ".lnk"),
                    targetExe, "--uninstall", installDir, "Uninstall Gboard Autocorrect"
                );
            }

            reportProgress(88, "Configuring startup and Windows Apps registration...");
            SettingsManager.SetStartupEnabled(opts.StartWithWindows, targetExe);
            RegisterUninstallEntry(installDir, targetExe);

            reportProgress(100, "Installation completed successfully!");
        }

        public static bool PerformUninstall(string installDir, UninstallOptions opts, Action<int, string> reportProgress, out bool needsSelfDelete) {
            needsSelfDelete = false;
            if (string.IsNullOrEmpty(installDir)) {
                installDir = GetInstalledLocation();
            }

            reportProgress(15, "Stopping Gboard Autocorrect...");
            StopRunningInstances();

            reportProgress(35, "Removing startup entry...");
            SettingsManager.SetStartupEnabled(false, "");

            reportProgress(50, "Removing Desktop and Start Menu shortcuts...");
            try {
                if (File.Exists(DesktopShortcutPath)) File.Delete(DesktopShortcutPath);
            } catch { }
            try {
                if (Directory.Exists(StartMenuFolder)) Directory.Delete(StartMenuFolder, true);
            } catch { }

            reportProgress(70, "Removing Windows Uninstall registration...");
            try {
                Registry.CurrentUser.DeleteSubKeyTree(UninstallRegPath, false);
            } catch { }

            if (opts != null && opts.RemoveUserData) {
                reportProgress(82, "Removing personal dictionary, shortcuts, and settings...");
                try {
                    if (Directory.Exists(UserDataDir)) Directory.Delete(UserDataDir, true);
                } catch { }
            }

            reportProgress(92, "Removing program files...");
            if (!string.IsNullOrEmpty(installDir) && Directory.Exists(installDir)) {
                string runningFrom = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                if (!string.IsNullOrEmpty(runningFrom) &&
                    runningFrom.TrimEnd('\\').Equals(installDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) {
                    needsSelfDelete = true;
                } else {
                    try {
                        Directory.Delete(installDir, true);
                    } catch {
                        needsSelfDelete = true;
                    }
                }
            }

            reportProgress(100, "Gboard Autocorrect has been uninstalled.");
            return true;
        }

        public static void ScheduleSelfDelete(string installDir) {
            if (string.IsNullOrEmpty(installDir)) return;
            try {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "cmd.exe";
                psi.Arguments = "/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q \"" + installDir.TrimEnd('\\') + "\"";
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                Process.Start(psi);
            } catch { }
        }

        private static void ExtractOrCopyPayloadExe(string targetExe) {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(ExeFileName)) {
                if (s != null) {
                    using (FileStream fs = new FileStream(targetExe, FileMode.Create, FileAccess.Write)) {
                        s.CopyTo(fs);
                    }
                    return;
                }
            }

            // Fallback: copy adjacent GboardAutocorrect.exe if not embedded
            string adjacent = Path.Combine(Path.GetDirectoryName(asm.Location), ExeFileName);
            if (File.Exists(adjacent) && !adjacent.Equals(targetExe, StringComparison.OrdinalIgnoreCase)) {
                File.Copy(adjacent, targetExe, true);
                return;
            }

            throw new FileNotFoundException("Embedded " + ExeFileName + " payload not found.");
        }

        private static void RegisterUninstallEntry(string installDir, string exePath) {
            try {
                int sizeKb = 90;
                if (File.Exists(exePath)) {
                    sizeKb = Math.Max(1, (int)(new FileInfo(exePath).Length / 1024));
                }

                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(UninstallRegPath)) {
                    if (key == null) return;
                    key.SetValue("DisplayName", AppName);
                    key.SetValue("DisplayVersion", AppVersion);
                    key.SetValue("Publisher", AppName);
                    key.SetValue("InstallLocation", installDir);
                    key.SetValue("UninstallString", "\"" + exePath + "\" --uninstall");
                    key.SetValue("DisplayIcon", exePath);
                    key.SetValue("EstimatedSize", sizeKb, RegistryValueKind.DWord);
                    key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                }
            } catch { }
        }

        private static void CreateShortcut(string shortcutPath, string targetPath, string arguments, string workingDir, string description) {
            try {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;
                object shell = Activator.CreateInstance(shellType);
                object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
                Type scType = shortcut.GetType();
                scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
                scType.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, new object[] { arguments ?? "" });
                scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workingDir ?? "" });
                scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description ?? "" });
                scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath + ",0" });
                scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            } catch { }
        }
    }
}
