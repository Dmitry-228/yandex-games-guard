using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace YandexGamesGuard
{
    /// <summary>
    /// Watches Chromium-family browser history databases (Yandex Browser first) and reports
    /// visits that look like a Yandex Games launch.
    ///
    /// Why history and not the window title: Yandex Browser renders its UI through
    /// Chrome_RenderWidgetHostHWND, so the tab title is not readable from Win32. The history
    /// database, however, is a plain SQLite file that can be copied while the browser runs.
    /// </summary>
    internal sealed class GameDetector
    {
        // Matches the catalog, the per-game pages and the hosts the game shell uses.
        // Kept deliberately tight: education.yandex.ru, yandex.ru/maps and search pages
        // must never trigger the alarm.
        private static readonly Regex GameUrlRegex = new Regex(
            "^https?://(" +
            @"yandex\.(?:ru|com|by|kz|com\.tr)/games(?:[/?#]|$)" +          // yandex.ru/games, /games/app/123
            @"|games\.yandex\.(?:ru|com|net)(?:[/?#]|$)" +                  // games.yandex.ru/...
            @"|yandex\.net/games(?:[/?#]|$)" +                              // game shell host
            @"|(?:app-[a-z0-9-]+|[0-9]{4,})\.ya\.ru(?:[/?#]|$)" +            // app-123456.ya.ru, 123456.ya.ru
            @"|ya\.ru/(?:games|app)(?:[/?#]|$)" +                           // ya.ru/games
            @"|(?:[a-z0-9-]+\.)*games\.s3\.yandex\.net(?:[/?#]|$)" +        // game asset host
            @"|yandex\.ru/play(?:[/?#]|$)" +                                // "play" entry point
            ")",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Chromium stores time as microseconds since 1601-01-01 UTC.</summary>
        public static readonly DateTime Epoch = new DateTime(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public static DateTime FromChromiumTime(long value)
        {
            try
            {
                return Epoch.AddTicks(value * 10L).ToLocalTime();
            }
            catch
            {
                return DateTime.MinValue;
            }
        }

        public static bool IsGameUrl(string url)
        {
            if (string.IsNullOrEmpty(url))
                return false;
            return GameUrlRegex.IsMatch(url.Trim());
        }

        /// <summary>
        /// True when a window title looks like an open Yandex Games page.
        ///
        /// Chromium mirrors the active tab title into the window title, e.g.
        /// "Три в ряд — Яндекс Игры - Yandex Browser", and the title survives minimizing and
        /// being covered by other windows, which makes it a reliable "still open" signal.
        /// </summary>
        public static bool TitleLooksLikeGamePage(string title)
        {
            if (string.IsNullOrEmpty(title))
                return false;

            string t = title.ToLowerInvariant();

            // Education, mail and other Yandex services must never match.
            if (t.Contains("яндекс учебник") || t.Contains("education.yandex") ||
                t.Contains("почта —") || t.Contains("яндекс карты") || t.Contains("яндекс маркет"))
                return false;

            if (t.Contains("яндекс игры") || t.Contains("yandex games"))
                return true;

            // "Играть онлайн — <game name>" style titles coming from the game shell.
            if (t.Contains("играть онлайн") || t.Contains("игры онлайн"))
                return true;

            return false;
        }
    }

    internal sealed class HistoryVisit
    {
        public string Url = string.Empty;
        public string Title = string.Empty;
        public long VisitTime;         // Chromium microseconds since 1601 (Firefox: since 1970)
        public int VisitId;
        public string Browser = string.Empty;   // human readable browser name
        public string Profile = string.Empty;   // profile directory name
        public string SessionUser = string.Empty;
        public DateTime? LocalTimeOverride;

        public DateTime LocalTime
        {
            get
            {
                if (LocalTimeOverride.HasValue)
                    return LocalTimeOverride.Value;
                return GameDetector.FromChromiumTime(VisitTime);
            }
        }
    }

    /// <summary>Discovers browser history databases for every user profile on the machine.</summary>
    internal static class HistoryLocator
    {
        private sealed class BrowserSpec
        {
            public string Name;
            public string[] RelativeRoots;
            public string[] Executables;
        }

        private static readonly BrowserSpec[] Browsers = new[]
        {
            new BrowserSpec
            {
                Name = "Yandex Browser",
                RelativeRoots = new[]
                {
                    @"AppData\Local\Yandex\YandexBrowser\User Data",
                    @"AppData\Roaming\Yandex\YandexBrowser\User Data"
                },
                Executables = new[]
                {
                    @"AppData\Local\Yandex\YandexBrowser\Application\browser.exe",
                    @"AppData\Roaming\Yandex\YandexBrowser\Application\browser.exe"
                }
            },
            new BrowserSpec
            {
                Name = "Chrome",
                RelativeRoots = new[] { @"AppData\Local\Google\Chrome\User Data" },
                Executables = new[] { @"AppData\Local\Google\Chrome\Application\chrome.exe" }
            },
            new BrowserSpec
            {
                Name = "Edge",
                RelativeRoots = new[] { @"AppData\Local\Microsoft\Edge\User Data" },
                Executables = new[] { @"AppData\Local\Microsoft\Edge\Application\msedge.exe" }
            },
            new BrowserSpec
            {
                Name = "Opera",
                RelativeRoots = new[] { @"AppData\Roaming\Opera Software\Opera Stable" },
                Executables = new[] { @"AppData\Local\Programs\Opera\launcher.exe" }
            },
            new BrowserSpec
            {
                Name = "Vivaldi",
                RelativeRoots = new[] { @"AppData\Local\Vivaldi\User Data" },
                Executables = new[] { @"AppData\Local\Vivaldi\Application\vivaldi.exe" }
            },
            new BrowserSpec
            {
                Name = "Brave",
                RelativeRoots = new[] { @"AppData\Local\BraveSoftware\Brave-Browser\User Data" },
                Executables = new[] { @"AppData\Local\BraveSoftware\Brave-Browser\Application\brave.exe" }
            }
        };

        private static readonly string[] ChromiumProfileNames =
        {
            "Default", "Profile 1", "Profile 2", "Profile 3", "Profile 4", "Profile 5",
            "Profile 6", "Profile 7", "Profile 8", "Profile 9", "Profile 10"
        };

        private static readonly string[] FirefoxRoots = new[] { @"AppData\Roaming\Mozilla\Firefox\Profiles" };

        /// <summary>Every history database we know how to read, across all local user profiles.</summary>
        public static List<BrowserHistoryFile> Discover()
        {
            return Discover(null);
        }

        /// <summary>
        /// Same as <see cref="Discover()"/> but also scans the supplied extra user roots.
        /// Handy for tests and for laptops where the child profile lives elsewhere.
        /// </summary>
        public static List<BrowserHistoryFile> Discover(IEnumerable<string> extraUserRoots)
        {
            var found = new List<BrowserHistoryFile>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string userRoot in GetUserRoots(extraUserRoots))
            {
                foreach (BrowserSpec browser in Browsers)
                {
                    foreach (string relative in browser.RelativeRoots)
                    {
                        string root = Path.Combine(userRoot, relative);
                        if (!Directory.Exists(root))
                            continue;

                        // Opera keeps History directly in the profile root; Chromium browsers
                        // keep one subdirectory per profile.
                        AddIfExists(found, seen, Path.Combine(root, "History"), browser.Name, "Default", userRoot);
                        foreach (string profile in ChromiumProfileNames)
                        {
                            string history = Path.Combine(root, profile, "History");
                            AddIfExists(found, seen, history, browser.Name, profile, userRoot);
                        }

                        // Catch custom profile names ("Profile 11", "Рабочий").
                        try
                        {
                            foreach (string dir in Directory.GetDirectories(root))
                            {
                                string name = Path.GetFileName(dir);
                                if (Array.IndexOf(ChromiumProfileNames, name) >= 0)
                                    continue;
                                if (name.Equals("System Profile", StringComparison.OrdinalIgnoreCase))
                                    continue;
                                AddIfExists(found, seen, Path.Combine(dir, "History"), browser.Name, name, userRoot);
                            }
                        }
                        catch
                        {
                            // access denied on some profile folders is fine
                        }
                    }
                }

                foreach (string relative in FirefoxRoots)
                {
                    string root = Path.Combine(userRoot, relative);
                    if (!Directory.Exists(root))
                        continue;
                    try
                    {
                        foreach (string dir in Directory.GetDirectories(root))
                        {
                            AddIfExists(found, seen, Path.Combine(dir, "places.sqlite"), "Firefox",
                                Path.GetFileName(dir), userRoot);
                        }
                    }
                    catch
                    {
                    }
                }
            }

            return found;
        }

        private static void AddIfExists(List<BrowserHistoryFile> found, HashSet<string> seen, string path, string browser, string profile, string userRoot)
        {
            try
            {
                if (!File.Exists(path))
                    return;
                if (!seen.Add(path))
                    return;
                found.Add(new BrowserHistoryFile
                {
                    Path = path,
                    Browser = browser,
                    Profile = profile,
                    UserRoot = userRoot,
                    SessionUser = Path.GetFileName(userRoot.TrimEnd('\\'))
                });
            }
            catch
            {
            }
        }

        /// <summary>Profile directories of every local user plus the current user.</summary>
        private static List<string> GetUserRoots(IEnumerable<string> extraRoots)
        {
            var roots = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                foreach (string dir in Directory.GetDirectories(@"C:\Users"))
                {
                    string name = Path.GetFileName(dir);
                    if (name.Equals("Public", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Default", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Default User", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("All Users", StringComparison.OrdinalIgnoreCase))
                        continue;
                    AddRoot(roots, seen, dir);
                }
            }
            catch
            {
            }

            AddRoot(roots, seen, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

            if (extraRoots != null)
            {
                foreach (string extra in extraRoots)
                    AddRoot(roots, seen, extra);
            }

            return roots;
        }

        private static void AddRoot(List<string> roots, HashSet<string> seen, string path)
        {
            if (string.IsNullOrEmpty(path))
                return;
            try
            {
                if (Directory.Exists(path) && seen.Add(path))
                    roots.Add(path);
            }
            catch
            {
            }
        }
    }

    internal sealed class BrowserHistoryFile
    {
        public string Path = string.Empty;
        public string Browser = string.Empty;
        public string Profile = string.Empty;
        public string UserRoot = string.Empty;
        public string SessionUser = string.Empty;

        public override string ToString()
        {
            return Browser + " / " + Profile + " (" + SessionUser + ")";
        }
    }
}
