// ORBIT TGT (ops2q's rendezvous page, lib/lib_o2rndz.ks) in the game: the relative state, the plan and the RCS burn.
//     ADDONS:KALS:RNDZNAV          the orbiter against the TARGET (FlightGlobals.fetch.VesselTarget: a vessel, or a docking port's vessel), both at one instant ->
//                                  LEXICON(ok, why, name, id (the vessel's own, kept in the save), t (UT), rng m, rr m/s, ph deg (the target ahead +), wd deg (between the planes), x y z m (us from the target, its
//                                  LVLH measured along its orbit: X ahead, Y right, Z down), vx vy vz m/s, r v (us) rt vt (the target): Vectors, body-relative)
//     ADDONS:KALS:RNDZSOLVE(lex)   the plan (Rndz.cs) on its own thread -> a handle (DONE / ERROR / MS / RESULT). In: leg, revs, off LIST(x, y, z) m, lead, rmin, trail, t3, t4, t2, j2, rj2,
//                                  pole (Vector), lh. The two states are read here. RESULT: t0, t3, t4, t2, tot, wedge, wnow, varr, minr, trail, pass, revs, ms, burns = LIST of LEXICON(nm, ut, r, v,
//                                  dv: Vectors, dvl = LIST(x, y, z) LVLH, mag), path = LIST of LIST(x, z) m: the way in to T2, the target's LVLH.
//     ADDONS:KALS:RCSBURN(lex)     arm the RCS burn (RcsBurn.cs): dv (Vector, world), tig (UT) -> "" or why not; it is flown in the fly-by-wire handler from TIG. LEXICON() = stop it.
//                                  It needs the attitude held: refused, and stopped (why DAP), without ops2q's C# DAP or with its HOLD on FREE.
//     ADDONS:KALS:RCSBCYC          LEXICON(ph 0 off / 1 waits for TIG / 2 fires, why, vgo (Vector, world), sens (Vector), t0, t1, held, u LIST, auth LIST): the state, and the
//                                  keep-alive: RB_WATCH handler ticks without it (kOS ended or crashed) = the jets are let go.
//     ADDONS:KALS:RCSBLEN(dv)      s that burn takes in the attitude now.
// THE STATES. A vessel on rails: its orbit at this UT (Principia's). A vessel in physics (measured under Principia, 0.02 s ticks): its position (CoMD) is the last
//     tick's and its velocity (obt_velocity) half a tick ahead of that: r at UT - dt, v less g dt / 2. Uncorrected that is 75 m along the track and 0.08 m/s
//     downward, 20 m of radial error a few minutes on. Both states are then coasted to the same UT.
using System;
using System.Collections.Generic;
using System.Threading;
using kOS.Safe.Encapsulation;
using kOS.Safe.Encapsulation.Suffixes;
using kOS.Safe.Utilities;
using UnityEngine;

namespace KalsCoproc
{
    [KOSNomenclature("KALSRndzSolve")]
    public class RzHandle : Structure
    {
        volatile bool done;
        RzJob job; string err = ""; Lexicon res;

        public RzHandle()
        {
            AddSuffix("DONE", new Suffix<BooleanValue>(() => done));
            AddSuffix("ERROR", new Suffix<StringValue>(() => done ? err : ""));
            AddSuffix("MS", new Suffix<ScalarValue>(() => done && job != null ? job.Ms : -1));
            AddSuffix("CANCEL", new NoArgsVoidSuffix(Cancel));
            AddSuffix("RESULT", new Suffix<Lexicon>(Result));
        }
        public void Cancel() { if (job != null) job.Cancel = true; }
        static Vec3 V3(double[] a) { return new Vec3(a[0], a[1], a[2]); }

