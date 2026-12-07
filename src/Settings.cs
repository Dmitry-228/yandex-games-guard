using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace YandexGamesGuard
{
    /// <summary>User facing settings, persisted as a tiny INI file next to the data folder.</summary>
    internal sealed class GuardSettings
    {
        public bool Enabled = true;
        public volatile bool CloseGameTab;
        public int PollSeconds = 2;
        public int GraceSeconds = 3;          // how long the game may stay open before the alarm
        public string Message = "Игры в Яндекс Играх на этом ноутбуке запрещены.";
        public string UnlockHint = "Родитель: нажмите Ctrl+Alt+Shift+U и введите PIN";
        public string Pin = "1234";
        public bool Speak = true;
        public bool TelegramNotify = false;
        public string TelegramToken = string.Empty;
        public string TelegramChatId = string.Empty;
        public bool StartWithWindows = true;
        public int CooldownSeconds = 30;      // minimum pause between two alarms for the same game
        public List<string> ExtraProfileRoots = new List<string>();

        /// <summary>
        /// Test seam: path to a small text file containing 1/0. When present it overrides the
        /// "is a game window open" check, so the guard can be exercised without a real game.
        /// </summary>
        public string SimulateGameFile = string.Empty;

        private static string FilePath
        {
            get { return Path.Combine(AppPaths.DataDir, "settings.ini"); }
        }

        public static GuardSettings Load()
        {
            var settings = new GuardSettings();
            try
            {
                if (!File.Exists(FilePath))
                {
                    settings.Save();
                    return settings;
                }

                foreach (string raw in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#"))
                        continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0)
                        continue;
                    string key = line.Substring(0, eq).Trim();
                    string value = line.Substring(eq + 1).Trim();
                    settings.Apply(key, value);
                }
            }
            catch
            {
            }
            return settings;
        }

        private void Apply(string key, string value)
        {
            switch (key.ToLowerInvariant())
            {
                case "enabled": Enabled = ParseBool(value, Enabled); break;
                case "closegametab": CloseGameTab = ParseBool(value, CloseGameTab); break;
                case "pollseconds": PollSeconds = ParseInt(value, PollSeconds, 1, 60); break;
                case "graceseconds": GraceSeconds = ParseInt(value, GraceSeconds, 0, 300); break;
                case "message": Message = value; break;
                case "unlockhint": UnlockHint = value; break;
                case "pin": Pin = value; break;
                case "speak": Speak = ParseBool(value, Speak); break;
                case "telegramnotify": TelegramNotify = ParseBool(value, TelegramNotify); break;
                case "telegramtoken": TelegramToken = value; break;
                case "telegramchatid": TelegramChatId = value; break;
                case "startwithwindows": StartWithWindows = ParseBool(value, StartWithWindows); break;
                case "cooldownseconds": CooldownSeconds = ParseInt(value, CooldownSeconds, 0, 3600); break;
                case "extraprofileroots":
                    ExtraProfileRoots.Clear();
                    foreach (string part in value.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                        ExtraProfileRoots.Add(part.Trim());
                    break;
                case "simulategamefile": SimulateGameFile = value; break;
            }
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(AppPaths.DataDir);
                var sb = new StringBuilder();
                sb.AppendLine("; Yandex Games Guard — настройки. Файл можно править вручную.");
                sb.AppendLine("Enabled=" + (Enabled ? "1" : "0"));
                sb.AppendLine("CloseGameTab=" + (CloseGameTab ? "1" : "0"));
                sb.AppendLine("PollSeconds=" + PollSeconds);
                sb.AppendLine("GraceSeconds=" + GraceSeconds);
                sb.AppendLine("CooldownSeconds=" + CooldownSeconds);
                sb.AppendLine("Message=" + Message);
                sb.AppendLine("UnlockHint=" + UnlockHint);
                sb.AppendLine("Pin=" + Pin);
                sb.AppendLine("Speak=" + (Speak ? "1" : "0"));
                sb.AppendLine("TelegramNotify=" + (TelegramNotify ? "1" : "0"));
                sb.AppendLine("TelegramToken=" + TelegramToken);
                sb.AppendLine("TelegramChatId=" + TelegramChatId);
                sb.AppendLine("StartWithWindows=" + (StartWithWindows ? "1" : "0"));
                sb.AppendLine("ExtraProfileRoots=" + string.Join(";", ExtraProfileRoots.ToArray()));
                sb.AppendLine("SimulateGameFile=" + SimulateGameFile);
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch
            {
            }
        }

        private static bool ParseBool(string value, bool fallback)
        {
            if (string.IsNullOrEmpty(value))
                return fallback;
            value = value.Trim().ToLowerInvariant();
            return value == "1" || value == "true" || value == "yes" || value == "on" || value == "да";
        }

        private static int ParseInt(string value, int fallback, int min, int max)
        {
            int result;
            if (!int.TryParse(value, out result))
                return fallback;
            if (result < min) result = min;
            if (result > max) result = max;
            return result;
        }
    }

    /// <summary>Where the guard keeps its settings and logs.</summary>
    internal static class AppPaths
    {
        public static string DataDir
        {
            get
            {
                string custom = Environment.GetEnvironmentVariable("YGG_DATA_DIR");
                if (!string.IsNullOrEmpty(custom))
                    return custom;

                string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(appData, "YandexGamesGuard");
            }
        }

        public static string LogFile
        {
            get { return Path.Combine(DataDir, "guard.log"); }
        }

        public static string ExecutablePath
        {
            get
            {
                try
                {
                    return System.Reflection.Assembly.GetEntryAssembly().Location;
                }
                catch
                {
                    return Application.ExecutablePath;
                }
            }
        }
    }

    /// <summary>Dead simple append-only logger with rotation, used by both UI and service.</summary>
    internal static class Log
    {
        private static readonly object Sync = new object();
        private const long MaxBytes = 2 * 1024 * 1024;

        public static event Action<string> Written;

        public static void Write(string message)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message;
            lock (Sync)
            {
                try
                {
                    Directory.CreateDirectory(AppPaths.DataDir);
                    var info = new FileInfo(AppPaths.LogFile);
                    if (info.Exists && info.Length > MaxBytes)
                    {
                        string backup = AppPaths.LogFile + ".old";
                        if (File.Exists(backup))
                            File.Delete(backup);
                        File.Move(AppPaths.LogFile, backup);
                    }
                    File.AppendAllText(AppPaths.LogFile, line + Environment.NewLine, Encoding.UTF8);
                }
                catch
                {
                }
            }

            Action<string> handler = Written;
            if (handler != null)
            {
                try
                {
                    handler(line);
                }
                catch
                {
                }
            }
        }
    }
}
