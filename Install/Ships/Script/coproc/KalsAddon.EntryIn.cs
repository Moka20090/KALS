// T1324 (B5 of T1318): the entry / TAEM / A-L DAP's per-tick vessel reads made in C#, so kOS builds no 17-23 item list of
// vectors and suffix reads each tick (the kOS garbage, T1304 fix 1).
//     ADDONS:KALS:DAPTICKV(LIST(gimbal, rud0, rud1, elvlock, rwy)) = DAPTICK(the 23 reads) with the 18 plain vessel reads taken here
//     ADDONS:KALS:GRDTICKV(LIST(auth, ac, bk, ssl, ph))              = GRDTICK(the 17 reads) with the 11 plain vessel reads taken here
//     ADDONS:KALS:DAPINCHK(kosList) / GRDINCHK(kosList): CHECK mode: kOS still builds its own list; the vessel reads made here are
//         compared item by item (vectors by component) with it and the max differences logged ([KalsEntryIn] ...).
//     ADDONS:KALS:ENTRYINDIFFS -> LIST(dap ticks compared, grd ticks compared, max abs diff seen).
// The reads are the ascent log's (KalsAddon.AscLog.cs, proven against kOS there): FACING = ReferenceTransform.rotation * Euler(-90,0,0),
// ANGULARVEL = FACING * (w.x, -w.z, w.y) of Vessel.angularVelocity, UP = upAxis normalized, NORTH = Exclude(upAxis, body up),
// radar / pressure / q as AlTick, the status as AlStatus.
using System;
using kOS.Safe.Encapsulation;
using kOS.Safe.Encapsulation.Suffixes;
using UnityEngine;

namespace KalsCoproc
{
    public partial class KalsAddon
    {
        static int eiDapN, eiGrdN, eiBadLog, eiBad, eiFirstBad;
        static double eiMax;

        static kOS.Suffixed.Vector EiV(Vector3d d) { return new kOS.Suffixed.Vector(d); }

        struct EiBase
        {
            public Vector3d W, Fv, Sv, Tv, Vs, Up, North, Vo, Gv;
            public double Ps, Dynp, Alt, Agl, Airspeed, Gspeed, Thr, Time;
            public string Status;
            public bool Sas, Brakes;
        }

        static EiBase EiRead(Vessel v)
        {
            var e = new EiBase();
            CelestialBody body = v.mainBody;
            Quaternion F = v.ReferenceTransform.rotation * Quaternion.Euler(-90, 0, 0);
            e.Fv = (Vector3d)(F * Vector3.forward); e.Tv = (Vector3d)(F * Vector3.up); e.Sv = (Vector3d)(F * Vector3.right);
            Vector3 wl = v.angularVelocity;
            e.W = (Vector3d)(F * new Vector3(wl.x, -wl.z, wl.y));
            e.Vs = v.srf_velocity;
            Vector3d upa = v.upAxis;
            e.Up = upa.normalized;
            e.North = Vector3d.Exclude(upa, (Vector3d)body.transform.up).normalized;
            e.Alt = v.altitude;
            double hft = v.heightFromTerrain;
            if (body.ocean) e.Agl = hft > 0 ? Math.Min(hft, e.Alt) : e.Alt; else e.Agl = hft > 0 ? hft : e.Alt;
            e.Dynp = v.dynamicPressurekPa * 0.009869232667160128;
            e.Ps = body.GetPressure(e.Alt) * 0.009869232667160128;
            e.Airspeed = e.Vs.magnitude;
            e.Gspeed = v.horizontalSrfSpeed;
            e.Status = AlStatus(v);
            e.Thr = (v == FlightGlobals.ActiveVessel) ? (double)FlightInputHandler.state.mainThrottle : 0.0;
            e.Time = Planetarium.GetUniversalTime();
            e.Sas = v.ActionGroups[KSPActionGroup.SAS];
            e.Brakes = v.ActionGroups[KSPActionGroup.Brakes];
            e.Vo = v.obt_velocity;
            Vector3d rb = body.position - v.CoMD;
            e.Gv = rb.normalized * (body.gravParameter / rb.sqrMagnitude);
            return e;
        }

        static ListValue EiDapList(EiBase e, ListValue x)
        {
            var l = new ListValue();
            l.Add(EiV(e.W)); l.Add(EiV(e.Fv)); l.Add(EiV(e.Sv)); l.Add(EiV(e.Tv)); l.Add(EiV(e.Vs)); l.Add(EiV(e.Up)); l.Add(EiV(e.North));
            l.Add(ScalarValue.Create(e.Ps)); l.Add(ScalarValue.Create(e.Dynp)); l.Add(ScalarValue.Create(e.Alt)); l.Add(ScalarValue.Create(e.Agl));
            l.Add(ScalarValue.Create(e.Airspeed)); l.Add(ScalarValue.Create(e.Gspeed)); l.Add(new StringValue(e.Status));
            l.Add(ScalarValue.Create(e.Thr)); l.Add(ScalarValue.Create(e.Time)); l.Add(new BooleanValue(e.Sas)); l.Add(new BooleanValue(e.Brakes));
            for (int i = 0; i < 5; i++) l.Add(x[i]);       // gimbal, rud0, rud1, elvlock, rwy: kOS's own parts
            return l;
        }

