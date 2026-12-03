using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace YandexGamesGuard
{
    /// <summary>
    /// Minimal read-only SQLite access built on the sqlite3.dll that ships with Windows
    /// (winsqlite3.dll). Avoids any third-party dependency so the guard can be a single
    /// self-contained executable.
    /// </summary>
    internal static class Sqlite
    {
        private const string Dll = "winsqlite3.dll";

        private const int SQLITE_OK = 0;
        private const int SQLITE_ROW = 100;
        private const int SQLITE_OPEN_READONLY = 0x00000001;
        private const int SQLITE_OPEN_READWRITE = 0x00000002;
        private const int SQLITE_OPEN_CREATE = 0x00000004;

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_close(IntPtr db);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int nByte, out IntPtr stmt, IntPtr tail);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_step(IntPtr stmt);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_finalize(IntPtr stmt);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr sqlite3_column_text(IntPtr stmt, int iCol);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        private static extern long sqlite3_column_int64(IntPtr stmt, int iCol);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_column_type(IntPtr stmt, int iCol);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_column_count(IntPtr stmt);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr sqlite3_errmsg(IntPtr db);

        private const int SQLITE_INTEGER = 1;
        private const int SQLITE_FLOAT = 2;
        private const int SQLITE_TEXT = 3;

        private static string ReadUtf8(IntPtr p)
        {
            if (p == IntPtr.Zero)
                return string.Empty;
            int len = 0;
            while (Marshal.ReadByte(p, len) != 0)
                len++;
            if (len == 0)
                return string.Empty;
            var buf = new byte[len];
            Marshal.Copy(p, buf, 0, len);
            return Encoding.UTF8.GetString(buf);
        }

        /// <summary>
        /// Runs a query and returns all rows as string arrays. Returns null when the
        /// database cannot be opened or the statement fails.
        /// </summary>
        public static List<string[]> Query(string path, string sql, bool readOnly = true)
        {
            IntPtr db = IntPtr.Zero;
            IntPtr stmt = IntPtr.Zero;
            var rows = new List<string[]>();
            try
            {
                int flags = readOnly
                    ? SQLITE_OPEN_READONLY
                    : SQLITE_OPEN_READWRITE | SQLITE_OPEN_CREATE;

                int rc = sqlite3_open_v2(Encoding.UTF8.GetBytes(path + "\0"), out db, flags, IntPtr.Zero);
                if (rc != SQLITE_OK || db == IntPtr.Zero)
                    return null;

                rc = sqlite3_prepare_v2(db, Encoding.UTF8.GetBytes(sql + "\0"), -1, out stmt, IntPtr.Zero);
                if (rc != SQLITE_OK)
                    return null;

                int columns = sqlite3_column_count(stmt);
                while (sqlite3_step(stmt) == SQLITE_ROW)
                {
                    var row = new string[columns];
                    for (int i = 0; i < columns; i++)
                    {
                        int type = sqlite3_column_type(stmt, i);
                        if (type == SQLITE_TEXT)
                            row[i] = ReadUtf8(sqlite3_column_text(stmt, i));
                        else if (type == SQLITE_INTEGER || type == SQLITE_FLOAT)
                            row[i] = sqlite3_column_int64(stmt, i).ToString();
                        else
                            row[i] = string.Empty;
                    }
                    rows.Add(row);
                }
                return rows;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (stmt != IntPtr.Zero)
                    sqlite3_finalize(stmt);
                if (db != IntPtr.Zero)
                    sqlite3_close(db);
            }
        }

        /// <summary>Executes a non-query statement. Returns true on success.</summary>
        public static bool Execute(string path, string sql)
        {
            IntPtr db = IntPtr.Zero;
            IntPtr stmt = IntPtr.Zero;
            try
            {
                int rc = sqlite3_open_v2(Encoding.UTF8.GetBytes(path + "\0"), out db,
                    SQLITE_OPEN_READWRITE | SQLITE_OPEN_CREATE, IntPtr.Zero);
                if (rc != SQLITE_OK || db == IntPtr.Zero)
                    return false;

                rc = sqlite3_prepare_v2(db, Encoding.UTF8.GetBytes(sql + "\0"), -1, out stmt, IntPtr.Zero);
                if (rc != SQLITE_OK)
                    return false;

                while (sqlite3_step(stmt) == SQLITE_ROW)
                {
                    // drain
                }
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (stmt != IntPtr.Zero)
                    sqlite3_finalize(stmt);
                if (db != IntPtr.Zero)
                    sqlite3_close(db);
            }
        }
    }
}