        Lexicon Result()
        {
            if (!done || err != "" || job == null) return new Lexicon();
            if (res != null) return res;
            var k = new KLex();
            k["t0"] = job.T0; k["t3"] = job.OutT3; k["t4"] = job.OutT4; k["t2"] = job.OutT2;
            k["tot"] = job.Tot; k["wedge"] = job.Wedge; k["wnow"] = job.WedgeNow; k["varr"] = job.VArr; k["trail"] = job.Trail; k["pass"] = job.PassRng; k["minr"] = job.MinRng; k["revs"] = job.RevsOut; k["ms"] = job.Ms;
            var l = new List<object>();
            foreach (RzBurn b in job.Burns)
            {
                var o = new KLex();
                o["nm"] = b.Name; o["ut"] = b.Ut; o["r"] = V3(b.R); o["v"] = V3(b.V); o["dv"] = V3(b.Dv); o["mag"] = b.Mag;
                o["dvl"] = new List<object> { b.DvL[0], b.DvL[1], b.DvL[2] };
                l.Add(o);
            }
            k["burns"] = l;
            var pl = new List<object>();
            foreach (double[] q in job.Path) pl.Add(new List<object> { q[1], q[2] });
            k["path"] = pl;
            res = (Lexicon)PadKos.To(k);
            return res;
        }
        public void Fail(string why) { err = why; done = true; }
        public void Start(RzJob j)
        {
            job = j;
            var t = new Thread(() =>
            {
                try { if (!job.Run()) err = job.Err == "" ? "NO SOLUTION" : job.Err; }
                catch (Exception ex) { err = ex.GetType().Name + ": " + ex.Message; }
                done = true;
            });
            t.IsBackground = true;
            t.Priority = System.Threading.ThreadPriority.BelowNormal;
            t.Start();
        }
    }

    public partial class KalsAddon
    {
        const int RB_WATCH = 100;                       // handler ticks (2 s) without RCSBCYC: let go
        static readonly RcsTurn rbTn = new RcsTurn();
        static readonly RcsBurn rbC = new RcsBurn();
        static Vessel rbVes; static int rbIdle, rbScan, rbFrame; static double rbT = -1; static Vector3d rbSum;
        static RzHandle rzLast;

        partial void RegisterRndz()
        {
            AddSuffix("RNDZNAV", new Suffix<Lexicon>(() => RzNav(shared.Vessel)));
            AddSuffix("RNDZSOLVE", new OneArgsSuffix<RzHandle, Lexicon>(l => RzSolve(shared.Vessel, l)));
            AddSuffix("RCSBURN", new OneArgsSuffix<StringValue, Lexicon>(l => new StringValue(RbSet(shared.Vessel, l))));
            AddSuffix("RCSBCYC", new Suffix<Lexicon>(RbCyc));
            AddSuffix("RCSBLEN", new OneArgsSuffix<ScalarValue, kOS.Suffixed.Vector>(d => ScalarValue.Create(RbLen(shared.Vessel, new SkV(d.X, d.Y, d.Z)))));
        }

        // ---- the states
        static double[] RzA(Vector3d a) { return new[] { a.x, a.y, a.z }; }
        static Vec3 RzV(double[] a) { return new Vec3(a[0], a[1], a[2]); }

