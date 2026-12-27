// THE RCS BURN's core (plain C#: the offline test runs this same source; KalsAddon.Rndz.cs feeds it from the game and writes the command into the flight
// control state). MNVR EXEC with OMS = RCS: a small burn (the rendezvous's TI, corrections and braking) flown with the translation jets in all three
// body axes at once, in the attitude the DAP holds, as the real crew nulls the VGOs with the THC.
//     VGO (world axes, fixed in inertial space) = the burn's dV less the jets' own summed velocity change (RcsDv.cs: gravity is not in it). Each tick and axis:
//     the speed still to give over TAU at the learned authority, at most LIM of the stick (the rest is the counter-turn's, RcsTurn below), and nothing while
//     the attitude error is over ATTMAX (until it is back under ATTBACK).
//     A command under FLOOR gives no thrust in this pack (StationKeep.cs measured it): it is dithered, FLOOR for one frame whenever the sum of the small
//     commands reaches it. The end: |VGO| under DONE; or no progress for STALL s (the jets empty / off); or the time guard.
using System;
using System.Collections.Generic;

namespace KalsCoproc
{
    public sealed class RcsBurn
    {
        public const int OFF = 0, WAIT = 1, FIRE = 2;
        public double Tau = 0.8, Floor = 0.10, Done = 0.008, AttMax = 6, AttBack = 2, Stall = 12, TMax = 240;
        public double[] Lim = { 0.8, 0.9, 1.0 };                 // star, top, fore
        public double[] Auth = { 0.24, 0.28, 0.15 };             // m/s2 at full stick (star, top, fore): a first guess, learned in the burn and kept
        public int Phase;
        public string Why = "";                                  // the end: CUT (VGO nulled) CREW STALL TIME ...
        public bool Held;                                        // waits for the attitude
        public SkV Vgo, Dv;                                      // world
        public double[] U = new double[3];                       // the delivered command
        public double T0, Tig, TEnd;
        public int N;
        double bestV, bestT;
        double[] acc = new double[3], lu = new double[3], ld = new double[3];
        double lt;

        public void Arm(SkV dv, double tig)                      // dv world, tig UT
        {
            Dv = Vgo = dv; Tig = tig; Phase = WAIT; Why = ""; N = 0; Held = false; T0 = 0; TEnd = 0;
            for (int i = 0; i < 3; i++) { U[i] = acc[i] = lu[i] = ld[i] = 0; }
            lt = 0;
        }
        public void Stop(string why) { if (Phase == OFF) return; Phase = OFF; Why = why; for (int i = 0; i < 3; i++) U[i] = 0; }

        // one physics tick: jet = the jets' velocity change since the last tick (world), B = the orbiter's body axes (star, top, fore in world), att = the attitude
        // error (deg), step = the first tick of a rendered frame (the game's jets read the command once a frame: it is held in between). Returns the translation
        // command in body axes.
        public SkV Tick(double now, double dt, SkV jet, SkM B, double att, bool step)
        {
            var none = new SkV(0, 0, 0);
            if (Phase == OFF) return none;
            if (Phase == WAIT)
            {
                if (now < Tig) return none;
                Phase = FIRE; T0 = now; bestV = Vgo.Mag; bestT = now;
                jet = none;                                      // what the jets did before the ignition is the attitude hold's
            }
            N++;
            Vgo = Vgo - jet;
            TEnd = now;
            SkV g = B.MulT(Vgo), j = B.MulT(jet);
            Learn(dt, j);
            double m = Vgo.Mag;
            if (m < bestV - 0.01) { bestV = m; bestT = now; }
            if (Held) bestT = now;
            if (m < Done) { Stop("CUT"); return none; }
            if (now - bestT > Stall) { Stop(m < 0.05 ? "CUT" : "STALL"); return none; }   // within what the jets can resolve: done
            if (now - T0 > TMax) { Stop("TIME"); return none; }
            if (Held) Held = att > AttBack; else Held = att > AttMax;
            for (int i = 0; i < 3; i++) lu[i] += U[i] * dt;
            if (!step) return new SkV(U[0], U[1], U[2]);
            for (int i = 0; i < 3; i++)
            {
                double want = Held || Math.Abs(g[i]) < 0.4 * Done ? 0 : g[i] / (Tau * Auth[i]);
                double lim = Lim[i];
                want = Math.Max(-lim, Math.Min(lim, want));
                if (Math.Abs(want) >= Floor || want == 0) { U[i] = want; acc[i] = 0; }
                else
                {
                    acc[i] += want;
                    if (Math.Abs(acc[i]) >= Floor) { U[i] = Math.Sign(acc[i]) * Floor; acc[i] -= U[i]; } else U[i] = 0;
                }
            }
            return new SkV(U[0], U[1], U[2]);
        }

        // the authority from the sensed change over 1 s windows (the command leads the force by a tick or two: nothing over a window)
        void Learn(double dt, SkV j)
        {
            lt += dt;
            for (int i = 0; i < 3; i++) ld[i] += j[i];
            if (lt < 1) return;
            for (int i = 0; i < 3; i++)
            {
                double u = lu[i] / lt;
                if (Math.Abs(u) > 0.25)                          // a dithered trickle or the attitude jets' own push is no measure
                {
                    double a = ld[i] / lt / u;
                    if (a > 0.01 && a < 3) Auth[i] += 0.5 * (a - Auth[i]);
                }
                lu[i] = ld[i] = 0;
            }
            lt = 0;
        }

