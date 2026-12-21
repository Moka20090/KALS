// T1404: keeps the SHIPPED KCP map tiles (Bermuda 3233_-6469 / 3233_-6470) dated far in the future. KCP calls a tile fresh while
// its file's write time is under 7 days old (a future date counts as fresh), but after it builds a tile it rewrites the file
// (TileCache.Put: WriteAllText to a tmp, File.Replace) with the same content and a NEW write time, so the 2081 date the installer
// sets lasts only until the tile's first use. This puts the date back: only a file that exists AND whose md5 is the shipped one
// (a tile Overpass really replaced is the player's, left alone). Content is never written, no read-only flag (T1372: a failed
// write may break KCP). Pure System code (tools test it without KSP).
using System;
using System.IO;
using System.Security.Cryptography;

namespace KalsCoproc
{
    public static class KcpTileKeep
    {
        public static readonly DateTime KeepUtc = new DateTime(2081, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        public static readonly string[,] Shipped = {
            { "3233_-6469_2000_v4.json", "df95b77cc5bb9f1ff713e0d4a3839c82" },
            { "3233_-6470_2000_v4.json", "fc3645c4b2abd90a592e8377ea6da05b" } };

        static string Md5(string path)
        {
            using (var m = MD5.Create())
            using (var s = File.OpenRead(path))
            {
                byte[] h = m.ComputeHash(s);
                var sb = new System.Text.StringBuilder();
                foreach (byte b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        // returns a one-line summary; never throws
        public static string Run(string cacheDir, DateTime keepUtc)
        {
            int redated = 0, ok = 0, foreign = 0, missing = 0, err = 0;
            for (int i = 0; i < Shipped.GetLength(0); i++)
            {
                try
                {
                    string p = Path.Combine(cacheDir, Shipped[i, 0]);
                    if (!File.Exists(p)) { missing++; continue; }
                    if (Md5(p) != Shipped[i, 1]) { foreign++; continue; }
                    if (Math.Abs((File.GetLastWriteTimeUtc(p) - keepUtc).TotalSeconds) < 2) { ok++; continue; }
                    File.SetLastWriteTimeUtc(p, keepUtc);
                    redated++;
                }
                catch (Exception) { err++; }
            }
            return "re-dated " + redated + ", already " + ok + ", not ours (md5) " + foreign + ", missing " + missing + ", errors " + err;
        }
    }
}