        ListValue EiGrdList(EiBase e, ListValue x)
        {
            var l = new ListValue();
            l.Add(ScalarValue.Create(e.Time)); l.Add(EiV(e.Fv)); l.Add(EiV(e.Tv)); l.Add(EiV(e.Sv)); l.Add(EiV(e.Vs)); l.Add(EiV(e.W)); l.Add(EiV(e.Up));
            l.Add(ScalarValue.Create(e.Ps)); l.Add(ScalarValue.Create(e.Dynp));
            l.Add(FbList(fbPilot[0], fbPilot[1], yjPilot));      // FBWPILOT, as kOS called it
            for (int i = 0; i < 4; i++) l.Add(x[i]);              // auth, ac, bk, ssl
            l.Add(x[4]);                                          // ph
            l.Add(EiV(e.Vo)); l.Add(EiV(e.Gv));
            return l;
        }

        static void EiCmp(string what, int idx, Structure k, Structure c)
        {
            double d = 0;
            if (k is kOS.Suffixed.Vector)
            {
                Vector3d a = ((kOS.Suffixed.Vector)k).ToVector3D(), b = ((kOS.Suffixed.Vector)c).ToVector3D();
                d = Math.Max(Math.Abs(a.x - b.x), Math.Max(Math.Abs(a.y - b.y), Math.Abs(a.z - b.z)));
            }
            else if (k is ScalarValue) d = Math.Abs(HoD(k) - HoD(c));
            else if (k is BooleanValue) d = ((BooleanValue)k).Value == ((BooleanValue)c).Value ? 0 : 1;
            else if (k is StringValue) d = string.Equals(k.ToString(), c.ToString(), StringComparison.OrdinalIgnoreCase) ? 0 : 1;
            if (d > eiMax) eiMax = d;
            if (d > 1e-9) { eiBad++; if (eiBad == 1) eiFirstBad = eiDapN + eiGrdN; }
            if (d > 1e-9 && eiBadLog < 60)
            {
                eiBadLog++;
                Debug.Log("[KalsEntryIn] " + what + " item " + idx + " differs by " + d + " kos=" + k + " cs=" + c);
            }
        }

        internal static string EiSum() { int tot = eiDapN + eiGrdN; return eiBad == 0 ? "[KalsEntryIn] CHECK ok: compared " + tot + " rows, 0 diffs" : "[KalsEntryIn] CHECK FAIL: " + eiBad + " item diffs in " + tot + " rows, first at row " + eiFirstBad; }

        static string EiCheck(string what, ListValue kos, ListValue cs, int n)
        {
            if (kos == null || kos.Count < n) return "error short kOS list";
            for (int i = 0; i < n; i++) EiCmp(what, i, kos[i], cs[i]);
            int tot = eiDapN + eiGrdN;
            if (tot % 200 == 0) Debug.Log(EiSum());
            return "";
        }

        void RegisterEntryIn()
        {
            AddSuffix("DAPTICKV", new OneArgsSuffix<Structure, ListValue>(x =>
                dapHost.Tick(shared.Cpu, EiDapList(EiRead(shared.Vessel), (ListValue)x))));
            AddSuffix("GRDTICKV", new OneArgsSuffix<Structure, ListValue>(x =>
                grdHost.Tick(shared.Cpu, EiGrdList(EiRead(shared.Vessel), (ListValue)x))));
            AddSuffix("DAPINCHK", new OneArgsSuffix<StringValue, Structure>(k =>
            {
                try
                {
                    var kl = (ListValue)k;
                    // the 5 kOS-only items are the kOS list's own, so only the first 18 differ by construction
                    var xl = new ListValue(); for (int i = 18; i < 23; i++) xl.Add(kl[i]);
                    eiDapN++;
                    return new StringValue(EiCheck("dap", kl, EiDapList(EiRead(shared.Vessel), xl), 18));
                }
                catch (Exception ex) { return new StringValue("error " + ex.GetType().Name + ": " + ex.Message); }
            }));
            AddSuffix("GRDINCHK", new OneArgsSuffix<StringValue, Structure>(k =>
            {
                try
                {
                    var kl = (ListValue)k;
                    var xl = new ListValue(); xl.Add(kl[10]); xl.Add(kl[11]); xl.Add(kl[12]); xl.Add(kl[13]); xl.Add(kl[14]);
                    eiGrdN++;
                    return new StringValue(EiCheck("grd", kl, EiGrdList(EiRead(shared.Vessel), xl), 17));
                }
                catch (Exception ex) { return new StringValue("error " + ex.GetType().Name + ": " + ex.Message); }
            }));
            AddSuffix("ENTRYINDIFFS", new Suffix<ListValue>(() =>
            {
                var l = new ListValue(); l.Add(ScalarValue.Create(eiDapN)); l.Add(ScalarValue.Create(eiGrdN)); l.Add(ScalarValue.Create(eiMax)); return l;
            }));
        }
    }
}