        static void RzState(Vessel v, out double[] r, out double[] vel, out double t)
        {
            double ut = Planetarium.GetUniversalTime();
            if (v.loaded && !v.packed)
            {
                double dt = Time.fixedDeltaTime;
                Vector3d p = v.CoMD - v.mainBody.position;
                double pm = p.magnitude;
                t = ut - dt; r = RzA(p);
                vel = RzA(v.obt_velocity + p * (v.mainBody.gravParameter / (pm * pm * pm) * dt * 0.5));
                return;
            }
            t = ut;
            r = RzA(v.orbit.getRelativePositionAtUT(ut).xzy); vel = RzA(v.orbit.getOrbitalVelocityAtUT(ut).xzy);
        }
        static Vessel RzTarget(Vessel v, out string why)
        {
            why = "";
            ITargetable tg = FlightGlobals.fetch != null ? FlightGlobals.fetch.VesselTarget : null;
            Vessel tv = tg != null ? tg.GetVessel() : null;
            if (v == null) why = "NO VESSEL";
            else if (tv == null || tv == v) why = "NO TARGET";
            else if (tv.mainBody != v.mainBody) why = "TARGET ORBITS " + tv.mainBody.bodyName.ToUpperInvariant();
            else if (tv.LandedOrSplashed || tv.orbit == null) why = "TARGET NOT IN ORBIT";
            return why == "" ? tv : null;
        }
        static bool RzBoth(Vessel v, double j2, double rj2, double[] pole, out double[] rc, out double[] vc, out double[] rt, out double[] vt, out double t, out string nm, out string why)
        {
            rc = vc = rt = vt = null; t = 0; nm = "";
            Vessel tv = RzTarget(v, out why);
            if (tv == null) return false;
            double a, b;
            RzState(v, out rc, out vc, out a);
            RzState(tv, out rt, out vt, out b);
            t = Planetarium.GetUniversalTime();
            var p = new PrProp { Mu = v.mainBody.gravParameter, J2 = j2, Rj2 = rj2, Pole = pole };
            if (a != t) p.Flow(a, rc, vc, t, 1);
            if (b != t) p.Flow(b, rt, vt, t, 1);
            nm = tv.vesselName;
            return true;
        }
        static double[] RzPole(Vessel v) { Vector3d u = v.mainBody.transform.up; return RzA(u); }

        static Lexicon RzNav(Vessel v)
        {
            var k = new KLex();
            k["ok"] = false; k["why"] = "";
            try
            {
                double[] rc, vc, rt, vt; double t; string nm, why;
                if (!RzBoth(v, 0, 0, RzPole(v), out rc, out vc, out rt, out vt, out t, out nm, out why)) { k["why"] = why; return (Lexicon)PadKos.To(k); }
                double[] q = RzJob.Rel(rc, vc, rt, vt, true);
                foreach (double x in q) if (double.IsNaN(x) || double.IsInfinity(x)) { k["why"] = "NO RELATIVE STATE"; return (Lexicon)PadKos.To(k); }
                k["name"] = nm; k["id"] = RzTarget(v, out why).id.ToString(); k["t"] = t; k["rng"] = q[0]; k["rr"] = q[1]; k["ph"] = q[2]; k["wd"] = q[3];
                k["x"] = q[4]; k["y"] = q[5]; k["z"] = q[6]; k["vx"] = q[7]; k["vy"] = q[8]; k["vz"] = q[9];
                k["r"] = RzV(rc); k["v"] = RzV(vc); k["rt"] = RzV(rt); k["vt"] = RzV(vt);
                k["ok"] = true;
            }
            catch (Exception ex) { k["ok"] = false; k["why"] = ex.GetType().Name + ": " + ex.Message; }
            return (Lexicon)PadKos.To(k);
        }

        static RzHandle RzSolve(Vessel v, Lexicon l)
        {
            var h = new RzHandle();
            try
            {
                var k = (KLex)PadKos.From(l, "rndz");
                double[] rc, vc, rt, vt; double t; string nm, why;
                double j2 = k.D("j2"), rj2 = k.D("rj2");
                Vec3 pl = k.V("pole");
                var pole = new[] { pl.X, pl.Y, pl.Z };
                if (!RzBoth(v, j2, rj2, pole, out rc, out vc, out rt, out vt, out t, out nm, out why)) { h.Fail(why); return h; }
                var j = new RzJob { Mu = v.mainBody.gravParameter, J2 = j2, Rj2 = rj2, Pole = pole, T0 = t, Rc = rc, Vc = vc, Rt = rt, Vt = vt, Lh = k.B("lh"),
                    Leg = k.I("leg"), Revs = k.I("revs"), Off = k.DA("off"), RMin = k.D("rmin"), T3 = k.D("t3"), T4 = k.D("t4"), T2 = k.D("t2") };
                if (k.Has("lead")) j.Lead = k.D("lead");
                if (k.Has("trail")) j.Trail = k.D("trail");
                double per = 2 * Math.PI * Math.Sqrt(Math.Pow(Math.Max(tvSma(rt, vt, j.Mu), 1), 3) / j.Mu);
                if (NbReg.Bodies != null) j.Bodies = NbReg.Bodies(t - 1200, t + Math.Min(10 * 86400.0, (j.MaxRevs + 5) * per), 600);
                if (rzLast != null) rzLast.Cancel();
                rzLast = h;
                h.Start(j);
            }
            catch (Exception ex) { h.Fail(ex.GetType().Name + ": " + ex.Message); }
            return h;
        }
        static double tvSma(double[] r, double[] v, double mu)
        {
            double rm = Math.Sqrt(r[0] * r[0] + r[1] * r[1] + r[2] * r[2]);
            return 1 / (2 / rm - (v[0] * v[0] + v[1] * v[1] + v[2] * v[2]) / mu);
        }