        // s the burn of dv (body axes) takes: the slowest axis at its limit + the taper's tail
        public double Length(SkV g)
        {
            double t = 0;
            for (int i = 0; i < 3; i++) t = Math.Max(t, Math.Abs(g[i]) / (Auth[i] * Lim[i]));
            return t + 1.5 * Tau;
        }
    }

    // THE COUNTER-TURN: the jets do not push through the centre of mass. The side ones turn the orbiter most: 0.4 of the stick rolls it by 1.6 deg/s2, more than the
    // DAP's hold answers with (measured without this: 14 deg off, the burn stopping and starting). So the burn turns the DAP's commands into ones that, WITH the
    // translation jets on, give the turn the DAP asked for: the jets as ModuleRCS fires them (its Update and FixedUpdate, IL-read), the wheels as they are. In every
    // direction the attitude then stays within 0.8 deg.
    // All in body axes: the vectors star / top / fore, the turns pitch / roll / yaw as the DAP counts them, deg/s2.
    public sealed class RcsTurn
    {
        public struct Jet { public SkV Arm, Push; public double Pw, Eps; public bool X, Y, Z, P, R, W; }   // m from the c.g., the unit push, kN; the axes it answers
        public readonly List<Jet> Jets = new List<Jet>();
        double[] wh = new double[3], moi = { 1, 1, 1 }, g = new double[3];      // the wheels' authority, the moments of inertia, the jets' authority
        double[] o = new double[3], eR = new double[3], eU = new double[3], oU = new double[3], e = new double[3];
        double span, run;

        public void Reset() { for (int i = 0; i < 3; i++) o[i] = eR[i] = eU[i] = oU[i] = e[i] = 0; span = run = 0; }
        public void Set(double[] wheels, double[] mi)
        {
            wh = wheels; moi = mi;
            for (int i = 0; i < 3; i++)
            {
                var a = new double[3]; var b = new double[3]; var n = new double[3];
                a[i] = 1; b[i] = -1;
                g[i] = 0.5 * (Fire(a, n)[i] - Fire(b, n)[i]);
            }
        }

        // the turn the jets give: rot = the controls pitch / roll / yaw, lin = star / top / fore. A jet's throttle = its share of the turn + its share of the push.
        public double[] Fire(double[] rot, double[] lin)
        {
            var t = new SkV(0, 0, 0);
            foreach (Jet j in Jets)
            {
                double p = j.P && Math.Abs(rot[0]) >= j.Eps ? rot[0] : 0, r = j.R && Math.Abs(rot[1]) >= j.Eps ? rot[1] : 0, w = j.W && Math.Abs(rot[2]) >= j.Eps ? rot[2] : 0;
                var a = new SkV(j.X && Math.Abs(lin[0]) >= j.Eps ? lin[0] : 0, j.Y && Math.Abs(lin[1]) >= j.Eps ? lin[1] : 0, j.Z && Math.Abs(lin[2]) >= j.Eps ? lin[2] : 0);
                double k = Math.Max(0, j.Push.Dot(a));
                var q = new SkV(-p, w, -r);                      // the turn wanted, as a vector
                double qm = q.Mag;
                if (qm > 1E-9)
                {
                    SkV pr = j.Arm - q * (j.Arm.Dot(q) / (qm * qm));
                    double pm = pr.Mag;
                    if (pm > 1E-6) k += Math.Max(0, j.Push.Dot(q.Cross(pr * (1 / pm))));
                }
                if (k <= j.Eps) continue;
                t = t + j.Arm.Cross(j.Push * (j.Pw * Math.Min(1, k)));
            }
            const double R2D = 180 / Math.PI;
            return new double[] { -t.X / moi[0] * R2D, -t.Z / moi[1] * R2D, t.Y / moi[2] * R2D };
        }

        // one physics tick: cmd = the DAP's commands, au = the authority it counted on, lin = the translation command, step = the first tick of a rendered frame.
        // Returns the commands to give. What the jets do not follow (a command under their floor, two axes sharing a jet) is summed (e, deg/s) and made up for.
        public double[] Step(double[] cmd, double[] au, double[] lin, bool step, double dt)
        {
            if (step)
            {
                for (int i = 0; i < 3; i++) { eR[i] = o[i]; eU[i] = oU[i]; }     // what the jets read at the end of the last frame
                span = run; run = 0;
            }
            run += dt;
            double[] a = Fire(eR, eU), l = Fire(new double[3], lin);
            double T = Math.Max(0.1, 2 * span);
            for (int i = 0; i < 3; i++)
            {
                double want = cmd[i] * au[i], all = g[i] + wh[i];
                e[i] = Math.Max(-1, Math.Min(1, e[i] + (a[i] + wh[i] * o[i] - want) * dt));
                o[i] = all < 0.05 ? cmd[i] : Math.Max(-1, Math.Min(1, (want - l[i] - e[i] / T) / all));
                oU[i] = lin[i];
            }
            return o;
        }
    }
}
