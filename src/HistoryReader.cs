using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace YandexGamesGuard
{
    /// <summary>
    /// Reads the newest visits out of Chromium/Firefox history databases.
    ///
    /// Chromium keeps the database locked while the browser runs, but the file can still be
    /// copied (and the WAL file alongside it), so every read works on a private snapshot in
    /// %TEMP%. That keeps the guard passive: it never touches the child's profile.
    /// </summary>
    internal static class HistoryReader
    {
        private static readonly object SnapshotSync = new object();
        private static string _snapshotDir;

        private static string SnapshotDir
        {
            get
            {
                lock (SnapshotSync)
                {
                    if (_snapshotDir == null)
                    {
                        _snapshotDir = Path.Combine(Path.GetTempPath(), "yandex-games-guard-hist");
                        try
                        {
                            Directory.CreateDirectory(_snapshotDir);
                        }
                        catch
                        {
                        }
                    }
                    return _snapshotDir;
                }
            }
        }

        /// <summary>Returns the last <paramref name="limit"/> visits for one history database.</summary>
        public static List<HistoryVisit> ReadRecent(BrowserHistoryFile file, int limit)
        {
            var visits = new List<HistoryVisit>();
            if (file == null || !File.Exists(file.Path))
                return visits;

            string snapshot = CreateSnapshot(file.Path);
            if (snapshot == null)
                return visits;

            try
            {
                bool firefox = file.Browser.Equals("Firefox", StringComparison.OrdinalIgnoreCase);
                string sql = firefox
                    ? "SELECT url, title, last_visit_date, id FROM moz_places WHERE last_visit_date IS NOT NULL ORDER BY last_visit_date DESC LIMIT " + limit
                    : "SELECT url, title, last_visit_time, id FROM urls ORDER BY last_visit_time DESC LIMIT " + limit;

                List<string[]> rows = Sqlite.Query(snapshot, sql);
                if (rows == null)
                    return visits;

                foreach (string[] row in rows)
                {
                    if (row.Length < 3)
                        continue;

                    var visit = new HistoryVisit
                    {
                        Url = row[0] ?? string.Empty,
                        Title = row[1] ?? string.Empty,
                        Browser = file.Browser,
                        Profile = file.Profile,
                        SessionUser = file.SessionUser
                    };

                    long stamp;
                    if (!long.TryParse(row[2], out stamp))
                        continue;

                    if (firefox)
                    {
                        // Firefox stores microseconds since 1970.
                        visit.VisitTime = stamp;
                        visit.LocalTimeOverride = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                            .AddTicks(stamp * 10L).ToLocalTime();
                    }
                    else
                    {
                        visit.VisitTime = stamp;
                    }

                    visits.Add(visit);
                }
            }
            finally
            {
                TryDelete(snapshot);
            }

            return visits;
        }

        private static string CreateSnapshot(string source)
        {
            try
            {
                string target = Path.Combine(SnapshotDir, "snap-" + Guid.NewGuid().ToString("N") + ".db");
                using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    input.CopyTo(output);
                }

                // Copy the write-ahead log too, otherwise the newest rows are missing.
                foreach (string suffix in new[] { "-wal", "-journal" })
                {
                    string extra = source + suffix;
                    if (!File.Exists(extra))
                        continue;
                    try
                    {
                        using (var input = new FileStream(extra, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        using (var output = new FileStream(target + suffix, FileMode.Create, FileAccess.Write, FileShare.None))
                        {
                            input.CopyTo(output);
                        }
                    }
                    catch
                    {
                    }
                }

                return target;
            }
            catch
            {
                return null;
            }
        }

        private static void TryDelete(string path)
        {
            foreach (string candidate in new[] { path, path + "-wal", path + "-journal" })
            {
                try
                {
                    if (File.Exists(candidate))
                        File.Delete(candidate);
                }
                catch
                {
                }
            }
        }

        /// <summary>Newest game visit across all databases, or null.</summary>
        public static HistoryVisit FindNewestGameVisit(List<BrowserHistoryFile> files, int perFileLimit, out List<BrowserHistoryFile> scanned)
        {
            scanned = new List<BrowserHistoryFile>();
            HistoryVisit newest = null;

            foreach (BrowserHistoryFile file in files)
            {
                List<HistoryVisit> visits = ReadRecent(file, perFileLimit);
                if (visits.Count == 0)
                    continue;
                scanned.Add(file);

                foreach (HistoryVisit visit in visits)
                {
                    if (!GameDetector.IsGameUrl(visit.Url))
                        continue;
                    if (newest == null || visit.LocalTime > newest.LocalTime)
                        newest = visit;
                    break; // visits are ordered newest first, first hit wins
                }
            }

            return newest;
        }

        /// <summary>
        /// Reads the newest game page together with the state of its visit record.
        ///
        /// Chromium writes a row into <c>visits</c> when a page is opened with
        /// <c>visit_duration = 0</c>, and fills the duration in once the visit ends (the tab is
        /// closed or navigated away). So a game visit that still has duration 0 means the page
        /// is still open — the one signal that reliably says "the child has not closed it yet".
        /// </summary>
        public static GameVisitState ReadGameState(List<BrowserHistoryFile> files, int perFileLimit)
        {
            var state = new GameVisitState();
            HistoryVisit newest = null;

            foreach (BrowserHistoryFile file in files)
            {
                GameVisitState perFile = ReadGameState(file, perFileLimit);
                if (perFile == null || perFile.Visit == null)
                    continue;
                if (newest == null || perFile.Visit.LocalTime > newest.LocalTime)
                {
                    newest = perFile.Visit;
                    state = perFile;
                }
            }

            return state;
        }

        private static GameVisitState ReadGameState(BrowserHistoryFile file, int perFileLimit)
        {
            if (file == null || !File.Exists(file.Path))
                return null;

            string snapshot = CreateSnapshot(file.Path);
            if (snapshot == null)
                return null;

            try
            {
                if (file.Browser.Equals("Firefox", StringComparison.OrdinalIgnoreCase))
                    return null; // Firefox has no visit_duration equivalent; use the simple scan.

                // Join the newest visits with their URL rows, newest first.
                string sql =
                    "SELECT u.url, u.title, v.visit_time, v.visit_duration " +
                    "FROM visits v JOIN urls u ON u.id = v.url " +
                    "ORDER BY v.visit_time DESC LIMIT " + perFileLimit;

                List<string[]> rows = Sqlite.Query(snapshot, sql);
                if (rows == null)
                    return null;

                foreach (string[] row in rows)
                {
                    if (row.Length < 4)
                        continue;
                    string url = row[0] ?? string.Empty;
                    if (!GameDetector.IsGameUrl(url))
                        continue;

                    long stamp;
                    if (!long.TryParse(row[2], out stamp))
                        continue;

                    long duration;
                    long.TryParse(row[3], out duration);

                    var visit = new HistoryVisit
                    {
                        Url = url,
                        Title = row[1] ?? string.Empty,
                        VisitTime = stamp,
                        Browser = file.Browser,
                        Profile = file.Profile,
                        SessionUser = file.SessionUser
                    };

                    return new GameVisitState
                    {
                        Visit = visit,
                        VisitDuration = duration,
                        // Chromium writes duration only when the visit finished.
                        PageStillOpen = duration == 0,
                        Source = "visits"
                    };
                }
            }
            catch
            {
            }
            finally
            {
                TryDelete(snapshot);
            }

            return null;
        }
    }

    /// <summary>What the newest game visit looks like right now.</summary>
    internal sealed class GameVisitState
    {
        public HistoryVisit Visit;
        public long VisitDuration;
        public bool PageStillOpen;

        /// <summary>"urls" when found through the plain urls table, "visits" for the richer path.</summary>
        public string Source = "none";

        public override string ToString()
        {
            if (Visit == null)
                return "игр нет";
            return Visit.Url + " | открыта=" + PageStillOpen + " | источник=" + Source;
        }
    }
}
