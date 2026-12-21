// The flight log's row (lib/flightlogger.ks logFlight) built and written in C#: kOS still calls the delegates (they read kOS globals) and
// hands the VALUES over; the ROUND(x, 6) per scalar, the text of every value, the join and the file write are done here, so kOS builds
// no row string (673 KB a row of concat garbage) and no LOG call.
//     ADDONS:KALS:FLOGSETUP(LIST(path, header, check)) -> "" or "error ...": path = the CSV kOS created (0:/logs/flight_<t>.csv, header
//         already in it); check = TRUE: kOS's logFlight still writes the real file, the DLL writes <path>.cs (header too) and compares.
//     ADDONS:KALS:FLOGROW(LIST(now, v1, v2, ...), kosRow) -> "" or "error ...": one row = ROUND(now, 4), then per value ROUND(v, 6) when it
//         is a Scalar, else its text, joined by "," (logFlight's own rule; kOS's ROUND = Math.Round ToEven, printed by kOS's ScalarValue
//         ToString, as KalsAddon.AscLog.cs does). kosRow = "" in flight; in CHECK mode kOS's row of the same call, every differing column
//         is logged ("[KalsFlLog] row n <col> kos=.. cs=..", the first 40 rows with a difference).
//     ADDONS:KALS:FLOGDIFFS -> LIST(rows compared, rows that differ), FLOGERROR -> "" or the last error.
//     FLOGSETUP's 4th item (optional) = the active keys, in column order. ADDONS:KALS:FLOGSAMPLED -> LIST of the keys the DLL reads from the
//         vessel itself (altitude, vert_speed, speed_srf, speed_orb, mass, q_pa, rho, ship_lat, ship_lng, warp_rate: the columns that are
//         plain SHIP reads, read as kOS reads them, as AscLog does): kOS then calls no delegate for them and FLOGROW's list holds only the
//         other columns' values, in column order. In CHECK mode kOS still hands every column's value (the list is the full row) and the DLL
//         ignores its own columns' values, reads the vessel, and compares with kOS's row. No 4th item / an older script: the full list.
// The file gets CRLF line ends like kOS's LOG. KSP.log lines start with [KalsFlLog].
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using kOS.Safe.Encapsulation;
using kOS.Safe.Encapsulation.Suffixes;
using UnityEngine;

namespace KalsCoproc
{
    public partial class KalsAddon
    {
        static bool flOn, flCheck;
        static string flPath, flHead, flErr = "";
        static string[] flCols;
        static int[] flSmp;    // per column: 0 = kOS hands the value, else the sampler id
        static readonly string[] flSmpNames = { "altitude", "vert_speed", "speed_srf", "speed_orb", "mass", "q_pa", "rho", "ship_lat", "ship_lng", "warp_rate" };
        static int flNrow, flCmpN, flCmpBad, flBadLogged;
        static readonly StringBuilder flSb = new StringBuilder(4096);

        partial void RegisterFlLog()
        {
            AddSuffix("FLOGSETUP", new OneArgsSuffix<StringValue, ListValue>(l => new StringValue(FlSetup(l))));
            AddSuffix("FLOGROW", new TwoArgsSuffix<StringValue, ListValue, StringValue>((l, k) => new StringValue(FlRow(shared.Vessel, l, k == null ? "" : k.ToString()))));
            AddSuffix("FLOGDIFFS", new Suffix<ListValue>(() =>
            {
                var l = new ListValue(); l.Add(ScalarValue.Create(flCmpN)); l.Add(ScalarValue.Create(flCmpBad)); return l;
            }));
            AddSuffix("FLOGSAMPLED", new Suffix<ListValue>(() =>
            {
                var l = new ListValue(); foreach (string s in flSmpNames) l.Add(new StringValue(s)); return l;
            }));
            AddSuffix("FLOGERROR", new Suffix<StringValue>(() => new StringValue(flErr)));
        }

