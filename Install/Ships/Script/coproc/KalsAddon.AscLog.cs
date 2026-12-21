// The ascent log's row (ascent_log.ks lgTick) built and written in C#, from the vessel itself: kOS hands over nothing per tick.
//     ADDONS:KALS:ASCLOGSETUP(LIST(csv, txt, step, stepPad, fdDt, endS, maxMet, flush, waxisX, waxisY, waxisZ, wmag, j2, rj2, j2on,
//         header)) -> "" or "error ...": the paths are kOS's (0:/logs/...), the constants the file's own globals, so the rows
//         are the ones lgTick builds. The engines are sorted by part name as lgEngines does (PC.4Seg.RSRM SRB, rmm.cotopaxi SSME,
//         benjee10.AJ10.v2 OMS, the rest other); the finite-difference window, the events and the stop rule are lgTick's, line
//         for line.
//     ADDONS:KALS:ASCLOGTICK(kosRow) -> LIST(next interval s, done, rows): one row. kosRow = "" in flight; in CHECK mode
//         (kOS's lgTick still runs, writing its own files) it is kOS's row of the same tick and every column that differs
//         is logged ("[KalsAscLog] row n MET m <column> kos=.. cs=..", the first 40 rows with a difference).
//     ADDONS:KALS:ASCLOGDIFFS -> LIST(rows compared, rows that differ), ASCLOGERROR -> "" or the last error.
// The rows are lgTick's text: ROUND(x, d) = Math.Round(x, d) (ToEven, kOS FunctionRound), printed by kOS's own
// ScalarValue.ToString(); the file gets CRLF line ends like kOS's LOG; the events go to the .txt. Vessel reads as kOS reads
// them (ildump kOS.dll): UP = upAxis normalized, NORTH = Exclude(upAxis, body.transform.up) normalized, FACING = the
// ReferenceTransform's rotation * Euler(-90, 0, 0), ALT:RADAR (ocean: heightFromTerrain > 0 ? min(it, altitude) : altitude;
// else heightFromTerrain > 0 ? it : altitude), DYNAMICPRESSURE = dynamicPressurekPa * 0.009869232667160128, SHIP:MASS =
// GetTotalMass, PILOTMAINTHROTTLE = FlightInputHandler.state.mainThrottle, engine THRUST = the modules' finalThrust and
// AVAILABLETHRUST = ModuleEnginesExtensions.GetThrust(engine, null, true, 1, true) (float maths), the gimbal angles =
// actuation.x / .z (0 when locked), the resources the sum of the parts' amounts.
// KSP.log lines start with [KalsAscLog].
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
        struct AlSample { public double T; public Vector3d R, V, Bp; }

        static bool alOn;
        static string alCsv, alTxt, alHead;
        static double alStep, alStepPad, alFdDt, alEndS, alMaxMet;
        static int alFlush;
        static Vector3d alWaxis;
        static double alWmag, alJ2, alRj2;
        static bool alJ2On;
        static readonly List<AlSample> alFdq = new List<AlSample>();
        static readonly List<ModuleEngines> alEngS = new List<ModuleEngines>(), alEngM = new List<ModuleEngines>(),
            alEngO = new List<ModuleEngines>(), alEngX = new List<ModuleEngines>();
        static readonly List<Part> alPartS = new List<Part>(), alPartM = new List<Part>(), alPartO = new List<Part>(), alPartX = new List<Part>();
        static int alNparts;
        static string alPstat = "";
        static int alPstage = -1;
        static bool alSrbOn, alSsmeOn, alSsmeRan, alDone;
        static double alSsmeOffT;
        static int alNrow, alCmpN, alCmpBad, alBadLogged;
        static string alErr = "";
        static string[] alCols;
        static readonly List<string> alRows = new List<string>();
        static readonly StringBuilder alEv = new StringBuilder();

        partial void RegisterAscLog()
        {
            AddSuffix("ASCLOGSETUP", new OneArgsSuffix<StringValue, ListValue>(l => new StringValue(AlSetup(shared.Vessel, l))));
            AddSuffix("ASCLOGTICK", new OneArgsSuffix<Structure, StringValue>(s => AlTick(shared.Vessel, s == null ? "" : s.ToString())));
            AddSuffix("ASCLOGDIFFS", new Suffix<ListValue>(() =>
            {
                var l = new ListValue(); l.Add(ScalarValue.Create(alCmpN)); l.Add(ScalarValue.Create(alCmpBad)); return l;
            }));
            AddSuffix("ASCLOGERROR", new Suffix<StringValue>(() => new StringValue(alErr)));
        }

        // kOS's ROUND(x, d) and its text
        static string AlN(double x, int d) { return ScalarValue.Create(Math.Round(x, d)).ToString(); }
        static string AlI(int k) { return ScalarValue.Create(k).ToString(); }

        static string AlPath(string p)
        {
            if (p.StartsWith("0:/") || p.StartsWith("0:\\")) p = Path.Combine(KSPUtil.ApplicationRootPath, "Ships/Script/" + p.Substring(3));
            return p;
        }

        static string AlSetup(Vessel v, ListValue l)
        {
            try
            {
                if (v == null || l == null || l.Count < 16) return "error no vessel / short list";
                alCsv = AlPath(l[0].ToString()); alTxt = AlPath(l[1].ToString());
                alStep = HoD(l[2]); alStepPad = HoD(l[3]); alFdDt = HoD(l[4]); alEndS = HoD(l[5]); alMaxMet = HoD(l[6]);
                alFlush = (int)Math.Round(HoD(l[7]));
                alWaxis = new Vector3d(HoD(l[8]), HoD(l[9]), HoD(l[10])); alWmag = HoD(l[11]); alJ2 = HoD(l[12]); alRj2 = HoD(l[13]);
                alJ2On = ((BooleanValue)l[14]).Value;
                alHead = l[15].ToString(); alCols = alHead.Split(',');
                alFdq.Clear(); alRows.Clear(); alEv.Length = 0;
                alPstat = ""; alPstage = -1; alSrbOn = false; alSsmeOn = false; alSsmeRan = false; alSsmeOffT = 0; alNrow = 0; alDone = false;
                alCmpN = 0; alCmpBad = 0; alBadLogged = 0; alErr = "";
                AlEngines(v);
                alOn = true;
                Debug.Log("[KalsAscLog] on: " + alCsv + ", engines " + alEngS.Count + " SRB " + alEngM.Count + " SSME " + alEngO.Count + " OMS " + alEngX.Count + " other");
                return "";
            }
            catch (Exception ex) { alOn = false; alErr = ex.GetType().Name + ": " + ex.Message; return "error " + alErr; }
        }

        static void AlEngines(Vessel v)
        {
            alEngS.Clear(); alEngM.Clear(); alEngO.Clear(); alEngX.Clear();
            alPartS.Clear(); alPartM.Clear(); alPartO.Clear(); alPartX.Clear();
            foreach (Part p in v.parts)
            {
                var mods = new List<ModuleEngines>();
                foreach (PartModule m in p.Modules) { var e = m as ModuleEngines; if (e != null) mods.Add(e); }
                if (mods.Count == 0) continue;
                string n = p.name;
                List<Part> pl; List<ModuleEngines> el;
                if (n == "PC.4Seg.RSRM") { pl = alPartS; el = alEngS; }
                else if (n == "rmm.cotopaxi") { pl = alPartM; el = alEngM; }
                else if (n == "benjee10.AJ10.v2") { pl = alPartO; el = alEngO; }
                else { pl = alPartX; el = alEngX; }
                pl.Add(p); el.Add(mods[0]);
            }
            alNparts = v.parts.Count;
        }

        // one engine part's THRUST (kOS EngineValue: the sum of the modules' finalThrust as a float) over a list
        static double AlThrust(List<Part> parts)
        {
            double s = 0;
            foreach (Part p in parts)
            {
                double t = 0;
                foreach (PartModule m in p.Modules) { var e = m as ModuleEngines; if (e != null) t += e.finalThrust; }
                s += (double)(float)t;
            }
            return s;
        }

        static float AlAvailOne(ModuleEngines e)
        {
            if (e == null || !e.isOperational) return 0f;
            float tp = 1f * e.thrustPercentage / 100f;
            float atm = 1f, vel = 1f;
            if (e.atmChangeFlow) atm = (float)(e.part.atmDensity / 1.225000023841858);
            if (e.useAtmCurve && e.atmCurve != null) atm = e.atmCurve.Evaluate(atm);
            if (e.useVelCurve && e.velCurve != null) vel *= e.velCurve.Evaluate((float)e.vessel.mach);
            float isp = e.atmosphereCurve.Evaluate(Mathf.Max(0f, (float)e.part.staticPressureAtm));
            return Mathf.Lerp(e.minFuelFlow, e.maxFuelFlow, tp) * atm * isp * e.g * vel;
        }

        static double AlAvail(List<Part> parts)
        {
            double s = 0;
            foreach (Part p in parts)
            {
                double t = 0;
                foreach (PartModule m in p.Modules) { var e = m as ModuleEngines; if (e != null) t += AlAvailOne(e); }
                s += (double)(float)t;
            }
            return s;
        }

        static string AlGimbals(List<Part> parts)
        {
            var g = new List<string>();
            for (int k = 0; k < 3; k++)
            {
                ModuleGimbal gm = null;
                if (k < parts.Count) { foreach (PartModule m in parts[k].Modules) { gm = m as ModuleGimbal; if (gm != null) break; } }
                if (gm != null)
                {
                    g.Add(AlN(gm.gimbalLock ? 0.0 : (double)gm.actuation.x, 3));
                    g.Add(AlN(gm.gimbalLock ? 0.0 : (double)gm.actuation.z, 3));
                }
                else { g.Add(""); g.Add(""); }
            }
            return string.Join(",", g.ToArray());
        }

        static string AlStatus(Vessel v)
        {
            switch (v.situation)
            {
                case Vessel.Situations.LANDED: return "LANDED";
                case Vessel.Situations.SPLASHED: return "SPLASHED";
                case Vessel.Situations.PRELAUNCH: return "PRELAUNCH";
                case Vessel.Situations.FLYING: return "FLYING";
                case Vessel.Situations.SUB_ORBITAL: return "SUB_ORBITAL";
                case Vessel.Situations.ORBITING: return "ORBITING";
                case Vessel.Situations.ESCAPING: return "ESCAPING";
                case Vessel.Situations.DOCKED: return "DOCKED";
            }
            return v.situation.ToString().ToUpperInvariant();
        }

        static void AlEvent(double met, double now, string msg)
        {
            alEv.Append("  MET ").Append(AlN(met, 2)).Append("  UT ").Append(AlN(now, 2)).Append("  ").Append(msg).Append("\r\n");
        }

        static void AlFlush()
        {
            try
            {
                if (alRows.Count > 0) { File.AppendAllText(alCsv, string.Join("\r\n", alRows.ToArray()) + "\r\n"); alRows.Clear(); }
                if (alEv.Length > 0) { File.AppendAllText(alTxt, alEv.ToString()); alEv.Length = 0; }
            }
            catch (Exception ex) { alErr = "write: " + ex.Message; }
        }

        // lib_ascent_log's lgJ2
        static Vector3d AlJ2(Vector3d rv, double mu)
        {
            double rmag = rv.magnitude;
            double z = Vector3d.Dot(rv, alWaxis);
            double k = -1.5 * alJ2 * mu * alRj2 * alRj2 / Math.Pow(rmag, 5);
            double zz = 5.0 * z * z / (rmag * rmag);
            return (rv * (1.0 - zz) + alWaxis * (2.0 * z)) * k;
        }

        static Structure AlTick(Vessel v, string kosRow)
        {
            var res = new ListValue();
            try
            {
                if (!alOn || v == null) { res.Add(ScalarValue.Create(0.1)); res.Add(new BooleanValue(true)); res.Add(ScalarValue.Create(alNrow)); return res; }
                CelestialBody body = v.mainBody;
                double now = Planetarium.GetUniversalTime();
                double met = v.missionTime;
                Vector3d upv = v.upAxis; upv = upv.normalized;
                Vector3d nv = Vector3d.Exclude(v.upAxis, (Vector3d)body.transform.up).normalized;
                Vector3d ev = Vector3d.Cross(upv, nv);
                Vector3d vsrf = v.srf_velocity;
                Vector3d vv = v.obt_velocity;
                Vector3d com = v.CoMD;
                Vector3d rv = -(body.position - com);
                Vector3d bp = body.GetWorldSurfacePosition(0.0, 0.0, 0.0) - com - (body.position - com);
                Quaternion F = v.ReferenceTransform.rotation * Quaternion.Euler(-90, 0, 0);
                Vector3d fv = (Vector3d)(F * Vector3.forward), tv = (Vector3d)(F * Vector3.up);
                string stat = AlStatus(v);
                int stg = v.currentStage;
                if (v.parts.Count != alNparts)
                {
                    AlEvent(met, now, "parts " + alNparts + " -> " + v.parts.Count);
                    AlEngines(v);
                }
                double thrS = AlThrust(alPartS), thrM = AlThrust(alPartM), thrO = AlThrust(alPartO), thrX = AlThrust(alPartX);
                double avlM = AlAvail(alPartM);
                double solid = 0, lh2 = 0, ox = 0, lf = 0, mono = 0;
                foreach (Part p in v.parts)
                    foreach (PartResource r in p.Resources)
                    {
                        string rn = r.resourceName;
                        if (rn == "SolidFuel") solid += r.amount;
                        else if (rn == "LqdHydrogen") lh2 += r.amount;
                        else if (rn == "Oxidizer") ox += r.amount;
                        else if (rn == "LiquidFuel") lf += r.amount;
                        else if (rn == "MonoPropellant") mono += r.amount;
                    }

                // the finite difference over the last alFdDt (lib_vehicle.ks fdSample, sliding)
                alFdq.Add(new AlSample { T = now, R = rv, V = vv, Bp = bp });
                while (!(alFdq.Count < 3 || now - alFdq[1].T < alFdDt)) alFdq.RemoveAt(0);
                AlSample s0 = alFdq[0];
                double dt = now - s0.T;
                double[] fdv = new double[7];
                if (dt >= 0.5 * alFdDt)
                {
                    Vector3d wv = alWaxis * alWmag;
                    Vector3d wb = Vector3d.Cross(wv, s0.Bp);
                    double fk = 1 - Vector3d.Dot(bp - s0.Bp, wb) / (dt * Math.Max(wb.sqrMagnitude, 1e-9));
                    double kdt = dt * Math.Min(Math.Max(fk, 0), 1);
                    Vector3d pv = s0.V - Vector3d.Cross(wv, s0.V) * kdt;
                    Vector3d pr = s0.R - Vector3d.Cross(wv, s0.R) * kdt;
                    Vector3d atot = (vv - pv) / dt;
                    Vector3d rmid = (rv + pr) * 0.5;
                    double mu = body.gravParameter;
                    Vector3d gmid = -rmid.normalized * (mu / rmid.sqrMagnitude);
                    if (alJ2On) gmid = gmid + AlJ2(rmid, mu);
                    Vector3d sfv = atot - gmid;
                    Vector3d vrel = (vv + pv) * 0.5 - Vector3d.Cross(wv, rmid);
                    double along = 0;
                    if (vrel.magnitude > 1) along = -Vector3d.Dot(sfv, vrel.normalized);
                    fdv[0] = dt; fdv[1] = Vector3d.Dot(sfv, nv); fdv[2] = Vector3d.Dot(sfv, ev); fdv[3] = Vector3d.Dot(sfv, upv);
                    fdv[4] = Vector3d.Dot(sfv, fv); fdv[5] = along; fdv[6] = fk;
                }

                // events
                if (stat != alPstat) { AlEvent(met, now, "status " + stat); alPstat = stat; }
                if (stg != alPstage) { AlEvent(met, now, "stage " + AlI(stg)); alPstage = stg; }
                if ((thrS > 1) != alSrbOn)
                {
                    alSrbOn = thrS > 1;
                    AlEvent(met, now, alSrbOn ? "SRB thrust on" : "SRB thrust off");
                }
                if ((thrM > 1) != alSsmeOn)
                {
                    alSsmeOn = thrM > 1;
                    AlEvent(met, now, alSsmeOn ? "SSME thrust on" : "SSME thrust off");
                    if (!alSsmeOn) alSsmeOffT = now;
                }
                if (thrM > 100) alSsmeRan = true;

                int sc = 9;
                if (stat == "PRELAUNCH") sc = 0;
                else if (stat == "FLYING") sc = 1;
                else if (stat == "SUB_ORBITAL") sc = 2;
                else if (stat == "ORBITING") sc = 3;

                double alt = v.altitude, hft = v.heightFromTerrain, radar;
                if (body.ocean) radar = hft > 0 ? Math.Min(hft, alt) : alt; else radar = hft > 0 ? hft : alt;
                double lat = (double)(float)v.latitude, lng = (double)(float)(((v.longitude + 180.0) % 360.0 + 360.0) % 360.0 - 180.0);   // kOS VesselUtils.GetVesselLatitude / Longitude: vessel.latitude CAST TO FLOAT (not the CoM point)
                while (lng < -180) lng += 360; while (lng >= 180) lng -= 360;
                double qatm = v.dynamicPressurekPa * 0.009869232667160128;
                double patm = body.GetPressure(alt) * 0.009869232667160128;
                double pilot = (v == FlightGlobals.ActiveVessel) ? (double)FlightInputHandler.state.mainThrottle : 0.0;
                double mass = (double)v.GetTotalMass();
                var sb = new StringBuilder(640);
                sb.Append(AlN(now, 3)).Append(',').Append(AlN(met, 3)).Append(',').Append(AlI(sc)).Append(',').Append(AlI(stg)).Append(',')
                  .Append(AlN(lat, 6)).Append(',').Append(AlN(lng, 6)).Append(',').Append(AlN(alt, 2)).Append(',').Append(AlN(radar, 2)).Append(',')
                  .Append(AlN(Vector3d.Dot(vsrf, nv), 3)).Append(',').Append(AlN(Vector3d.Dot(vsrf, ev), 3)).Append(',').Append(AlN(Vector3d.Dot(vsrf, upv), 3)).Append(',')
                  .Append(AlN(vv.magnitude, 3)).Append(',').Append(AlN(mass, 4)).Append(',').Append(AlN(thrS, 2)).Append(',').Append(AlN(thrM, 2)).Append(',')
                  .Append(AlN(avlM, 2)).Append(',').Append(AlN(thrO, 3)).Append(',').Append(AlN(thrX, 3)).Append(',').Append(AlN(pilot, 4)).Append(',')
                  .Append(AlN(qatm * 101.325 * 1000, 2)).Append(',').Append(AlN(patm * 101.325 * 1000, 2)).Append(',')
                  .Append(AlN(Vector3d.Dot(fv, nv), 5)).Append(',').Append(AlN(Vector3d.Dot(fv, ev), 5)).Append(',').Append(AlN(Vector3d.Dot(fv, upv), 5)).Append(',')
                  .Append(AlN(Vector3d.Dot(tv, nv), 5)).Append(',').Append(AlN(Vector3d.Dot(tv, ev), 5)).Append(',').Append(AlN(Vector3d.Dot(tv, upv), 5)).Append(',')
                  .Append(AlN(fdv[0], 3)).Append(',').Append(AlN(fdv[1], 4)).Append(',').Append(AlN(fdv[2], 4)).Append(',').Append(AlN(fdv[3], 4)).Append(',')
                  .Append(AlN(fdv[4], 4)).Append(',').Append(AlN(fdv[5], 4)).Append(',').Append(AlN(fdv[6], 4)).Append(',')
                  .Append(AlN(solid, 2)).Append(',').Append(AlN(lh2, 1)).Append(',').Append(AlN(ox, 2)).Append(',').Append(AlN(lf, 2)).Append(',')
                  .Append(AlN(v.orbit.ApA, 1)).Append(',').Append(AlN(v.orbit.PeA, 1)).Append(',')
                  .Append(AlGimbals(alPartM)).Append(',').Append(AlN(mono, 3));
                string row = sb.ToString();
                alRows.Add(row);
                alNrow++;
                if (kosRow.Length > 0) AlCompare(kosRow, row, met);

                if ((alSsmeRan && !alSsmeOn && now - alSsmeOffT >= alEndS) || met > alMaxMet)
                {
                    alDone = true;
                    AlEvent(met, now, "logger stops (" + alNrow + " rows)");
                }
                if (alRows.Count >= alFlush || alDone) AlFlush();
                double next = (stat == "PRELAUNCH" && thrS + thrM + thrO < 1) ? alStepPad : alStep;
                res.Add(ScalarValue.Create(next)); res.Add(new BooleanValue(alDone)); res.Add(ScalarValue.Create(alNrow));
                if (alDone) { alOn = false; Debug.Log("[KalsAscLog] done: " + alNrow + " rows, compared " + alCmpN + ", differing " + alCmpBad);
                    if (alCmpN > 0) Debug.Log(AlSum()); }
                return res;
            }
            catch (Exception ex)
            {
                alErr = ex.GetType().Name + ": " + ex.Message;
                Debug.Log("[KalsAscLog] error: " + alErr + "\n" + ex.StackTrace);
                return new StringValue("error " + alErr);
            }
        }

        // T1351: two printed numbers that differ by one unit of the last printed digit are the same value rounded twice
        // (kOS rounds a double, the C# prints a float-sourced one: 19.4354 vs 19.4355), not a difference.
        static bool AlSame(string x, string y)
        {
            if (x == y) return true;
            double dx, dy;
            if (!double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out dx) || !double.TryParse(y, NumberStyles.Float, CultureInfo.InvariantCulture, out dy)) return false;
            int d = 0;
            foreach (string s in new[] { x, y }) { int k = s.IndexOf('.'); if (k >= 0 && s.IndexOf('E') < 0 && s.IndexOf('e') < 0) d = Math.Max(d, s.Length - k - 1); }
            return Math.Abs(dx - dy) <= 1.0001 * Math.Pow(10, -d);
        }
        static int alFirstBad;
        internal static string AlSum() { return alCmpBad == 0 ? "[KalsAscLog] CHECK ok: compared " + alCmpN + " rows, 0 diffs" : "[KalsAscLog] CHECK FAIL: " + alCmpBad + " diffs in " + alCmpN + " rows, first at row " + alFirstBad; }
        // T1370b: a real flight never reaches 'logger done' (the script ends the loop first): the summary every 200 rows
        static void AlCompare(string kos, string cs, double met) { AlCompare1(kos, cs, met); if (alCmpN % 200 == 0) Debug.Log(AlSum()); }
        static void AlCompare1(string kos, string cs, double met)
        {
            alCmpN++;
            if (kos == cs) return;
            string[] a = kos.Split(','), b = cs.Split(',');
            int n = Math.Max(a.Length, b.Length);
            bool bad = false;
            for (int i = 0; i < n; i++) { if (!AlSame(i < a.Length ? a[i] : "<none>", i < b.Length ? b[i] : "<none>")) { bad = true; break; } }
            if (!bad) return;
            alCmpBad++;
            if (alCmpBad == 1) alFirstBad = alNrow;
            if (alBadLogged >= 40) return;
            alBadLogged++;
            var sb = new StringBuilder("[KalsAscLog] row " + alNrow + " MET " + met.ToString("F2", CultureInfo.InvariantCulture) + ":");
            for (int i = 0; i < n; i++)
            {
                string x = i < a.Length ? a[i] : "<none>", y = i < b.Length ? b[i] : "<none>";
                if (!AlSame(x, y)) sb.Append(' ').Append(i < alCols.Length ? alCols[i] : "col" + i).Append(" kos=").Append(x).Append(" cs=").Append(y).Append(';');
            }
            Debug.Log(sb.ToString());
        }
    }
}
