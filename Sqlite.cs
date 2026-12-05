using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace Swiftlet
{
    /// <summary>
    /// Tiny read-only SQLite reader built on winsqlite3.dll, which ships inside Windows 10 and 11.
    /// Used to read other browsers' history and bookmark databases during import,
    /// so Swiftlet doesn't need to bundle its own SQLite engine.
    /// </summary>
    static class Sqlite
    {
        const string Dll = "winsqlite3.dll";
        const int OK = 0, ROW = 100, DONE = 101, NULL = 5;
        const int OPEN_READWRITE = 0x2, OPEN_URI = 0x40;

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern int sqlite3_close_v2(IntPtr db);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int nByte, out IntPtr stmt, IntPtr tail);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern int sqlite3_column_count(IntPtr stmt);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern int sqlite3_column_type(IntPtr stmt, int col);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern IntPtr sqlite3_column_text(IntPtr stmt, int col);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern int sqlite3_column_bytes(IntPtr stmt, int col);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern long sqlite3_column_int64(IntPtr stmt, int col);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern IntPtr sqlite3_errmsg(IntPtr db);

        static byte[] Utf8Z(string s) => Encoding.UTF8.GetBytes(s + "\0");

        static string Utf8(IntPtr p, int len)
        {
            if (p == IntPtr.Zero) return null;
            var buf = new byte[len];
            Marshal.Copy(p, buf, 0, len);
            return Encoding.UTF8.GetString(buf);
        }

        /// <summary>
        /// Runs a query and returns every row. Each value is a string, a long, or null.
        /// The file should be a private copy: it's opened read-write so a WAL journal next to it can be applied.
        /// </summary>
        public static List<object[]> Query(string path, string sql)
        {
            IntPtr db;
            try
            {
                int rc = sqlite3_open_v2(Utf8Z(path), out db, OPEN_READWRITE, IntPtr.Zero);
                if (rc != OK)
                {
                    string err = db != IntPtr.Zero ? Utf8Z0(sqlite3_errmsg(db)) : "error " + rc;
                    if (db != IntPtr.Zero) sqlite3_close_v2(db);
                    throw new InvalidOperationException("Couldn't open the database: " + err);
                }
            }
            catch (DllNotFoundException)
            {
                throw new InvalidOperationException("This needs Windows 10 or 11 (winsqlite3.dll is missing).");
            }

            var rows = new List<object[]>();
            try
            {
                if (sqlite3_prepare_v2(db, Utf8Z(sql), -1, out IntPtr stmt, IntPtr.Zero) != OK)
                    throw new InvalidOperationException("Couldn't read the database: " + Utf8Z0(sqlite3_errmsg(db)));
                try
                {
                    int cols = sqlite3_column_count(stmt);
                    int rc;
                    while ((rc = sqlite3_step(stmt)) == ROW)
                    {
                        var row = new object[cols];
                        for (int i = 0; i < cols; i++)
                        {
                            int type = sqlite3_column_type(stmt, i);
                            if (type == NULL) row[i] = null;
                            else if (type == 1) row[i] = sqlite3_column_int64(stmt, i);           // INTEGER
                            else
                            {
                                IntPtr p = sqlite3_column_text(stmt, i);                          // call text() before bytes()
                                row[i] = Utf8(p, sqlite3_column_bytes(stmt, i));
                            }
                        }
                        rows.Add(row);
                    }
                    if (rc != DONE) throw new InvalidOperationException("Couldn't read the database: " + Utf8Z0(sqlite3_errmsg(db)));
                }
                finally { sqlite3_finalize(stmt); }
            }
            finally { sqlite3_close_v2(db); }
            return rows;
        }

        static string Utf8Z0(IntPtr p)
        {
            if (p == IntPtr.Zero) return "";
            int len = 0;
            while (Marshal.ReadByte(p, len) != 0) len++;
            return Utf8(p, len);
        }

        public static string Str(object v) => v as string ?? (v == null ? null : Convert.ToString(v));
        public static long Long(object v) => v is long l ? l : long.TryParse(v as string, out var n) ? n : 0;
    }
}