        static string FlSetup(ListValue l)
        {
            try
            {
                if (l == null || l.Count < 3) return "error short list";
                flPath = AlPath(l[0].ToString()); flHead = l[1].ToString(); flCols = flHead.Split(',');
                flCheck = ((BooleanValue)l[2]).Value;
                flSmp = new int[flCols.Length];
                if (l.Count >= 4)
                {
                    var keys = (ListValue)l[3];
                    for (int i = 0; i < keys.Count && i + 1 < flCols.Length; i++)
                        flSmp[i + 1] = Array.IndexOf(flSmpNames, keys[i].ToString()) + 1;
                }
                if (flCheck) { flPath += ".cs"; File.WriteAllText(flPath, flHead + "\r\n"); }
                FlSummary(); flPrevKos = null; flPrevKos2 = null; flNrow = 0; flCmpN = 0; flCmpBad = 0; flBadLogged = 0; flErr = "";
                flOn = true;
                Debug.Log("[KalsFlLog] on: " + flPath + ", " + flCols.Length + " columns" + (flCheck ? " (CHECK)" : ""));
                return "";
            }
            catch (Exception ex) { flOn = false; flErr = ex.GetType().Name + ": " + ex.Message; return "error " + flErr; }
        }

        static string FlRow(Vessel v, ListValue l, string kosRow)
        {
            try
            {
                if (!flOn) return "error off";
                flSb.Length = 0;
                int ncol = flCols.Length, p = 0;   // l[0] = now (T1370b: p was 1, the row read one value late and ended 'short row' every time)
                bool any = false;
                for (int i = 1; i < ncol; i++) if (flSmp[i] != 0) { any = true; break; }
                if (any && v == null) { flErr = "no vessel"; FlOnce(flErr); return "error no vessel"; }
                for (int i = 0; i < ncol; i++)
                {
                    if (i > 0) flSb.Append(',');
                    if (i > 0 && flSmp[i] != 0)
                    {
                        if (!flCheck) { flSb.Append(AlN(FlSample(flSmp[i], v), 6)); continue; }
                        p++;     // CHECK mode: the list is the full row, kOS's value for this column is ignored
                        flSb.Append(AlN(FlSample(flSmp[i], v), 6));
                        continue;
                    }
                    if (p >= l.Count) { flErr = "short row at column " + i + " of " + ncol + " (list " + l.Count + ")"; FlOnce(flErr); return "error short row"; }
                    Structure s = l[p++];
                    if (i == 0) flSb.Append(AlN(HoD(s), 4));
                    else if (s is ScalarValue) flSb.Append(AlN(HoD(s), 6));
                    else flSb.Append(s == null ? "" : s.ToString());
                }
                string row = flSb.ToString();
                File.AppendAllText(flPath, row + "\r\n");
                flNrow++;
                if (flCheck) FlCompare(kosRow, row);
                return "";
            }
            catch (Exception ex)
            {
                flErr = ex.GetType().Name + ": " + ex.Message;
                Debug.Log("[KalsFlLog] error: " + flErr + "\n" + ex.StackTrace);
                flOn = false;
                return "error " + flErr;
            }
        }

        // the plain SHIP reads, as kOS's getters (and ops3q's / ops6q's delegates) compute them
        static double FlSample(int id, Vessel v)
        {
            switch (id)
            {
                case 1: return v.altitude;
                case 2: return v.verticalSpeed;
                case 3: return v.srf_velocity.magnitude;
                case 4: return v.obt_velocity.magnitude;
                case 5: return (double)v.GetTotalMass();
                case 6: return v.dynamicPressurekPa * 0.009869232667160128 * 101.325 * 1000;
                case 7:
                    {
                        double vv = v.srf_velocity.magnitude;
                        if (vv < 1) return 0;
                        return 2 * (v.dynamicPressurekPa * 0.009869232667160128) * 101.325 * 1000 / Math.Pow(vv, 2);
                    }
                case 8: return v.mainBody.GetLatitude(v.CoMD);
                case 9:
                    {
                        double lng = v.mainBody.GetLongitude(v.CoMD, false);
                        while (lng < -180) lng += 360; while (lng >= 180) lng -= 360;
                        return lng;
                    }
                default: return (double)TimeWarp.CurrentRate;
            }
        }

