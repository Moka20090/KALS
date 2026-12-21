// T1332 (of T1318): the TAEM page redraw (~10 Hz, lib_land's tdNxt) made in C# without kOS's ldState (a 16-key LEXICON, ~18 KB a call).
//     ADDONS:KALS:TDDRAWV(tg, inp)  = TDDRAW(tg, ldState(), inp) for kind 0 (the TAEM pages) with the state built here: the nine keys the
//         page reads (x y h hdot psd vh surfv mach qbar) from the vessel and kOS's ldRwy / TG_D2R globals, by ldState's own math.
//     ADDONS:KALS:TDSTCHK(st)       = CHECK: kOS's own ldState lexicon is compared key by key with the state built here, [KalsTaemPg] in KSP.log.
//     ADDONS:KALS:TDPGDIFFS         = LIST(states compared, max diff in units of its rate x 0.2 s; > 1 = a real difference).
// Reads as the ascent log / B5 (KalsAddon.EntryIn.cs): UP = upAxis normalized, NORTH = Exclude(upAxis, body up), DYNAMICPRESSURE in atm,
// ALTITUDEPRESSURE = body.GetPressure * kPa-to-atm; kOS's degree trig and ARCSIN (Tdm).
using System;
using kOS.Safe.Encapsulation;
using kOS.Safe.Encapsulation.Suffixes;
using UnityEngine;

namespace KalsCoproc
{
    public partial class KalsAddon
    {
        static int tpN, tpBadLog, tpBad, tpFirstBad;
        static double tpMax;
        const double TpWin = 0.2;   // s: two physics frames of sample-time offset between ldState and TpState
        static readonly string[] TpKeys = { "x", "y", "h", "hdot", "psd", "vh", "surfv", "mach", "qbar" };

        static double TpNorm180(double x)
        {
            while (!(x <= 180.0)) x -= 360.0;
            while (!(x > -180.0)) x += 360.0;
            return x;
        }

        static double TpRwy(Lexicon rwy, string k)
        {
            var key = new StringValue(k);
            if (!rwy.ContainsKey(key)) throw new Exception("ldRwy has no " + k);
            return Tdm.D(rwy[key]);
        }

        // ldState's nine page keys, in TpKeys' order
        double[] TpState()
        {
            Vessel v = shared.Vessel;
            if (v == null) throw new Exception("no vessel");
            var rwy = Structure.FromPrimitiveWithAssert(shared.Cpu.GetValue("$ldRwy", false)) as Lexicon;
            if (rwy == null) throw new Exception("no ldRwy");
            double d2r = Tdm.D(Structure.FromPrimitiveWithAssert(shared.Cpu.GetValue("$TG_D2R", false)));
            double rlat = TpRwy(rwy, "lat"), rlon = TpRwy(rwy, "lon"), rhdg = TpRwy(rwy, "hdg"), relev = TpRwy(rwy, "elev");
            CelestialBody body = v.mainBody;
            double lat2 = body.GetLatitude(v.CoMD, false), lon2 = body.GetLongitude(v.CoMD, false);   // T1349: kOS SHIP:GEOPOSITION = GeoCoordinates(orbitable): GetLatitude(CoMD + GetPositionError, FALSE)
            lon2 = ((lon2 + 180.0) % 360.0 + 360.0) % 360.0 - 180.0;       // kOS GeoCoordinates: DegreeFix(lng, -180)
            // ldGreatCircle
            double dl = lon2 - rlon;
            double sh = Tdm.Sin((lat2 - rlat) / 2.0), sl = Tdm.Sin(dl / 2.0);
            double a = sh * sh + Tdm.Cos(rlat) * Tdm.Cos(lat2) * sl * sl;
            double asn = Math.Asin(Math.Min(1.0, Math.Sqrt(a))) * 180.0 / Math.PI;
            double dist = 2.0 * body.Radius * asn * d2r;
            double brg = Tdm.Atan2(Tdm.Sin(dl) * Tdm.Cos(lat2), Tdm.Cos(rlat) * Tdm.Sin(lat2) - Tdm.Sin(rlat) * Tdm.Cos(lat2) * Tdm.Cos(dl));
            if (brg < 0) brg += 360.0;
            double rel = TpNorm180(brg - rhdg);
            // ldState
            Vector3d vs = v.srf_velocity;
            Vector3d upa = v.upAxis;
            Vector3d up = upa.normalized;
            Vector3d north = Vector3d.Exclude(upa, (Vector3d)body.transform.up).normalized;
            double hdot = Vector3d.Dot(vs, up);
            Vector3d vhv = vs - up * hdot;
            double vh = vhv.magnitude;
            Vector3d east = Vector3d.Cross(up, north);
            double hdg = Tdm.Atan2(Vector3d.Dot(vhv, east), Vector3d.Dot(vhv, north));
            if (hdg < 0) hdg += 360.0;
            double psd = TpNorm180(hdg - rhdg);
            double surfv = vs.magnitude;
            double alt = v.altitude;
            double qbar = v.dynamicPressurekPa * 0.009869232667160128 * 101.325 * 1000;
            // ldMach
            double ps = body.GetPressure(alt) * 0.009869232667160128 * 101.325 * 1000;
            double mach = ps < 0.0001 ? 0.0 : Math.Sqrt(Math.Max(2 * qbar / (1.4 * ps), 0));
            return new[] { dist * Tdm.Cos(rel), dist * Tdm.Sin(rel), alt - relev, hdot, psd, vh, surfv, mach, qbar };
        }