        // TRACK's line of sight to the target (O2dTick, los 2); FALSE = there is none (the target gone, or it is us: docked)
        static bool RzLos(Vessel v, out Vector3d d)
        {
            d = Vector3d.zero;
            ITargetable tg = FlightGlobals.fetch != null ? FlightGlobals.fetch.VesselTarget : null;
            Vessel tv = tg != null ? tg.GetVessel() : null;
            if (v == null || tv == null || tv == v) return false;
            ModuleDockingNode dn = tg as ModuleDockingNode;
            Vector3d p = tv.loaded ? (dn != null && dn.nodeTransform != null ? (Vector3d)dn.nodeTransform.position : tv.CoMD)
                : v.mainBody.position + tv.orbit.getRelativePositionAtUT(Planetarium.GetUniversalTime()).xzy;
            d = p - v.CoMD;
            return d.magnitude > 1;
        }

        // ---- the RCS burn
        static bool RbOn { get { return rbC.Phase != RcsBurn.OFF; } }
        static bool RbHeld { get { return o2dOn && o2dC.hold != "FREE"; } }   // ops2q's DAP holds an attitude: the jets do not push through the centre of mass
        static string RbSet(Vessel v, Lexicon l)
        {
            try
            {
                if (l == null || l.Count == 0) { rbC.Stop("CREW"); return ""; }
                if (v == null || v.packed) return "NOT IN PHYSICS";
                if (pxOn) return "STKP IS ON";
                if (!RbHeld) return "NO ATTITUDE HOLD";
                if (!v.ActionGroups[KSPActionGroup.RCS]) return "RCS IS OFF";
                var k = (KLex)PadKos.From(l, "rcsburn");
                Vec3 d = k.V("dv");
                rbC.Arm(new SkV(d.X, d.Y, d.Z), k.D("tig"));
                rbVes = v; rbIdle = 0; rbT = -1; rbSum = RcsDv.Sum; rbScan = 0; rbTn.Reset();
                FbHook(v);
                return "";
            }
            catch (Exception ex) { return ex.GetType().Name + ": " + ex.Message; }
        }
        static double RbLen(Vessel v, SkV d)
        {
            if (v == null || v.ReferenceTransform == null) return 0;
            SkM B; SkV w;
            PxAxes(v, out B, out w);
            return rbC.Length(B.MulT(d));
        }
        static Lexicon RbCyc()
        {
            rbIdle = 0;
            var k = new KLex();
            k["ph"] = rbC.Phase; k["why"] = rbC.Why; k["vgo"] = new Vec3(rbC.Vgo.X, rbC.Vgo.Y, rbC.Vgo.Z);
            SkV s = rbC.Dv - rbC.Vgo;
            k["sens"] = new Vec3(s.X, s.Y, s.Z); k["t0"] = rbC.T0; k["t1"] = rbC.TEnd; k["held"] = rbC.Held; k["n"] = rbC.N;
            k["u"] = new List<object> { rbC.U[0], rbC.U[1], rbC.U[2] }; k["auth"] = new List<object> { rbC.Auth[0], rbC.Auth[1], rbC.Auth[2] };
            return (Lexicon)PadKos.To(k);
        }
        // YjFbwCore, after FBWXOFF (which zeroes s.X / Y / Z): the translation command, the pilot's THC replaced (the signs as PxTick's), and the DAP's commands of
        // this tick with the counter-turn in them (RcsTurn)
        static void RbTick(FlightCtrlState s, double now)
        {
            Vessel v = yjVessel;
            if (++rbIdle > RB_WATCH) { rbC.Stop("NO KOS"); return; }
            if (v == null || v != rbVes || v.packed) { rbC.Stop("VESSEL"); return; }
            if (!v.ActionGroups[KSPActionGroup.RCS]) { rbC.Stop("RCS OFF"); return; }
            if (!RbHeld) { rbC.Stop("DAP"); return; }
            double dt = rbT < 0 || now <= rbT || now - rbT > 1 ? 0 : now - rbT;
            rbT = now;
            Vector3d d = RcsDv.Sum - rbSum;
            rbSum = RcsDv.Sum;
            SkM B; SkV w;
            PxAxes(v, out B, out w);
            bool step = Time.frameCount != rbFrame;       // ModuleRCS reads the controls once a rendered frame (its Update), not every tick
            rbFrame = Time.frameCount;
            SkV u = rbC.Tick(now, dt, PxSk(d), B, o2dC.ea, step);
            s.X = (float)FbClamp(-u.X); s.Y = (float)FbClamp(u.Y); s.Z = (float)FbClamp(-u.Z);
            if (rbC.Phase != RcsBurn.FIRE) return;
            RbScan(v, B);
            double[] c = rbTn.Step(new double[] { fbCmd[0], fbCmd[1], yjCmd }, new double[] { o2dAu.x, o2dAu.y, o2dAu.z }, new double[] { u.X, u.Y, u.Z }, step, dt);
            fbCmd[0] = FbClamp(c[0]); fbCmd[1] = FbClamp(c[1]); yjCmd = FbClamp(c[2]);
        }
        // the jets and the wheels for the counter-turn (RcsTurn, body axes star / top / fore), every 25 ticks
        static void RbScan(Vessel v, SkM B)
        {
            if (--rbScan > 0) return;
            rbScan = 25;
            Vector3d st = new Vector3d(B.C0.X, B.C0.Y, B.C0.Z), tp = new Vector3d(B.C1.X, B.C1.Y, B.C1.Z), fo = new Vector3d(B.C2.X, B.C2.Y, B.C2.Z), com = v.CoMD;
            rbTn.Jets.Clear();
            foreach (ModuleRCS r in v.FindPartModulesImplementing<ModuleRCS>())
            {
                if (r == null || !r.moduleIsEnabled || !r.rcsEnabled || r.isJustForShow || r.flameout || r.thrusterTransforms == null || (r.part.ShieldedFromAirstream && !r.shieldedCanThrust)) continue;
                foreach (Transform x in r.thrusterTransforms)
                {
                    if (x == null || !x.gameObject.activeInHierarchy) continue;
                    Vector3d d = -(Vector3d)(r.useZaxis ? x.forward : x.up), a = (Vector3d)x.position - com;
                    rbTn.Jets.Add(new RcsTurn.Jet
                    {
                        Arm = new SkV(Vector3d.Dot(a, st), Vector3d.Dot(a, tp), Vector3d.Dot(a, fo)), Push = new SkV(Vector3d.Dot(d, st), Vector3d.Dot(d, tp), Vector3d.Dot(d, fo)),
                        Pw = r.thrusterPower * r.thrustPercentage * 0.01, Eps = r.EPSILON,
                        X = r.enableX, Y = r.enableY, Z = r.enableZ, P = r.enablePitch, R = r.enableRoll, W = r.enableYaw
                    });
                }
            }
            Vector3d w = O2dAuthNoRcs(v, false);
            rbTn.Set(new double[] { w.x, w.y, w.z }, new double[] { v.MOI.x, v.MOI.y, v.MOI.z });
        }
    }
}