        static string flOnceErr = "";
        static void FlOnce(string e) { if (e == flOnceErr) return; flOnceErr = e; Debug.Log("[KalsFlLog] row error: " + e); }
        static int flFirstBad;
        internal static string FlSum() { return flCmpBad == 0 ? "[KalsFlLog] CHECK ok: compared " + flCmpN + " rows, 0 diffs" : "[KalsFlLog] CHECK FAIL: " + flCmpBad + " diffs in " + flCmpN + " rows, first at row " + flFirstBad; }
        // the CHECK result so far (the last such line of a run is its total: kOS gives the DLL no end-of-log call)
        static void FlSummary()
        {
            if (!flCheck || flCmpN == 0) return;
            Debug.Log(FlSum());
        }

        static string flPrevKos, flPrevKos2;
        // T1375: the kOS twin row and this row read the vessel one physics frame apart. A SAMPLED column (flSmp != 0) may differ by
        // up to the kOS row's own step to the previous row (+ a tiny relative / absolute floor); every other column must be equal.
        static bool FlSkewOk(string kos, string cs, string prev, string prev2 = null)
        {
            string[] a = kos.Split(','), b = cs.Split(','), c = prev == null ? null : prev.Split(','), d = prev2 == null ? null : prev2.Split(',');
            if (a.Length != b.Length || flSmp == null) return false;
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == b[i]) continue;
                if (i >= flSmp.Length || flSmp[i] == 0) return false;
                double x, y, z = 0, z2 = 0;
                if (!double.TryParse(a[i], System.Globalization.NumberStyles.Float, ci, out x) || !double.TryParse(b[i], System.Globalization.NumberStyles.Float, ci, out y)) return false;
                double tol = 1e-4 * Math.Abs(x) + 1e-3;
                if (c != null && i < c.Length && double.TryParse(c[i], System.Globalization.NumberStyles.Float, ci, out z))
                {
                    // T1379: a column at a turning point (vert_speed at its peak) has a tiny step to the previous row by chance:
                    // also allow the step one row further back (SAIL 20261215_022526 row 2706: 0.0084 diff vs 0.0051 step)
                    double st = Math.Abs(x - z);
                    if (d != null && i < d.Length && double.TryParse(d[i], System.Globalization.NumberStyles.Float, ci, out z2)) st = Math.Max(st, Math.Abs(z - z2));
                    tol += st;
                }
                else tol += 1e-2 * Math.Abs(x) + 1;
                if (Math.Abs(x - y) > tol) return false;
            }
            return true;
        }

        static void FlCompare(string kos, string cs)
        {
            flCmpN++;
            if (flCmpN % 500 == 0) FlSummary();
            string prevKos = flPrevKos, prevKos2 = flPrevKos2; flPrevKos2 = flPrevKos; flPrevKos = kos;
            if (kos == cs || FlSkewOk(kos, cs, prevKos, prevKos2)) { return; }
            flCmpBad++;
            if (flCmpBad == 1) flFirstBad = flNrow;
            if (flBadLogged >= 40) return;
            flBadLogged++;
            string[] a = kos.Split(','), b = cs.Split(',');
            var sb = new StringBuilder("[KalsFlLog] row " + flNrow + ":");
            int n = Math.Max(a.Length, b.Length);
            for (int i = 0; i < n; i++)
            {
                string x = i < a.Length ? a[i] : "<none>", y = i < b.Length ? b[i] : "<none>";
                if (x != y) sb.Append(' ').Append(i == 0 ? "UT" : (i < flCols.Length ? flCols[i] : "col" + i)).Append(" kos=").Append(x).Append(" cs=").Append(y).Append(';');
            }
            Debug.Log(sb.ToString());
        }
    }
}