        internal static string TpSum() { return tpBad == 0 ? "[KalsTaemPg] CHECK ok: compared " + tpN + " rows, 0 diffs" : "[KalsTaemPg] CHECK FAIL: " + tpBad + " key diffs in " + tpN + " rows, first at row " + tpFirstBad; }
        internal static void TpCmpKey(int i, double kv, double cs, double rate)
        {
            double d = Math.Abs(kv - cs) / (rate * TpWin);
            if (d > tpMax) tpMax = d;
            if (d > 1.0) { tpBad++; if (tpBad == 1) tpFirstBad = tpN; }
            if (d > 1.0 && tpBadLog < 60)
            {
                tpBadLog++;
                Debug.Log("[KalsTaemPg] " + TpKeys[i] + " differs by " + d + " x the " + TpWin + " s window kos=" + kv + " cs=" + cs);
            }
        }

        void RegisterTdLive()
        {
            AddSuffix("TDDRAWV", new TwoArgsSuffix<Structure, Lexicon, ListValue>((tg, inp) =>
            {
                try
                {
                    double[] s = TpState();
                    var st = new Lexicon();
                    for (int i = 0; i < TpKeys.Length; i++) st.Add(new StringValue(TpKeys[i]), ScalarValue.Create(s[i]));
                    return tdHost.Draw(tg, st, inp);
                }
                catch (Exception ex) { return new StringValue("error " + ex.GetType().Name + ": " + ex.Message); }
            }));
            AddSuffix("TDSTCHK", new OneArgsSuffix<StringValue, Lexicon>(k =>
            {
                try
                {
                    double[] s = TpState();
                    tpN++;
                    // kOS's ldState runs over several VM slices, so its sample is about one physics frame (~0.08 s) older than this
                    // one (T1362: every key's difference = its rate x 0.079 s). Each key may differ by its fastest rate x TpWin.
                    double sv = Math.Max(Math.Abs(s[6]), 1.0);
                    double[] rate = { sv, sv, Math.Abs(s[3]) + 1.0, 60.0, 10.0, 60.0, 60.0, 0.5, 5000.0 };   // x y h hdot psd vh surfv mach qbar per s
                    for (int i = 0; i < TpKeys.Length; i++)
                    {
                        double kv = Tdm.D(k[new StringValue(TpKeys[i])]);
                        TpCmpKey(i, kv, s[i], rate[i]);          // d = diff / (rate x TpWin): 1.0 = the most a TpWin phase offset explains
                    }
                    if (tpN % 200 == 0) Debug.Log(TpSum());
                    return new StringValue("");
                }
                catch (Exception ex) { return new StringValue("error " + ex.GetType().Name + ": " + ex.Message); }
            }));
            AddSuffix("TDPGDIFFS", new Suffix<ListValue>(() =>
            {
                var l = new ListValue(); l.Add(ScalarValue.Create(tpN)); l.Add(ScalarValue.Create(tpMax)); return l;
            }));
        }
    }
}
