using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace YandexGamesGuard
{
    /// <summary>
    /// Autostart handling. Two strategies, tried in order:
    ///  1. A shortcut in the user's Startup folder (works without elevation).
    ///  2. A Run registry value (fallback when the Startup folder is not writable).
    /// Both live in HKCU / the user profile, so no administrator rights are needed.
    /// </summary>
    internal static class StartupInstaller
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "YandexGamesGuard";
        private const string ShortcutName = "Yandex Games Guard.lnk";

        public static string StartupFolder
        {
            get { return Environment.GetFolderPath(Environment.SpecialFolder.Startup); }
        }

        public static bool IsInstalled()
        {
            try
            {
                if (File.Exists(Path.Combine(StartupFolder, ShortcutName)))
                    return true;
            }
            catch
            {
            }

            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, false))
                {
                    if (key != null && key.GetValue(ValueName) != null)
                        return true;
                }
            }
            catch
            {
            }
            return false;
        }

        public static void Apply(bool enabled)
        {
            try
            {
                if (enabled)
                    Install();
                else
                    Remove();
            }
            catch (Exception ex)
            {
                Log.Write("Автозапуск: " + ex.Message);
            }
        }

        public static bool Install()
        {
            return Install(AppPaths.ExecutablePath);
        }

        public static bool Install(string exe)
        {
            if (string.IsNullOrEmpty(exe))
                return false;

            // Preferred: shortcut in the Startup folder.
            try
            {
                string link = Path.Combine(StartupFolder, ShortcutName);
                if (CreateShortcut(link, exe))
                {
                    RemoveRunValue();
                    Log.Write("Автозапуск включён (папка «Автозагрузка»).");
                    return true;
                }
            }
            catch
            {
            }

            // Fallback: HKCU Run key.
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (key != null)
                    {
                        key.SetValue(ValueName, "\"" + exe + "\" --tray", RegistryValueKind.String);
                        Log.Write("Автозапуск включён (реестр HKCU Run).");
                        return true;
                    }
                }
            }
            catch
            {
            }

            return false;
        }

        public static void Remove()
        {
            try
            {
                string link = Path.Combine(StartupFolder, ShortcutName);
                if (File.Exists(link))
                    File.Delete(link);
            }
            catch
            {
            }

            RemoveRunValue();
        }

        private static void RemoveRunValue()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (key != null && key.GetValue(ValueName) != null)
                        key.DeleteValue(ValueName, false);
                }
            }
            catch
            {
            }
        }

        /// <summary>Creates a .lnk through the WScript.Shell COM object.</summary>
        private static bool CreateShortcut(string linkPath, string target)
        {
            object shell = null;
            object shortcut = null;
            try
            {
                Type type = Type.GetTypeFromProgID("WScript.Shell");
                if (type == null)
                    return false;
                shell = Activator.CreateInstance(type);
                if (shell == null)
                    return false;

                dynamic dynShell = shell;
                shortcut = dynShell.CreateShortcut(linkPath);
                dynamic dynLink = shortcut;
                dynLink.TargetPath = target;
                dynLink.Arguments = "--tray";
                dynLink.WorkingDirectory = Path.GetDirectoryName(target);
                dynLink.Description = "Yandex Games Guard";
                dynLink.WindowStyle = 7;   // minimized
                dynLink.Save();
                return File.Exists(linkPath);
            }
            catch
            {
                return false;
            }
            finally
            {
                try
                {
                    if (shortcut != null && System.Runtime.InteropServices.Marshal.IsComObject(shortcut))
                        System.Runtime.InteropServices.Marshal.ReleaseComObject(shortcut);
                }
                catch
                {
                }
                try
                {
                    if (shell != null && System.Runtime.InteropServices.Marshal.IsComObject(shell))
                        System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
                }
                catch
                {
                }
            }
        }
    }
}
