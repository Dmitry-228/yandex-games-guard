using System;
using System.Collections.Generic;
using System.Text;

namespace YandexGamesGuard
{
    /// <summary>
    /// Answers the only question the alarm really needs answered: is a Yandex Games page
    /// on screen right now?
    ///
    /// Chromium browsers mirror the active tab title into the top level window title
    /// ("Три в ряд — Яндекс Игры - Yandex Browser"), and that title stays readable even when
    /// the window is minimized, hidden behind another window, or running full screen. So the
    /// window title is the live signal, while history is only the "a game was started" trigger.
    /// </summary>
    internal static class WindowWatcher
    {
        private static readonly string[] GameTitleMarkers =
        {
            "яндекс игры",
            "yandex games",
            "играть онлайн",
            "игры онлайн"
        };

        /// <summary>True when the title of any visible top level window looks like Yandex Games.</summary>
        public static bool IsGameWindowOpen()
        {
            List<string> ignored;
            return IsGameWindowOpen(out ignored);
        }

        /// <summary>
        /// Same check, also returning the matching titles so the log can show what was seen.
        /// </summary>
        public static bool IsGameWindowOpen(out List<string> matches)
        {
            matches = new List<string>();
            bool found = false;

            Dictionary<int, List<WindowInfo>> bySession;
            try
            {
                bySession = Native.GetVisibleWindowsBySession();
            }
            catch
            {
                return false;
            }

            foreach (KeyValuePair<int, List<WindowInfo>> pair in bySession)
            {
                foreach (WindowInfo window in pair.Value)
                {
                    if (!Native.IsBrowserWindowClass(window.ClassName))
                        continue;
                    if (!GameDetector.TitleLooksLikeGamePage(window.Title))
                        continue;

                    found = true;
                    if (matches.Count < 5)
                        matches.Add(window.Title);
                }
            }

            return found;
        }

        /// <summary>True when at least one browser window title could be read on this session.</summary>
        public static bool HasReadableBrowserWindows()
        {
            try
            {
                foreach (KeyValuePair<int, List<WindowInfo>> pair in Native.GetVisibleWindowsBySession())
                {
                    foreach (WindowInfo window in pair.Value)
                    {
                        if (!Native.IsBrowserWindowClass(window.ClassName))
                            continue;
                        if (!string.IsNullOrEmpty(window.Title))
                            return true;
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        /// <summary>Every browser window title currently on screen, for diagnostics.</summary>
        public static List<string> GetBrowserWindowTitles()
        {
            var titles = new List<string>();
            try
            {
                foreach (KeyValuePair<int, List<WindowInfo>> pair in Native.GetVisibleWindowsBySession())
                {
                    foreach (WindowInfo window in pair.Value)
                    {
                        if (!Native.IsBrowserWindowClass(window.ClassName))
                            continue;
                        if (string.IsNullOrEmpty(window.Title))
                            continue;
                        titles.Add(window.Title);
                    }
                }
            }
            catch
            {
            }
            return titles;
        }

        /// <summary>True when at least one browser process is running in any logged-on session.</summary>
        public static bool AnyBrowserRunning()
        {
            try
            {
                string[] names = { "browser", "chrome", "msedge", "opera", "vivaldi", "brave", "firefox" };
                foreach (string name in names)
                {
                    if (System.Diagnostics.Process.GetProcessesByName(name).Length > 0)
                        return true;
                }
            }
            catch
            {
            }
            return false;
        }

        /// <summary>
        /// When the oldest currently running browser process was started.
        ///
        /// This is the cutoff that separates "a page that is open right now" from "a stale
        /// history row". Chromium leaves <c>visit_duration = 0</c> behind on plenty of old rows
        /// (after a crash, a forced power off, or just because it never flushed the duration),
        /// so a zero duration alone proves nothing. A row created *after* the running browser
        /// started, however, really does belong to the current session.
        ///
        /// Returns <see cref="DateTime.MinValue"/> when it cannot be determined.
        /// </summary>
        public static DateTime GetBrowserSessionStart()
        {
            DateTime earliest = DateTime.MinValue;
            string[] names = { "browser", "chrome", "msedge", "opera", "vivaldi", "brave", "firefox" };

            foreach (string name in names)
            {
                System.Diagnostics.Process[] processes;
                try
                {
                    processes = System.Diagnostics.Process.GetProcessesByName(name);
                }
                catch
                {
                    continue;
                }

                foreach (System.Diagnostics.Process process in processes)
                {
                    try
                    {
                        DateTime started = process.StartTime;
                        if (earliest == DateTime.MinValue || started < earliest)
                            earliest = started;
                    }
                    catch
                    {
                        // Access denied on another user's process — ignore it.
                    }
                }
            }

            return earliest;
        }
    }
}
