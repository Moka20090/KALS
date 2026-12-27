// The OPS 1 -> OPS 6 hand-off's gap (kOS loading ops6q: no kOS code
// runs) flown by C# in the fly-by-wire handler (KalsAddon.YawJet.cs YjFbw, every physics tick): lib_ascent_css's Law A
// (ascCssTickA, stage 2) on the hand-off attitude, the CSS axes from the stick, each axis's hold caught once the stick is
// back in the detent (ascCssCapOk's rule). Deviations from ascCssTickA: the holds are inertial (stage 2's horizon frame
// turns ~0.06 deg/s, nothing in a gap of seconds), no guidance rate fed forward (the hand-off target is fixed), no
// keyboard mode (the stick's readback is used as it comes).
//     ADDONS:KALS:HOHOLD(LIST(fly, tgt Direction, cssP, cssR, LIST(i0, i1, i2), LIST(the parameters, HoP's order),
//         kOS's error vector (ascCssErr), kOS's ANGULARVEL x 57.2958, log)) -> "" or "error ...". fly FALSE = the SHADOW:
//         computed and logged only (kOS's steering lock flies the gap; no stick is read, so a CSS axis
//         catches its hold at once).
//     ADDONS:KALS:HOHOLDOFF -> TRUE: the hold released (lib_grdap grdStart; FBW3, FBWOFF and YAWJETAXES(FALSE) release it
//         too; so does HoP.TMAX s), its log closed.
//     (T1162) ADDONS:KALS:HOHOLDTGT(tgt Direction) -> TRUE: a flying hold's target replaced and its TMAX clock started again
//         (kOS is alive); FALSE: no hold flies (released, timed out, the shadow): kOS arms it again or flies its steering.
//         ops1q's POST-MECO HOLD (MECO, ET SEP, the clearing translation, HOPREP / OMS2PLAN, its end into ops2q / OPS 6):
//         HOHOLD with both CSS axes FALSE (the stick is never read: AUTO alone, in this handler after AFBW, so a live stick
//         cannot replace it), its target refreshed each kOS pass; kOS's cooked steering stays locked under it, the fallback
//         0.5 s after the hold lets go. An optional 10th item of HOHOLD's list names the hold (KSP.log, the log's #arm line);
//         an optional 11th caps the roll rate (deg/s, about the nose) on its own, pitch and yaw then capped at WAUTO apart
//         (the orbiter after the ET sep rolls on 9-21 deg/s2 of RCS but pitches / yaws on 1.4-2.6: T1139's roll to heads up
//         flew at 20-37 deg/s on kOS's steering). Without HOHOLDTGT calls and the 11th item a hold is as before.
// T1303 THE ORBITER DAP (the owner K453: the rotation to entry attitude is flown by the orbiter's DAP, not the stack's):
//     ADDONS:KALS:HOHOLDMODE(LIST(orbiterAlone, entryLawOk, p0 .. p20 = HoG's order)) -> 0 no hold flying, 1 attitude-error
//         law, 2 the ENTRY LAW. orbiterAlone (after the ET sep of a hand-off to OPS 6): the authority is the orbiter's own
//         (FBWAUTHX's RCS group's read swapped for lib_grdap's measured jets, GRD_RCS_A: grdJets). entryLawOk (the hand-off's
//         hold, AUTO axes only): once the attitude is captured (alpha, the lift roll, sideslip within CAP_A of the target's, the
//         body rate under CAP_W) the hold flies lib_grdap's own law (grdTickK, AUTO: alpha and the lift about the velocity,
//         sideslip 0, the path's rotation, its yaw floor and the aileron's yaw-jet share) from the target Direction's alpha and
//         lift, on the SAME integrators: no step at the capture, and none at the OPS 6 boot (grdStart seeds from HOHOLDI).
//         Released again when alpha or the lift is REL_A off. The attitude-error law above flies every large rotation
//         (the entry law's alpha gain 1 / 7 deg/s cap overshoot a step of more than ~4 deg on the RCS's 1.4-2.6 deg/s2).
// T1307 THE ORBIT DAP (the owner K458, "Yes" to T1303's side finding: an ATO / AOA hand-off to ops2q goes through the same hold, with
//     O2Dap as the next DAP): ADDONS:KALS:HOHOLDO2(LIST(on, db, rate, k, tau)) -> TRUE while the hold flies the ORBIT DAP's own law
//     (O2Dap.cs, the one ops2q's DAP flies: AUTO, HOLD INRTL, the phase plane with the page's DB, the rate back k, the rate loop's tau,
//     the jets' command capped at ACC, no integral) on the target Direction, from the arm (MECO) on. It is the SAME O2Dap instance
//     ops2q's O2DAPSET then takes over (o2dC: same frame, same frame-rate filter), so ops2q's "DAP ON" changes nothing. AUTO only
//     (no stick is read: T1162's guarantee), the authority the DAP's own (FbAuth, as O2dTick), the rails quiet as O2dTick's. The
//     attitude-error law / the entry law (T1303) are not flown while it is on. A hold re-armed (HoArm) is off until kOS sets it again.
//     hohold_<ut>.csv's mode column 3 and a '#mode ORBIT DAP' line.
// Frames as kOS's (ildump kOS.dll): FACING = ReferenceTransform.rotation * Euler(-90, 0, 0), its FORE / TOP / STAR =
// rotation * forward / up / right; ANGULARVEL = FACING * (w.x, -w.z, w.y) of Vessel.angularVelocity.
using System;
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
        // the parameters, in the order kOS passes them (lib_ascent_css's ASC_CSS_* but TMAX, the hold's time limit)
        enum HoP { QMAX, YMAX, RMAX, T, KA, WAUTO, AMIN, AUTH_K, WARP_KT, TI, IMAX, RHC, DB, EXP, CAP_W, CAP_T, AUTH_N, TMAX, N }

        static bool hoOn, hoFly, hoCssP, hoCssR, hoHpOn, hoHrOn;
        static readonly double[] hoPar = new double[(int)HoP.N];
        static readonly double[] hoI = new double[3], hoAuth = new double[3];
        static Quaternion hoTgt, hoHp, hoHr;
        static double hoT, hoT0, hoHpT = -1, hoHrT = -1;
        static double hoTr;                         // T1162: the TMAX clock's start (the arm, or kOS's last HOHOLDTGT)
        static double hoIT = -1E9;                  // T1303: the last tick this hold COMMANDED the axes (hoI is the trim it built)
        static double hoWr;                         // T1162: the roll rate's own cap (deg/s; 0 = |om| capped at WAUTO)
        // T1303: the entry law's parameters (kOS's ASC_ORB_*, copies of lib_grdap's GRD_*; sync_check compares them), in HOHOLDMODE's order
        enum HoG { KA, KPHI, KB, QLIM, PLIM, T_P, T_R, T_Y, A_MIN, YJA, YJR, WARP_KT, WARP_KY, PATH_TAU, RCS_P, RCS_R, RCS_Y, RCS_ON, CAP_A, CAP_W, REL_A, N }
        static readonly double[] hoG = new double[(int)HoG.N];
        static bool hoGset, hoOrb, hoGrdOk, hoGrdOn, hoVhPOn;
        static Vector3d hoVhP, hoPath;
        static int hoN;
        static string hoWhy = "", hoLog, hoName = "HAND-OFF";
        static readonly StringBuilder hoBuf = new StringBuilder();
        static int hoBufN;
        static Vector3d hoErrK, hoWK;
        // T1307: the ORBIT DAP's law flown by the hold (O2Dap.cs through o2dC, the instance ops2q's DAP continues)
        static bool hoO2, hoO2Init, hoO2Ref;
        static double hoO2Db = 0.5, hoO2Rate = 10, hoO2K = O2Dap.K, hoO2Tau = O2Dap.TAU, hoO2T = -1;
        static int hoO2N;
        static Quaternion hoO2Tgt;

        partial void RegisterHoHold()
        {
            AddSuffix("HOHOLD", new OneArgsSuffix<StringValue, ListValue>(l => new StringValue(HoArm(shared.Vessel, l))));
            AddSuffix("HOHOLDOFF", new Suffix<BooleanValue>(() => { HoOff("HOHOLDOFF"); return new BooleanValue(true); }));
            AddSuffix("HOHOLDTGT", new OneArgsSuffix<BooleanValue, kOS.Suffixed.Direction>(d =>
                new BooleanValue(HoRetarget(d.Rotation, Planetarium.GetUniversalTime()))));
            AddSuffix("HOHOLDI", new Suffix<ListValue>(() => HoIntegrals(Planetarium.GetUniversalTime())));
            AddSuffix("HOHOLDMODE", new OneArgsSuffix<ScalarValue, ListValue>(l => HoSetMode(l)));
            AddSuffix("HOHOLDO2", new OneArgsSuffix<BooleanValue, ListValue>(l => HoSetO2(l)));
        }

        // T1162 HOHOLDTGT: a flying hold's new target, its TMAX clock from now; FALSE when no hold flies
        static bool HoRetarget(Quaternion q, double now)
        {
            if (!hoOn || !hoFly) return false;
            hoTgt = q;
            hoTr = now;
            return true;
        }

        // T1303 HOHOLDI: the integrators (pitch, roll, yaw; the control's +-1) the hold built while it commanded the axes, for the
        // DAP that takes over (lib_grdap grdStart seeds its own): zeros when it commanded nothing in the last 30 s
        static ListValue HoIntegrals(double now)
        {
            double d = now - hoIT;
            bool ok = d >= 0 && d < 30;
            return ok ? FbList(hoI[0], hoI[1], hoI[2]) : FbList(0, 0, 0);
        }

        // T1303 HOHOLDMODE: the two flags (and the entry law's parameters when the list has them); the mode flying now
        static ScalarValue HoSetMode(ListValue l)
        {
            try
            {
                hoOrb = ((BooleanValue)l[0]).Value;
                hoGrdOk = ((BooleanValue)l[1]).Value;
                if (l.Count >= 2 + (int)HoG.N)
                {
                    for (int k = 0; k < (int)HoG.N; k++) hoG[k] = HoD(l[2 + k]);
                    hoGset = true;
                }
                return ScalarValue.Create(!hoOn || !hoFly ? 0 : hoGrdOn ? 2 : 1);
            }
            catch (Exception) { return ScalarValue.Create(0); }
        }

        // T1307 HOHOLDO2: the hold flies the ORBIT DAP's law (on) with these gains; TRUE while it does
        static BooleanValue HoSetO2(ListValue l)
        {
            try
            {
                bool on = ((BooleanValue)l[0]).Value;
                if (on && l.Count >= 5)
                {
                    double db = HoD(l[1]), rate = HoD(l[2]), k = HoD(l[3]), tau = HoD(l[4]);
                    if (db >= 0.01 && db <= 10 && rate >= 0.05 && rate <= 20 && k >= 0.02 && k <= 3 && tau >= 0.3 && tau <= 10)
                    { hoO2Db = db; hoO2Rate = rate; hoO2K = k; hoO2Tau = tau; }
                    else on = false;
                }
                if (!on) hoO2Init = false;
                hoO2 = on;
                return new BooleanValue(hoOn && hoFly && hoO2);
            }
            catch (Exception) { return new BooleanValue(false); }
        }

        static double HoCl(double x, double m) { return Math.Max(-m, Math.Min(m, x)); }

        // the hold's time limit: HoP.TMAX s since the arm or kOS's last HOHOLDTGT
        static bool HoTimedOut(double now) { return now - hoTr > hoPar[(int)HoP.TMAX]; }

        static double HoD(Structure s) { return ((ScalarValue)s).GetDoubleValue(); }

        static string HoArm(Vessel v, ListValue l)
        {
            try
            {
                if (v == null) return "error no vessel";
                if (hoOn) HoOff("re-armed");
                try { O2dOff("HAND-OFF HOLD ON"); } catch (Exception) { }   // As AsdArm
                try { PxOff("hand-off hold on"); rbC.Stop("HAND-OFF HOLD"); } catch (Exception) { }
                var pl = (ListValue)l[5];
                if (pl.Count < (int)HoP.N) return "error " + pl.Count + " parameters, want " + (int)HoP.N;
                for (int k = 0; k < (int)HoP.N; k++) hoPar[k] = HoD(pl[k]);
                hoFly = ((BooleanValue)l[0]).Value;
                hoTgt = ((kOS.Suffixed.Direction)l[1]).Rotation;
                hoCssP = ((BooleanValue)l[2]).Value;
                hoCssR = ((BooleanValue)l[3]).Value;
                var il = (ListValue)l[4];
                for (int k = 0; k < 3; k++) { hoI[k] = Math.Max(-hoPar[(int)HoP.IMAX], Math.Min(hoPar[(int)HoP.IMAX], HoD(il[k]))); hoAuth[k] = 0; }
                hoErrK = ((kOS.Suffixed.Vector)l[6]).ToVector3D();
                hoWK = ((kOS.Suffixed.Vector)l[7]).ToVector3D();
                bool log = ((BooleanValue)l[8]).Value;
                hoHpOn = false; hoHrOn = false; hoHpT = -1; hoHrT = -1;
                hoName = l.Count > 9 ? l[9].ToString() : "HAND-OFF";
                hoWr = l.Count > 10 ? HoD(l[10]) : 0;
                hoN = 0; hoT = Planetarium.GetUniversalTime(); hoT0 = hoT; hoTr = hoT; hoWhy = "";
                hoOrb = false; hoGrdOk = false; hoGrdOn = false; hoVhPOn = false; hoPath = Vector3d.zero;   // T1303: kOS sets the modes again after the arm
                hoO2 = false; hoO2Init = false; hoO2Ref = false; hoO2T = -1; hoO2N = 0;   // T1307: and the ORBIT DAP's law
                hoBuf.Length = 0; hoBufN = 0; hoLog = null;
                if (log)
                {
                    string dir = Path.Combine(KSPUtil.ApplicationRootPath, "Ships/Script/logs");
                    Directory.CreateDirectory(dir);
                    hoLog = Path.Combine(dir, "hohold_" + Math.Round(hoT).ToString("F0", CultureInfo.InvariantCulture) + ".csv");
                    File.WriteAllText(hoLog, "t,fly,css_p,css_r,hp_on,hr_on,e_p,e_r,e_y,q,p,r,qc,pc,rc,u_p,u_r,u_y,act_p,act_r,act_y,"
                        + "stk_p,stk_r,stk_y,auth_p,auth_r,auth_y,i_p,i_r,i_y,mode\n");
                }
                // the handler on (YjSet's way); no axis is commanded until the first tick, and none at all in the shadow
                if (yjVessel != null && yjVessel != v) yjVessel.OnFlyByWire -= YjFbw;
                v.OnFlyByWire -= YjFbw;
                v.OnFlyByWire += YjFbw;
                yjVessel = v;
                hoOn = true;
                Debug.Log("[KalsCoproc] hand-off hold (" + hoName + ") " + (hoFly ? "FLYING" : "SHADOW") + ": CSS pitch " + hoCssP + ", roll/yaw " + hoCssR);
                return "";
            }
            catch (Exception ex) { hoOn = false; return "error " + ex.GetType().Name + ": " + ex.Message; }
        }

        static void HoOff(string why)
        {
            if (!hoOn) return;
            hoOn = false;
            hoGrdOn = false;
            if (hoO2) Debug.Log("[KalsCoproc] hand-off hold: the ORBIT DAP law flew " + hoO2N + " ticks (" + why + ")");   // T1307
            hoO2 = false; hoO2Init = false;
            hoWhy = why;
            HoFlush();
            Debug.Log("[KalsCoproc] hand-off hold off (" + why + ") after " + hoN + " ticks, " + (hoT - hoT0).ToString("F2") + " s");
        }

        static void HoFlush()
        {
            if (hoLog == null || hoBuf.Length == 0) return;
            try { File.AppendAllText(hoLog, hoBuf.ToString()); } catch (Exception) { }
            hoBuf.Length = 0; hoBufN = 0;
        }

        // ascCssErr: the rotation from the frame to d (rad: the sine along the axis; the VCRS / ANGULARVEL sense)
        static Vector3d HoErr(Vector3d fv, Vector3d tv, Vector3d sv, Quaternion d)
        {
            Vector3d df = d * Vector3.forward, dt = d * Vector3.up, ds = d * Vector3.right;
            return (Vector3d.Cross(fv, df) + Vector3d.Cross(tv, dt) + Vector3d.Cross(sv, ds)) * 0.5;
        }

        // the commanded rate's cap (deg/s): |om| at w (as before T1162) or, with a roll cap wr > 0, the roll (along the nose fv)
        // at wr and the pitch / yaw part at w
        static Vector3d HoCap(Vector3d om, Vector3d fv, double w, double wr)
        {
            if (wr <= 0) return om.magnitude > w ? om * (w / om.magnitude) : om;
            double orl = Vector3d.Dot(om, fv);
            Vector3d opy = om - fv * orl;
            if (opy.magnitude > w) opy = opy * (w / opy.magnitude);
            return opy + fv * Math.Max(-wr, Math.Min(wr, orl));
        }

        static double HoShape(double g, double mx)   // ascCssShape
        {
            double x = Math.Abs(g) * hoPar[(int)HoP.RHC] - hoPar[(int)HoP.DB];
            if (x <= 0) return 0;
            double s = mx * Math.Pow(Math.Min(1, x / (hoPar[(int)HoP.RHC] - hoPar[(int)HoP.DB])), hoPar[(int)HoP.EXP]);
            return g < 0 ? -s : s;
        }

        static double HoPI(int i, double er, double kc, double dt)   // ascCssPI
        {
            double uu = er * kc + hoI[i];
            if (!(Math.Abs(uu) >= 1 && uu * er > 0))
                hoI[i] = Math.Max(-hoPar[(int)HoP.IMAX], Math.Min(hoPar[(int)HoP.IMAX], hoI[i] + er * kc * dt / hoPar[(int)HoP.TI]));
            return Math.Max(-1, Math.Min(1, er * kc + hoI[i]));
        }

        static string HoF(double x) { return x.ToString("0.####", CultureInfo.InvariantCulture); }

        // T1307: the ORBIT DAP's law on the hold's target: O2Dap.Tick as O2dTick calls it (AUTO, no stick, the DAP's own authority),
        // through the instance ops2q's O2DAPSET continues. The reference is the hold's target Direction, set again when kOS moves it.
        static Vector3d HoO2Tick(Vessel v, Quaternion F, Vector3d fv, Vector3d tv, Vector3d sv, Vector3 wl, double now)
        {
            bool quietNow = RlDapQuiet();
            if (quietNow || YjQuiet > 0)
            {
                if (!quietNow) YjQuiet--;
                hoO2T = -1; o2dC.u = Vector3d.zero;
                return Vector3d.zero;
            }
            if (!hoO2Init)
            {
                o2dC.mode = "AUTO"; o2dC.hold = "INRTL"; o2dC.act = "HOLD"; o2dC.tk = false; o2dC.wt = Vector3d.zero;
                o2dC.ki = 0; o2dC.ui = Vector3d.zero; o2dC.msg = ""; o2dC.SwLost = false;
                if (o2dC.rf != "INRTL") { o2dC.rf = "INRTL"; o2dC.bp = null; o2dC.wf = Vector3d.zero; }
                hoO2Init = true; hoO2Ref = false; hoO2T = -1; hoO2N = 0;
                if (hoLog != null) hoBuf.Append("#mode ORBIT DAP,").Append(HoF(now)).Append(',').Append(HoF(hoO2Db)).Append(',').Append(HoF(hoO2Rate)).Append('\n');
            }
            o2dC.db = hoO2Db; o2dC.rate = hoO2Rate; o2dC.kGain = hoO2K; o2dC.tauGain = hoO2Tau;
            Vector3d[] g = O2dGeo(v);
            if (!hoO2Ref || Quaternion.Angle(hoTgt, hoO2Tgt) > 0.01f)
            {
                o2dC.RefSet((Vector3d)(hoTgt * Vector3.forward), (Vector3d)(hoTgt * Vector3.up), g);
                hoO2Tgt = hoTgt; hoO2Ref = true;
            }
            double d2 = hoO2T < 0 || now - hoO2T > 2 || now < hoO2T ? 0 : now - hoO2T;   // kOS's: 0 after a gap
            hoO2T = now;
            hoO2N++;
            Vector3d wRad = (Vector3d)(F * new Vector3(wl.x, -wl.z, wl.y));
            Vector3d au = new Vector3d(hoAuth[0], hoAuth[1], hoAuth[2]);
            return o2dC.Tick(g, sv, tv, fv, wRad, au, d2, Vector3d.zero, Vector3d.zero);
        }

        // one physics tick (YjFbw, before the axes are applied): ascCssTickA
        static void HoTick(FlightCtrlState s, double now)
        {
            Vessel v = yjVessel;
            if (v == null) { HoOff("no vessel"); return; }
            if (HoTimedOut(now)) { HoOff("timeout " + HoF(hoPar[(int)HoP.TMAX]) + " s"); return; }
            double dt = Math.Max(now - hoT, 0.001);
            hoT = now;
            hoN++;
            Quaternion F = v.ReferenceTransform.rotation * Quaternion.Euler(-90, 0, 0);
            Vector3d fv = F * Vector3.forward, tv = F * Vector3.up, sv = F * Vector3.right, kp = -sv;   // kp: the nose-up axis
            Vector3 wl = v.angularVelocity;
            Vector3d w = (Vector3d)(F * new Vector3(wl.x, -wl.z, wl.y)) * 57.2958;    // kOS's ANGULARVEL, deg/s
            // the velocity's direction and its rotation (lib_grdap's path term), every tick so it is warm at the capture
            Vector3d vs = v.srf_velocity;
            Vector3d vh = vs.magnitude > 1 ? vs.normalized : fv;
            if (hoVhPOn && hoGset)
            {
                Vector3d pr = Vector3d.Cross(hoVhP, vh) * (57.2958 / dt);
                if (pr.magnitude < 30) hoPath += (pr - hoPath) * Math.Min(1, dt / Math.Max(0.01, hoG[(int)HoG.PATH_TAU]));
            }
            hoVhP = vh; hoVhPOn = true;
            if (hoN == 1 || hoN % Math.Max(1, (int)hoPar[(int)HoP.AUTH_N]) == 0)
            {
                if (hoOrb && hoGset)
                {   // T1303: the orbiter alone: the RCS group's read swapped for the jets' measured response (lib_grdap grdJets)
                    double[] g = FbAuthG(v);
                    for (int k = 0; k < 3; k++)
                    {
                        double rcs = g[6 + k], rs = hoG[(int)HoG.RCS_P + k];
                        hoAuth[k] = rs > 0 && rcs >= hoG[(int)HoG.RCS_ON] ? (g[k] - rcs) + rs : g[k];
                    }
                }
                else
                {
                    ListValue a = FbAuth(v);
                    for (int k = 0; k < 3; k++) hoAuth[k] = HoD(a[k]);
                }
            }
            // T1303: the entry law's capture (alpha, the lift roll and sideslip within CAP_A of the target's, the body rate under CAP_W)
            double aoa = 0, beta = 0, acT = 0, epsT = 0;
            bool entOk = hoOrb && hoGrdOk && hoGset && hoFly && !hoCssP && !hoCssR;
            if (entOk)
            {
                Vector3d tF = hoTgt * Vector3.forward, tT = hoTgt * Vector3.up, tS = hoTgt * Vector3.right;
                aoa = Math.Atan2(-Vector3d.Dot(vh, tv), Vector3d.Dot(vh, fv)) * 57.2958;
                beta = Math.Asin(HoCl(Vector3d.Dot(vh, sv), 1)) * 57.2958;
                acT = Math.Atan2(-Vector3d.Dot(vh, tT), Vector3d.Dot(vh, tF)) * 57.2958;
                double betaT = Math.Asin(HoCl(Vector3d.Dot(vh, tS), 1)) * 57.2958;
                Vector3d topP = tv - vh * Vector3d.Dot(tv, vh), topT = tT - vh * Vector3d.Dot(tT, vh);
                if (topP.magnitude > 0.01 && topT.magnitude > 0.01)
                    epsT = Math.Atan2(Vector3d.Dot(vh, Vector3d.Cross(topP, topT)), Vector3d.Dot(topP, topT)) * 57.2958;
                double da = Math.Abs(aoa - acT), ae = Math.Abs(epsT);
                if (!hoGrdOn)
                {
                    if (da < hoG[(int)HoG.CAP_A] && ae < hoG[(int)HoG.CAP_A] && Math.Abs(beta) < hoG[(int)HoG.CAP_A]
                        && Math.Abs(betaT) < hoG[(int)HoG.CAP_A] && w.magnitude < hoG[(int)HoG.CAP_W])
                    {
                        hoGrdOn = true;
                        if (hoLog != null) hoBuf.Append("#mode ENTRY LAW,").Append(HoF(now)).Append(',').Append(HoF(da)).Append(',').Append(HoF(ae)).Append(',').Append(HoF(beta)).Append('\n');
                    }
                }
                else if (da > hoG[(int)HoG.REL_A] || ae > hoG[(int)HoG.REL_A])
                {
                    hoGrdOn = false;
                    if (hoLog != null) hoBuf.Append("#mode ATTITUDE,").Append(HoF(now)).Append(',').Append(HoF(da)).Append(',').Append(HoF(ae)).Append('\n');
                }
            }
            else hoGrdOn = false;
            // the stick: last tick's readback (FbPitchRoll / YjFbw), only while this hold commands the axes
            double gp = hoFly ? fbPilot[0] : 0, gr = hoFly ? fbPilot[1] : 0, gy = hoFly ? yjPilot : 0;
            double sq = 0, sr = 0, sy = 0;
            if (hoCssP)
            {
                sq = HoShape(gp, hoPar[(int)HoP.QMAX]);
                if (sq != 0) { hoHpOn = false; hoHpT = -1; }
                else if (!hoHpOn)
                {
                    if (hoHpT < 0) hoHpT = now;
                    if (Math.Abs(Vector3d.Dot(w, sv)) < hoPar[(int)HoP.CAP_W] || now - hoHpT > hoPar[(int)HoP.CAP_T]) { hoHpOn = true; hoHp = F; }
                }
            }
            if (hoCssR)
            {
                sr = HoShape(gr, hoPar[(int)HoP.RMAX]);
                sy = HoShape(gy, hoPar[(int)HoP.YMAX]);
                if (sr != 0 || sy != 0) { hoHrOn = false; hoHrT = -1; }
                else if (!hoHrOn)
                {
                    if (hoHrT < 0) hoHrT = now;
                    if (Math.Max(Math.Abs(Vector3d.Dot(w, fv)), Math.Abs(Vector3d.Dot(w, tv))) < hoPar[(int)HoP.CAP_W]
                        || now - hoHrT > hoPar[(int)HoP.CAP_T]) { hoHrOn = true; hoHr = F; }
                }
            }
            Vector3d eA = HoErr(fv, tv, sv, hoTgt), eP = eA, eR = eA;
            if (hoCssP && hoHpOn) eP = HoErr(fv, tv, sv, hoHp);
            if (hoCssR && hoHrOn) eR = HoErr(fv, tv, sv, hoHr);
            double kcw = Math.Min(1, hoPar[(int)HoP.WARP_KT] * hoPar[(int)HoP.T] / dt);
            Vector3d om = (kp * Vector3d.Dot(eP, kp) + fv * Vector3d.Dot(eR, fv) + tv * Vector3d.Dot(eR, tv)) * (57.2958 * hoPar[(int)HoP.KA] * kcw);
            om = HoCap(om, fv, hoPar[(int)HoP.WAUTO], hoWr);
            double qc = Vector3d.Dot(om, kp), pc = Vector3d.Dot(om, fv), rc = Vector3d.Dot(om, tv);   // pc + = LEFT
            if (hoCssP && sq != 0) qc = sq;
            if (hoCssP && sq == 0 && !hoHpOn) qc = 0;                       // damped before the catch
            if (hoCssR && sr == 0 && sy == 0 && !hoHrOn) { pc = 0; rc = 0; }
            if (hoCssR && (sr != 0 || sy != 0)) { pc = -sr; rc = sy; }
            double wq = Vector3d.Dot(w, kp), wp = Vector3d.Dot(w, fv), wr = Vector3d.Dot(w, tv);
            double T = hoPar[(int)HoP.T], K = hoPar[(int)HoP.AUTH_K], AM = hoPar[(int)HoP.AMIN];
            double cP, cR, cY;
            bool o2m = hoO2 && hoFly && !hoCssP && !hoCssR;     // T1307: the ORBIT DAP's law (a hand-off to ops2q)
            if (o2m)
            {
                Vector3d uo = HoO2Tick(v, F, fv, tv, sv, wl, now);
                cP = uo.x; cR = uo.y; cY = uo.z;
                qc = 0; pc = 0; rc = 0;                         // (the log's rate commands: this law has none of Law A's)
            }
            else if (hoGrdOn)
            {   // T1303: lib_grdap's grdTickK, AUTO axes (alpha and the lift about the velocity, sideslip 0, the path's rotation)
                double kcg = Math.Min(1, hoG[(int)HoG.WARP_KT] * hoG[(int)HoG.T_P] / dt);
                double kcy = Math.Min(1, hoG[(int)HoG.WARP_KY] * hoG[(int)HoG.T_P] / dt);
                double qa = HoCl(hoG[(int)HoG.KA] * kcg * (acT - aoa), hoG[(int)HoG.QLIM]);
                double rv = HoCl(hoG[(int)HoG.KPHI] * kcg * epsT, hoG[(int)HoG.PLIM]);
                Vector3d omg = kp * qa + vh * rv + tv * (hoG[(int)HoG.KB] * kcg * beta) + hoPath;
                qc = Vector3d.Dot(omg, kp); pc = Vector3d.Dot(omg, fv); rc = Vector3d.Dot(omg, tv);
                double amg = hoG[(int)HoG.A_MIN];
                cP = HoPI(0, (qc - wq) / (hoG[(int)HoG.T_P] * Math.Max(hoAuth[0] * K, amg)), kcg, dt);
                cR = HoPI(1, -(pc - wp) / (hoG[(int)HoG.T_R] * Math.Max(hoAuth[1] * K, amg)), kcg, dt);
                double auY = Math.Max(Math.Max(hoAuth[2] * K, amg), hoG[(int)HoG.YJA]);
                cY = HoPI(2, (rc - wr) / (hoG[(int)HoG.T_Y] * auY), kcy, dt);
                cR = HoCl(cR + hoG[(int)HoG.YJR] * cY, 1);   // the aileron takes out the yaw jets' roll
            }
            else
            {
                cP = HoPI(0, (qc - wq) / (T * Math.Max(hoAuth[0] * K, AM)), kcw, dt);
                cR = HoPI(1, -(pc - wp) / (T * Math.Max(hoAuth[1] * K, AM)), kcw, dt);   // ctrl + = RIGHT
                cY = HoPI(2, (rc - wr) / (T * Math.Max(hoAuth[2] * K, AM)), kcw, dt);
            }
            if (hoFly)
            {
                fbCmd[0] = FbClamp(cP); fbCmd[1] = FbClamp(cR); fbT[0] = now; fbT[1] = now;
                yjCmd = FbClamp(cY); yjT = now;
                hoIT = now;
            }
            if (hoLog != null && hoN % 2 == 1)
            {
                if (hoN == 1)
                    hoBuf.Append("#arm ").Append(hoName).Append(",kOS err ").Append(HoF(hoErrK.x)).Append(' ').Append(HoF(hoErrK.y)).Append(' ').Append(HoF(hoErrK.z))
                        .Append(" C# ").Append(HoF(eA.x)).Append(' ').Append(HoF(eA.y)).Append(' ').Append(HoF(eA.z))
                        .Append(",kOS w ").Append(HoF(hoWK.x)).Append(' ').Append(HoF(hoWK.y)).Append(' ').Append(HoF(hoWK.z))
                        .Append(" C# ").Append(HoF(w.x)).Append(' ').Append(HoF(w.y)).Append(' ').Append(HoF(w.z)).Append('\n');
                hoBuf.Append(HoF(now)).Append(',').Append(hoFly ? 1 : 0).Append(',').Append(hoCssP ? 1 : 0).Append(',').Append(hoCssR ? 1 : 0)
                    .Append(',').Append(hoHpOn ? 1 : 0).Append(',').Append(hoHrOn ? 1 : 0)
                    .Append(',').Append(HoF(Vector3d.Dot(eP, kp) * 57.2958)).Append(',').Append(HoF(Vector3d.Dot(eR, fv) * 57.2958))
                    .Append(',').Append(HoF(Vector3d.Dot(eR, tv) * 57.2958))
                    .Append(',').Append(HoF(wq)).Append(',').Append(HoF(wp)).Append(',').Append(HoF(wr))
                    .Append(',').Append(HoF(qc)).Append(',').Append(HoF(pc)).Append(',').Append(HoF(rc))
                    .Append(',').Append(HoF(cP)).Append(',').Append(HoF(cR)).Append(',').Append(HoF(cY))
                    .Append(',').Append(HoF(s.pitch)).Append(',').Append(HoF(s.roll)).Append(',').Append(HoF(s.yaw))
                    .Append(',').Append(HoF(gp)).Append(',').Append(HoF(gr)).Append(',').Append(HoF(gy))
                    .Append(',').Append(HoF(hoAuth[0])).Append(',').Append(HoF(hoAuth[1])).Append(',').Append(HoF(hoAuth[2]))
                    .Append(',').Append(HoF(hoI[0])).Append(',').Append(HoF(hoI[1])).Append(',').Append(HoF(hoI[2])).Append(',').Append(o2m ? 3 : hoGrdOn ? 2 : 1).Append('\n');
                if (++hoBufN >= 25) HoFlush();
            }
        }
    }
}
