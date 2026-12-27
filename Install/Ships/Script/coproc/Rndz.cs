// ORBIT TGT -- THE RENDEZVOUS SOLVER (pure: no Unity, no kOS, no Principia; KalsAddon.Rndz.cs puts it on a thread and on ADDONS:KALS:RNDZSOLVE).
// Both vehicles fly the real coast (PrProp: the main body's point mass + J2 about its pole + the Moon / Sun, fixed-step RK4), so what the two have
// in common (J2, the third bodies, the integrator's own error) cancels in the relative state. Vectors are double[3] in kOS's raw axes, body-relative.
// THE PLAN, the real Shuttle's ground-up sequence with its own names (one pass of SOLVE gives every burn still to fly):
//     NC    phasing: along the track now; sets the period so the catch-up comes out right at NSR's time
//     NPC   plane change: at the crossing of the two planes, before NH, so that the planes agree AT NSR (J2 turns the two nodes at different rates)
//     NH    height: along the track half a revolution before NSR; raises (lowers) the far side to the target's orbit
//     NSR   into the TARGET'S OWN ORBIT, TRAIL metres behind it: the state the target had tau seconds ago (tau = TRAIL / its speed). J2 is the same all
//           round the pole, so a body on the same orbit tau later stays there: a point to stop at, wait at and go on from (the stable orbit)
//     TI    terminal phase initiation: the transfer from there to the OFFSET from the target (its LVLH: X ahead, Y right, Z down) at T2
//     MC    midcourse corrections to the same offset at the same T2 (MC1 .. MC3 at MCF of the transfer)
//     BRK   the braking at T2: the velocity of the offset point (it turns with the target's LVLH)
// THE LEGS (what is still to fly, the first burn asked for):
//     0 PHASE   NC NPC NH NSR + TI MC BRK      T3 = 0: the time of NSR is searched (Revs 0 = the earliest of the cheap ones, else that many revolutions
//               from now); T3 > 0: kept, NC is then the trim of what the last burns left (dropped under DvMin; also when NH is too near)
//     1 NSR     after NH: a midcourse correction (NCC) to the same point at the same T3, then NSR
//     2 TI      from where we are
//     3 MC      T2 kept                 4 BRK     T2 kept
// WHAT IS SEARCHED (leg 0, T3 = 0): every eighth of a revolution a candidate NSR time and, for each whole number of laps the catch-up may take, the two
// along-track burns NC and NH that arrive there (2 x 2 Newton on a coarse J2 coast); cost = NC + NH + NSR + the speed x the angle between the planes there.
// The earliest candidate within DvSlack of the cheapest is taken, then T3 and NC's own time are walked downhill, then everything is solved again on the full coast.
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace KalsCoproc
{
    public sealed class RzBurn
    {
        public string Name = "";
        public double Ut;                                 // the impulse
        public double[] R, V, Dv;                         // the state at Ut before the burn, the dV (raw axes)
        public double[] DvL;                              // the dV in our LVLH there (X along the track, Y right, Z down)
        public double Mag;
    }

    public sealed class RzJob
    {
        public const int PHASE = 0, NSR = 1, TI = 2, MC = 3, BRK = 4;
        // ---- input
        public double Mu, J2, Rj2, T0;
        public double[] Pole = { 0, 0, 1 }, Rc = new double[3], Vc = new double[3], Rt = new double[3], Vt = new double[3];   // us and the target at T0
        public bool Lh = true;
        public NbBodies Bodies;
        public int Leg, Revs;
        public double Lead = 600;                         // s from T0 to the first burn, at least
        public double Gap = 700;                          // s between two burns, at least (the attitude, the warp, the crew)
        public double Trail = 3700, TrailMax = 16000;     // m behind the target at NSR; PHASE moves it further back (up to TrailMax) until the pass before it is wide enough
        public double Pass = 1500;                        // m: from below or above we go by the target before NSR, at the speed NSR takes out: never nearer than this
        public double[] Off = { -150, 0, 0 };             // m, the target's LVLH, at T2
        public double Frac = 0.7;                         // TI to T2 in the target's revolutions (0.7: up from below, 0.9 m/s at T2, never nearer than Off on the way)
        public double Wait = 1200;                        // s from NSR to TI
        public double RMin, RMax = 1e12;                  // m, the radii the phasing may use
        public double T3, T4, T2;                         // 0 = to be found
        public double MaxRevs = 34, DvSlack = 4, DvMin = 0.1, WedgeMin = 0.01, McMin = 0.02;   // rev, m/s, m/s, deg, m/s
        public double[] McF = { 0.35, 0.65, 0.88 };       // the midcourse corrections, as fractions of TI .. T2
        // ---- output
        public string Err = "";
        public List<RzBurn> Burns = new List<RzBurn>();
        public List<double[]> Path = new List<double[]>();   // the way in, TI (or the next burn) to T2: { UT, X, Z } in the target's LVLH along its orbit, m
        public double OutT3, OutT4, OutT2, Tot, Wedge, WedgeNow, MinRng, VArr, RevsOut, Ms;
        public double PassRng = -1;                       // m: the nearest before NSR (PHASE), -1 = not looked at
        public long Evals;
        public int Tried, Solved;                         // candidates looked at / solved (tests)
        public volatile bool Cancel;

        PrProp P, Q;                                      // the full coast, the coarse one (no third bodies)
        const double HF = 15, HC = 45;                    // their steps, s
        double Pt, Nt, At;                                // the target's period, mean motion, semi-major axis

        // ---- vectors
        static double Dot(double[] a, double[] b) { return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]; }
        static double Nrm(double[] a) { return Math.Sqrt(Dot(a, a)); }
        static double[] Cross(double[] a, double[] b) { return new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] }; }
        static double[] Add(double[] a, double[] b) { return new[] { a[0] + b[0], a[1] + b[1], a[2] + b[2] }; }
        static double[] Sub(double[] a, double[] b) { return new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] }; }
        static double[] Mul(double[] a, double k) { return new[] { a[0] * k, a[1] * k, a[2] * k }; }
        static double[] Unit(double[] a) { double n = Nrm(a); return n < 1e-12 ? new double[3] : Mul(a, 1 / n); }
        static double[] C(double[] a) { return (double[])a.Clone(); }
        static double[] Rot(double[] a, double[] u, double ang)   // a turned about the unit vector u (a x b as written above, so the sense follows Cross)
        {
            double c = Math.Cos(ang), s = Math.Sin(ang), d = Dot(a, u) * (1 - c);
            double[] x = Cross(u, a);
            return new[] { a[0] * c + x[0] * s + u[0] * d, a[1] * c + x[1] * s + u[1] * d, a[2] * c + x[2] * s + u[2] * d };
        }
        // the Shuttle's LVLH (lib_o2orb o2Lvlh): Z down, Y right of the motion, X forward and horizontal
        public static double[][] Lvlh(double[] r, double[] v, bool lh)
        {
            double[] u = Unit(r), h = Unit(Cross(r, v));
            return new[] { Unit(Sub(v, Mul(u, Dot(v, u)))), lh ? h : Mul(h, -1), Mul(u, -1) };
        }
        static double[] To(double[] a, double[][] f) { return new[] { Dot(a, f[0]), Dot(a, f[1]), Dot(a, f[2]) }; }
        static double[] From(double[] a, double[][] f) { return Add(Add(Mul(f[0], a[0]), Mul(f[1], a[1])), Mul(f[2], a[2])); }
        static double Sma(double mu, double[] r, double[] v) { return 1 / (2 / Nrm(r) - Dot(v, v) / mu); }

        // ---- the coasts
        PrProp Prop(bool third)
        {
            var p = new PrProp { Mu = Mu, J2 = J2, Rj2 = Rj2, Pole = Pole };
            if (third && Bodies != null && Bodies.Mu.Length > 0)
            {
                p.BodyMu = Bodies.Mu;
                NbBodies b = Bodies;
                var buf = new double[b.Mu.Length][];
                for (int i = 0; i < buf.Length; i++) buf[i] = new double[3];
                p.BodyPos = (t, i) =>                     // PrProp uses the answer at once: one buffer a body, nothing allocated a step
                {
                    double[][] q = b.Pos[i];
                    if (q.Length == 1) return q[0];
                    double x = (t - b.T0) / b.Step;
                    int k = (int)Math.Floor(x);
                    if (k < 0) k = 0;
                    if (k > q.Length - 2) k = q.Length - 2;
                    double f = x - k;
                    double[] o = buf[i];
                    for (int c = 0; c < 3; c++) o[c] = q[k][c] + (q[k + 1][c] - q[k][c]) * f;
                    return o;
                };
            }
            return p;
        }
        void Go(bool fine, double t, double[] r, double[] v, double t1)   // in place
        {
            if (Cancel) throw new OperationCanceledException();
            if (Math.Abs(t1 - t) < 1e-9) return;
            (fine ? P : Q).Flow(t, r, v, t1, (fine ? HF : HC) * 1.0001);
        }

        // the target's own coast, kept at every step so any time is a cubic Hermite away (h 15 s: 4 mm; h 45 s: 0.3 m)
        sealed class Eph
        {
            public double T0, H; public double[][] R, V;
            public void At(double t, out double[] r, out double[] v)
            {
                double x = (t - T0) / H;
                int k = (int)Math.Floor(x);
                if (k < 0 || k > R.Length - 2) { if (k == R.Length - 1 && x - k < 1e-6) k--; else throw new ArgumentException("a time outside the target's coast"); }
                double s = x - k, s2 = s * s, s3 = s2 * s;
                double a = 2 * s3 - 3 * s2 + 1, b = (s3 - 2 * s2 + s) * H, c = -2 * s3 + 3 * s2, d = (s3 - s2) * H;
                double da = (6 * s2 - 6 * s) / H, db = 3 * s2 - 4 * s + 1, dd = 3 * s2 - 2 * s;
                double[] r0 = R[k], v0 = V[k], r1 = R[k + 1], v1 = V[k + 1];
                r = new double[3]; v = new double[3];
                for (int i = 0; i < 3; i++)
                {
                    r[i] = a * r0[i] + b * v0[i] + c * r1[i] + d * v1[i];
                    v[i] = da * (r0[i] - r1[i]) + db * v0[i] + dd * v1[i];
                }
            }
        }
        Eph Ephemeris(bool fine, double ta, double tb)
        {
            var e = new Eph { H = fine ? HF : HC, T0 = ta };
            int n = (int)Math.Ceiling((tb - ta) / e.H) + 2;
            e.R = new double[n][]; e.V = new double[n][];
            double[] r = C(Rt), v = C(Vt);
            Go(fine, T0, r, v, ta);
            for (int i = 0; i < n; i++)
            {
                e.R[i] = C(r); e.V[i] = C(v);
                if (i < n - 1) Go(fine, ta + i * e.H, r, v, ta + (i + 1) * e.H);
            }
            return e;
        }
        double Tau { get { return Trail / Math.Sqrt(Mu / At); } }

        // where we are from the point (R, V) of an orbit: LIST(along m (the angle x its radius, ahead +), up m, across m (along R x V))
        static double[] Curv(double[] r, double[] R, double[] V)
        {
            double[] u = Unit(R), h = Unit(Cross(R, V)), f = Unit(Sub(V, Mul(u, Dot(V, u))));
            double a = Dot(r, f), b = Dot(r, u), y = Dot(r, h), rp = Math.Sqrt(a * a + b * b), rm = Nrm(R);
            return new[] { Math.Atan2(a, b) * rm, rp - rm, y };
        }
        static double WedgeOf(double[] r, double[] v, double[] R, double[] V)
        {
            double[] a = Unit(Cross(r, v)), b = Unit(Cross(R, V));
            return Math.Atan2(Nrm(Cross(a, b)), Dot(a, b));
        }

        // ---- the phasing: us from (r, v) at t with NC at t1 (along the track, d1), NPC at tn (the velocity turned by dn about the radius), NH at t2 (d2 along,
        // z2 down), to t3. The out states are those just before each burn; ang = our angle travelled from t1 to t3 in our own plane.
        sealed class Leg0
        {
            public double T1, Tn, T2, T3, D1, Dn, D2, Z2;
            public double[] R1, V1, Rn, Vn, R2, V2, R3, V3;
            public double Ang;
        }
        void Fly(bool fine, double t, double[] r0, double[] v0, Leg0 g)
        {
            double[] r = C(r0), v = C(v0);
            double tc = t;
            bool nc = g.T1 > 0, np = g.Tn > 0;
            g.Ang = 0;
            if (nc) { Go(fine, tc, r, v, g.T1); tc = g.T1; g.R1 = C(r); g.V1 = C(v); v = Add(v, Mul(Hor(r, v), g.D1)); }
            if (np && g.Tn < g.T2) { Turn(fine, ref tc, r, ref v, g); np = false; }
            Swing(fine, ref tc, r, v, g.T2, g);
            g.R2 = C(r); g.V2 = C(v);
            double[] u = Unit(r);
            v = Add(v, Add(Mul(Hor(r, v), g.D2), Mul(u, -g.Z2)));
            if (np) Turn(fine, ref tc, r, ref v, g);
            Swing(fine, ref tc, r, v, g.T3, g);
            g.R3 = r; g.V3 = v;
        }
        void Turn(bool fine, ref double tc, double[] r, ref double[] v, Leg0 g)
        {
            Swing(fine, ref tc, r, v, g.Tn, g);
            g.Rn = C(r); g.Vn = C(v);
            v = Rot(v, Unit(r), g.Dn);
        }
        static double[] Hor(double[] r, double[] v) { double[] u = Unit(r); return Unit(Sub(v, Mul(u, Dot(v, u)))); }
        void Swing(bool fine, ref double tc, double[] r, double[] v, double t1, Leg0 g)   // a coast that counts the angle, a third of a revolution at a time
        {
            int n = Math.Max(1, (int)Math.Ceiling((t1 - tc) / (Pt / 3.2)));
            double h = (t1 - tc) / n;
            for (int i = 0; i < n; i++)
            {
                double[] a = C(r);
                Go(fine, tc, r, v, tc + h);
                tc += h;
                double[] x = Cross(a, r);
                g.Ang += Math.Atan2(Nrm(x) * Math.Sign(Dot(x, Cross(r, v))), Dot(a, r));
            }
            tc = t1;
        }

        // the two along-track burns that arrive at T3 on the target's orbit, tau behind it, with the whole catch-up lap count: ang = our angle from the first
        // burn wanted. Newton on (D1, D2); FALSE = none.
        bool InPlane(bool fine, Eph e, double t, double[] r, double[] v, Leg0 g, double angWant, int maxIt, double tol)
        {
            double[] R, V;
            e.At(g.T3 - Tau, out R, out V);
            double rm = Nrm(R);
            double[] f = Miss(fine, t, r, v, g, R, V, angWant, rm);
            for (int it = 0; it < maxIt; it++)
            {
                if (Math.Abs(f[0]) < tol && Math.Abs(f[1]) < tol) return true;
                const double del = 0.05;
                double d1 = g.D1, d2 = g.D2;
                g.D1 = d1 + del; double[] fa = Miss(fine, t, r, v, g, R, V, angWant, rm); g.D1 = d1;
                g.D2 = d2 + del; double[] fb = Miss(fine, t, r, v, g, R, V, angWant, rm); g.D2 = d2;
                double a = (fa[0] - f[0]) / del, b = (fb[0] - f[0]) / del, c = (fa[1] - f[1]) / del, d = (fb[1] - f[1]) / del;
                double det = a * d - b * c;
                if (Math.Abs(det) < 1e-6) return false;
                double s1 = -(d * f[0] - b * f[1]) / det, s2 = -(-c * f[0] + a * f[1]) / det;
                double big = Math.Max(Math.Abs(s1), Math.Abs(s2)), k = big > 60 ? 60 / big : 1;
                double f0 = Math.Abs(f[0]) + Math.Abs(f[1]);
                double[] fn = null;
                for (int h = 0; h < 4; h++)
                {
                    g.D1 = d1 + s1 * k; g.D2 = d2 + s2 * k;
                    fn = Miss(fine, t, r, v, g, R, V, angWant, rm);
                    if (Math.Abs(fn[0]) + Math.Abs(fn[1]) < f0) break;
                    k *= 0.5;
                }
                if (Math.Abs(g.D1) > 400 || Math.Abs(g.D2) > 400) return false;
                f = fn;
            }
            return Math.Abs(f[0]) < tol * 20 && Math.Abs(f[1]) < tol * 20;
        }
        double[] Miss(bool fine, double t, double[] r, double[] v, Leg0 g, double[] R, double[] V, double angWant, double rm)
        {
            Fly(fine, t, r, v, g);
            double[] q = Curv(g.R3, R, V);
            // the wrapped angle from the geometry, the laps from the angle flown
            double a = q[0] / rm;
            if (!double.IsNaN(angWant)) { double off = g.Ang - angWant; a += 2 * Math.PI * Math.Round((off - a) / (2 * Math.PI)); }
            return new[] { a * rm, q[1] };
        }
        double Cost(Leg0 g, Eph e)
        {
            double[] R, V;
            e.At(g.T3 - Tau, out R, out V);
            // the matching burn without the plane's part (that is NPC's, priced as the speed x the angle)
            double w = WedgeOf(g.R3, g.V3, R, V);
            double[] u = Unit(R), f = Hor(R, V), uc = Unit(g.R3), fc = Hor(g.R3, g.V3);
            double dx = Dot(V, f) - Dot(g.V3, fc), dz = Dot(V, u) - Dot(g.V3, uc);
            return Math.Abs(g.D1) + Math.Sqrt(g.D2 * g.D2 + g.Z2 * g.Z2) + Math.Sqrt(dx * dx + dz * dz) + w * Nrm(V);
        }
        bool Radii(Leg0 g)                                // every coast of the phasing inside RMin .. RMax (the conics after NC and NH)
        {
            return RadOk(g.R1, g.V1, g.D1) && RadOk(g.R2, g.V2, g.D2);
        }
        bool RadOk(double[] r, double[] v, double d)
        {
            if (r == null) return true;
            double[] w = Add(v, Mul(Hor(r, v), d)), h = Cross(r, w);
            double a = Sma(Mu, r, w), p = Dot(h, h) / Mu, e = Math.Sqrt(Math.Max(0, 1 - p / a));
            return a > 0 && a * (1 - e) >= RMin && a * (1 + e) <= RMax;
        }
        double Lap(double[] r, double[] v, double[] R, double[] V)   // the target's point ahead of us, 0 .. 2 pi (in its plane)
        {
            double a = -Curv(r, R, V)[0] / Nrm(R);
            return a < 0 ? a + 2 * Math.PI : a;
        }

        // ---- the run
        public bool Run()
        {
            var sw = Stopwatch.StartNew();
            try { return Run0(); }
            catch (OperationCanceledException) { Err = "CANCELLED"; return false; }
            catch (Exception ex) { Err = "SOLVE " + ex.GetType().Name + ": " + ex.Message; return false; }
            finally { Ms = sw.Elapsed.TotalMilliseconds; Evals = (P != null ? P.Evals : 0) + (Q != null ? Q.Evals : 0); }
        }
        bool Run0()
        {
            P = Prop(true); Q = Prop(false);
            At = Sma(Mu, Rt, Vt);
            if (!(At > 0) || !(Sma(Mu, Rc, Vc) > 0)) { Err = "NOT IN ORBIT"; return false; }
            Nt = Math.Sqrt(Mu / (At * At * At)); Pt = 2 * Math.PI / Nt;
            WedgeNow = WedgeOf(Rc, Vc, Rt, Vt) * 180 / Math.PI;
            Wedge = WedgeNow;
            double[] r = C(Rc), v = C(Vc);
            double t = T0;
            if (Leg == PHASE) { if (!Phase(ref t, ref r, ref v)) return false; }
            if (Leg == NSR) { if (!AfterNh(ref t, ref r, ref v)) return false; }
            if (!Final(t, r, v)) return false;
            Tot = 0;
            foreach (RzBurn b in Burns) Tot += b.Mag;
            return true;
        }
        void Put(string nm, double ut, double[] r, double[] v, double[] dv)
        {
            Burns.Add(new RzBurn { Name = nm, Ut = ut, R = C(r), V = C(v), Dv = C(dv), DvL = To(dv, Lvlh(r, v, Lh)), Mag = Nrm(dv) });
        }

        bool Phase(ref double t, ref double[] r, ref double[] v)
        {
            double half = 0.5 * Pt, t1 = T0 + Lead;
            Leg0 g;
            Eph e;
            double want;
            if (T3 <= 0)
            {
                if (WedgeNow > 25) { Err = "PLANES " + Math.Round(WedgeNow, 1) + " DEG APART"; return false; }
                g = Search(t1, half, out e, out want);
                if (g == null) { if (Err == "") Err = "NO PHASING FOUND"; return false; }
            }
            else
            {
                if (T3 < T0 + half * 0.4 + Lead) { Err = "NSR TOO CLOSE: SOLVE LEG TI"; return false; }
                e = Ephemeris(true, T0 - Tau - 60, T3 + 60);
                double t2 = Math.Max(T3 - half, T0 + Lead);
                bool nc = t2 - t1 >= Gap;
                g = new Leg0 { T1 = nc ? t1 : 0, T2 = t2, T3 = T3 };
                want = double.NaN;                        // the laps are flown out already: the wrapped angle is the miss
            }
            e = Ephemeris(true, T0 - Tau - 60, g.T3 + 60);
            if (!SolvePhase(e, g, want)) { if (Err == "") Err = "NO CONVERGENCE"; return false; }
            // a trim too small to fly is left out, NH then takes the whole miss (along the track and up / down)
            if (T3 > 0 && g.T1 > 0 && Math.Abs(g.D1) < DvMin)
            {
                g.T1 = 0; g.D1 = 0;
                if (!SolvePhase(e, g, want)) { if (Err == "") Err = "NO CONVERGENCE"; return false; }
            }
            // the pass before NSR
            for (int it = 0; ; it++)
            {
                PassRng = PassOf(e, g);
                if (PassRng >= Pass || it >= 6 || Trail >= TrailMax) break;
                double tr0 = Trail, pr0 = PassRng;
                var h = new Leg0 { T1 = g.T1, T2 = g.T2, T3 = g.T3, D1 = g.D1, D2 = g.D2, Z2 = g.Z2 };
                Trail = Math.Min(TrailMax, Trail * Math.Max(1.2, Math.Min(2, 1.1 * Math.Sqrt(Pass / Math.Max(PassRng, 1)))));
                Eph eh = Ephemeris(true, T0 - Tau - 60, g.T3 + 60);
                double w0 = Wedge;
                if (!SolvePhase(eh, h, double.NaN) || !Radii(h)) { Trail = tr0; PassRng = pr0; Wedge = w0; Err = ""; break; }
                e = eh; g = h;
            }
            // in time order, each with the state it is flown from
            if (g.T1 > 0) Put("NC", g.T1, g.R1, g.V1, Mul(Hor(g.R1, g.V1), g.D1));
            RzBurn npc = null;
            if (g.Tn > 0) { double[] d = Sub(Rot(g.Vn, Unit(g.Rn), g.Dn), g.Vn); npc = new RzBurn { Name = "NPC", Ut = g.Tn, R = C(g.Rn), V = C(g.Vn), Dv = d, DvL = To(d, Lvlh(g.Rn, g.Vn, Lh)), Mag = Nrm(d) }; }
            if (npc != null && g.Tn < g.T2) Burns.Add(npc);
            Put("NH", g.T2, g.R2, g.V2, Sub(Mul(Hor(g.R2, g.V2), g.D2), Mul(Unit(g.R2), g.Z2)));
            if (npc != null && g.Tn >= g.T2) Burns.Add(npc);
            Match("NSR", e, g.T3, g.R3, ref g.V3);
            OutT3 = g.T3;
            RevsOut = (g.T3 - T0) / Pt;
            t = g.T3; r = g.R3; v = g.V3;
            return true;
        }
        double PassOf(Eph e, Leg0 g)                      // m: the nearest from T0 to NSR through g's burns
        {
            double[] r = C(Rc), v = C(Vc), R, V;
            double t = T0, best = 1e30;
            int k = 0;
            var at = new List<double>(); if (g.T1 > 0) at.Add(g.T1); if (g.Tn > 0) at.Add(g.Tn); at.Add(g.T2); at.Sort();
            while (t < g.T3 - 1e-6)
            {
                e.At(t, out R, out V);
                double[] d = Sub(r, R), w = Sub(v, V);
                double rg = Nrm(d), h = rg > 200000 ? 60 : 15, tn = Math.Min(g.T3, k < at.Count ? Math.Min(at[k], t + h) : t + h);
                double s = Math.Max(0, Math.Min(tn - t, -Dot(d, w) / Math.Max(1e-9, Dot(w, w))));     // the nearest of the straight line to tn
                best = Math.Min(best, Nrm(Add(d, Mul(w, s))));
                Go(true, t, r, v, tn);
                t = tn;
                if (k < at.Count && t >= at[k] - 1e-6)
                {
                    if (at[k] == g.T1) v = Add(v, Mul(Hor(r, v), g.D1));
                    else if (at[k] == g.Tn && g.Tn > 0) v = Rot(v, Unit(r), g.Dn);
                    else v = Add(v, Sub(Mul(Hor(r, v), g.D2), Mul(Unit(r), g.Z2)));
                    k++;
                }
            }
            return best;
        }
        void Match(string nm, Eph e, double t3, double[] r3, ref double[] v3)   // onto the target's own orbit, tau behind
        {
            double[] R, V;
            e.At(t3 - Tau, out R, out V);
            double[] d = Sub(V, v3);
            Put(nm, t3, r3, v3, d);
            v3 = C(V);
        }

        // the plane and the two in-plane burns on the full coast, in turn (they hardly touch each other)
        bool SolvePhase(Eph e, Leg0 g, double want)
        {
            g.Tn = 0; g.Dn = 0;
            for (int pass = 0; pass < 4; pass++)
            {
                if (g.T1 > 0) { g.Z2 = 0; if (!InPlane(true, e, T0, Rc, Vc, g, want, 12, 0.5)) return false; }
                else if (!NhOnly(e, g)) return false;
                double[] R, V;
                e.At(g.T3 - Tau, out R, out V);
                double w = WedgeOf(g.R3, g.V3, R, V);
                Wedge = pass == 0 ? w * 180 / Math.PI : Wedge;     // what NPC has to take out
                if (pass == 0 && w * 180 / Math.PI < WedgeMin) return true;
                if (w * At < 1 && pass > 0) return true;
                if (!Plane(e, g, R, V)) { g.Tn = 0; g.Dn = 0; return g.T1 > 0 ? InPlane(true, e, T0, Rc, Vc, g, want, 12, 0.5) : NhOnly(e, g); }
            }
            return true;
        }
        // NH alone: along the track and up / down (2 x 2) to the point at T3
        bool NhOnly(Eph e, Leg0 g)
        {
            double[] R, V;
            e.At(g.T3 - Tau, out R, out V);
            double rm = Nrm(R);
            for (int it = 0; it < 12; it++)
            {
                double[] f = Miss(true, T0, Rc, Vc, g, R, V, double.NaN, rm);
                if (Math.Abs(f[0]) < 0.5 && Math.Abs(f[1]) < 0.5) return true;
                const double del = 0.05;
                double d2 = g.D2, z2 = g.Z2;
                g.D2 = d2 + del; double[] fa = Miss(true, T0, Rc, Vc, g, R, V, double.NaN, rm); g.D2 = d2;
                g.Z2 = z2 + del; double[] fb = Miss(true, T0, Rc, Vc, g, R, V, double.NaN, rm); g.Z2 = z2;
                double a = (fa[0] - f[0]) / del, b = (fb[0] - f[0]) / del, c = (fa[1] - f[1]) / del, d = (fb[1] - f[1]) / del;
                double det = a * d - b * c;
                if (Math.Abs(det) < 1e-6) return false;
                double s1 = -(d * f[0] - b * f[1]) / det, s2 = -(-c * f[0] + a * f[1]) / det;
                double big = Math.Max(Math.Abs(s1), Math.Abs(s2)), k = big > 60 ? 60 / big : 1;
                g.D2 = d2 + s1 * k; g.Z2 = z2 + s2 * k;
                if (Math.Abs(g.D2) > 400 || Math.Abs(g.Z2) > 400) return false;
            }
            return false;
        }
        // NPC: when we cross the target's plane (as the two will lie at T3), and the turn. The last crossing with Gap to spare on both sides, before NH if
        // there is one, else after it; then (time, turn) by Newton on the across-track miss and rate at T3. FALSE = no room for it.
        bool Plane(Eph e, Leg0 g, double[] R, double[] V)
        {
            if (g.Tn > 0) return PlaneNewton(e, g, R, V);
            var h = new Leg0 { T1 = g.T1, D1 = g.D1, T2 = g.T2, D2 = g.D2, Z2 = g.Z2, T3 = g.T3 };
            double tA = (g.T1 > 0 ? g.T1 + Gap : T0 + Lead);
            double tb = g.T2 - Gap;
            Fly(true, T0, Rc, Vc, h);
            double w = WedgeOf(h.R3, h.V3, R, V);
            double[] ht = Unit(Cross(R, V));
            // the plane we would be in at T3 against the target's: the line they share, carried back through our own node's drift by a direct search of the
            // time at which the height above "the target's plane at T3 as seen in our own moving plane" is nought
            double best = 0;
            double[] line = Unit(Cross(Unit(Cross(h.R3, h.V3)), ht));
            foreach (double span in new[] { 0.0, 1.0 })
            {
                double lo = span == 0 ? tA : Math.Max(tA, g.T2 + Gap), hi = span == 0 ? tb : g.T3 - Gap;
                if (hi <= lo) continue;
                best = LastCross(g, line, lo, hi);
                if (best > 0) break;
            }
            if (best == 0) return false;
            g.Tn = best; g.Dn = 0;
            // the sign: the turn that shrinks the angle
            g.Dn = w; Fly(true, T0, Rc, Vc, g); double wp = WedgeOf(g.R3, g.V3, R, V);
            g.Dn = -w; Fly(true, T0, Rc, Vc, g); double wm = WedgeOf(g.R3, g.V3, R, V);
            g.Dn = wp < wm ? w : -w;
            return PlaneNewton(e, g, R, V);
        }
        double LastCross(Leg0 g, double[] line, double lo, double hi)
        {
            // our position against the line's own direction, both turned back by our node's drift (small: a degree or so a day, taken at our own orbit)
            double[] r = C(Rc), v = C(Vc);
            var s = new Leg0 { T1 = g.T1, D1 = g.D1, T2 = g.T2, D2 = g.D2, Z2 = g.Z2 };
            double best = 0, h = Pt / 48, prev = 0, tp = 0;
            double[] a = StateAt(s, lo, out v);
            for (double t = lo; ; t += h)
            {
                if (t > hi) t = hi;
                if (t > lo) a = StateStep(s, tp, a, ref v, t);
                double[] ln = Rot(line, Pole, NodeRate(a, v) * (t - g.T3));
                double[] n = Unit(Cross(a, v));
                double d = Dot(Cross(ln, Unit(a)), n);
                if (t > lo && prev * d < 0) best = tp + (t - tp) * prev / (prev - d);
                prev = d; tp = t;
                if (t >= hi) break;
            }
            return best;
        }
        double[] StateAt(Leg0 s, double t, out double[] v)
        {
            double[] r = C(Rc); v = C(Vc);
            return StateStep(s, T0, r, ref v, t);
        }
        double[] StateStep(Leg0 s, double ta, double[] r0, ref double[] v, double tb)   // us from ta to tb through NC / NH when they lie between
        {
            double[] r = C(r0); v = C(v);
            double tc = ta;
            if (s.T1 > ta && s.T1 <= tb) { Go(true, tc, r, v, s.T1); tc = s.T1; v = Add(v, Mul(Hor(r, v), s.D1)); }
            if (s.T2 > ta && s.T2 <= tb) { Go(true, tc, r, v, s.T2); tc = s.T2; v = Add(v, Sub(Mul(Hor(r, v), s.D2), Mul(Unit(r), s.Z2))); }
            Go(true, tc, r, v, tb);
            return r;
        }
        double NodeRate(double[] r, double[] v)           // rad/s about Pole, in Cross's sense (J2's secular part)
        {
            double a = Sma(Mu, r, v);
            double[] h = Cross(r, v);
            double p = Dot(h, h) / Mu, ci = Dot(Unit(h), Pole);
            return -1.5 * J2 * Math.Sqrt(Mu / (a * a * a)) * (Rj2 / p) * (Rj2 / p) * ci;
        }
        bool PlaneNewton(Eph e, Leg0 g, double[] R, double[] V)
        {
            double sp = Nrm(V);
            double tn0 = g.Tn;
            for (int it = 0; it < 10; it++)
            {
                double[] f = Across(g, R, V);
                if (Math.Abs(f[0]) < 0.5 && Math.Abs(f[1]) < 0.5) return true;
                double dt = 1, da = 1e-5, t0 = g.Tn, a0 = g.Dn;
                g.Tn = t0 + dt; double[] fa = Across(g, R, V); g.Tn = t0;
                g.Dn = a0 + da; double[] fb = Across(g, R, V); g.Dn = a0;
                double a = (fa[0] - f[0]) / dt, b = (fb[0] - f[0]) / da, c = (fa[1] - f[1]) / dt, d = (fb[1] - f[1]) / da;
                double det = a * d - b * c;
                if (Math.Abs(det) < 1e-9) return Math.Abs(f[0]) < 200 && Math.Abs(f[1]) < 200;
                double s1 = -(d * f[0] - b * f[1]) / det, s2 = -(-c * f[0] + a * f[1]) / det;
                s1 = Math.Max(-200, Math.Min(200, s1));
                g.Tn = t0 + s1; g.Dn = a0 + s2;
                if (Math.Abs(g.Tn - tn0) > 0.2 * Pt || Math.Abs(g.Dn) > 0.6) return false;
                if (Math.Abs(g.Tn - g.T2) < 0.5 * Gap || g.Tn < T0 + 0.5 * Lead) return false;
            }
            return true;
        }
        double[] Across(Leg0 g, double[] R, double[] V)   // m across the target's plane at T3, and the rate there as metres (over 1 / n)
        {
            Fly(true, T0, Rc, Vc, g);
            double[] h = Unit(Cross(R, V));
            return new[] { Dot(g.R3, h), Dot(g.V3, h) / Nt };
        }

        // ---- the search for NSR's time
        Leg0 Search(double t1, double half, out Eph e, out double want)
        {
            want = double.NaN;
            double last = T0 + Lead + (Revs > 0 ? Revs + 1.6 : MaxRevs) * Pt;
            e = Ephemeris(false, T0 - Tau - 100, last + Pt);
            // our own state at t1, the target's trailing point there: the catch-up still to do
            double[] r1 = C(Rc), v1 = C(Vc);
            Go(false, T0, r1, v1, t1);
            double[] R, V;
            e.At(t1 - Tau, out R, out V);
            double lap0 = Lap(r1, v1, R, V);
            double a1 = Sma(Mu, r1, v1), n1 = Math.Sqrt(Mu / (a1 * a1 * a1));
            double tFrom = t1 + (Revs > 0 ? Math.Max(1.0, Revs - 0.5) : 1.5) * Pt, tTo = t1 + (Revs > 0 ? Revs + 0.5 : MaxRevs - 1) * Pt;
            Leg0 best = null; double bestC = 1e30, wantB = 0;
            var ok = new List<Leg0>(); var okC = new List<double>(); var okW = new List<double>();
            foreach (int m in new[] { -1, 0, 1, -2 })
            {
                if (m == -2 && ok.Count > 0) break;           // one more lap to lose: only from far over a low target that is just ahead
                double catchUp = lap0 + 2 * Math.PI * m;  // rad we have to gain on the target's point by T3
                Leg0 prev = null;
                for (double t3 = tFrom; t3 <= tTo + 1; t3 += Pt / 8)
                {
                    Tried++;
                    // the mean rate it takes: the phasing orbit's own semi-major axis (the last half revolution near the target's)
                    double nReq = Nt + catchUp / (t3 - half * 0.5 - t1);
                    double aReq = Math.Pow(Mu / (nReq * nReq), 1.0 / 3);
                    if (aReq < 0.5 * (RMin + Math.Min(Nrm(r1), At)) - 5000 || aReq > RMax) { prev = null; continue; }
                    double[] Ra, Va;
                    e.At(t3 - Tau, out Ra, out Va);
                    // the angle of ours that arrives there: the target's point's own from t1 to t3 + the catch-up
                    double ang = TargetAngle(e, t1 - Tau, t3 - Tau) + catchUp;
                    var g = new Leg0 { T1 = t1, T2 = t3 - half, T3 = t3 };
                    if (prev != null) { g.D1 = prev.D1; g.D2 = prev.D2; }
                    else { g.D1 = (nReq - n1) / n1 * -Math.Sqrt(Mu / a1) / 3; g.D2 = 0; }
                    if (!InPlane(false, e, T0, Rc, Vc, g, ang, 14, 40)) { prev = null; continue; }
                    prev = g;
                    if (!Radii(g)) continue;
                    Solved++;
                    double c = Cost(g, e);
                    ok.Add(g); okC.Add(c); okW.Add(ang);
                    if (c < bestC) bestC = c;
                }
            }
            if (ok.Count == 0) { Err = Revs > 0 ? "NO PHASING IN " + Revs + " REVS" : "NO PHASING FOUND"; return null; }
            for (int i = 0; i < ok.Count; i++)
                if (okC[i] <= bestC + DvSlack && (best == null || ok[i].T3 < best.T3)) { best = ok[i]; wantB = okW[i]; }
            // downhill in NSR's time, then in NC's (up to a revolution later), on the coarse coast
            double cb = Cost(best, e);
            double stT = Pt / 16;
            for (int it = 0; it < 6; it++)
            {
                bool moved = false;
                foreach (double sg in new[] { 1.0, -1.0 })
                {
                    double nt3 = best.T3 + sg * stT;
                    if (nt3 < t1 + Pt || nt3 > last || (Revs > 0 && (nt3 < tFrom || nt3 > tTo))) continue;
                    var g = new Leg0 { T1 = best.T1, T2 = nt3 - half, T3 = nt3, D1 = best.D1, D2 = best.D2 };
                    double ang = wantB + TargetAngle(e, best.T3 - Tau, nt3 - Tau);
                    if (!InPlane(false, e, T0, Rc, Vc, g, ang, 14, 40) || !Radii(g)) continue;
                    double c = Cost(g, e);
                    if (c < cb - 0.02) { best = g; cb = c; wantB = ang; moved = true; break; }
                }
                if (!moved) stT *= 0.5;
            }
            for (int k = 1; k < 8; k++)
            {
                double nt1 = t1 + k * Pt / 8;
                if (nt1 > best.T3 - 1.5 * Pt) break;
                var g = new Leg0 { T1 = nt1, T2 = best.T2, T3 = best.T3, D1 = best.D1, D2 = best.D2 };
                double ang = wantB - OwnAngle(best.T1, nt1);
                // Ang counts from T1: ours from t1 to the later NC comes off
                if (!InPlane(false, e, T0, Rc, Vc, g, ang, 14, 40) || !Radii(g)) continue;
                double c = Cost(g, e);
                if (c < cb - 1.0) { best = g; cb = c; wantB = ang; }
            }
            want = wantB;
            return best;
        }
        double OwnAngle(double ta, double tb)             // our own angle from ta to tb with no burn
        {
            double[] r = C(Rc), v = C(Vc);
            Go(false, T0, r, v, ta);
            var g = new Leg0();
            double tc = ta;
            Swing(false, ref tc, r, v, tb, g);
            return g.Ang;
        }
        double TargetAngle(Eph e, double ta, double tb)   // the target's angle from ta to tb
        {
            double sg = tb >= ta ? 1 : -1, a = 0, t = ta;
            double[] r, v, q, w;
            e.At(t, out r, out v);
            int n = Math.Max(1, (int)Math.Ceiling(Math.Abs(tb - ta) / (Pt / 3.2)));
            double h = (tb - ta) / n;
            for (int i = 0; i < n; i++)
            {
                e.At(ta + (i + 1) * h, out q, out w);
                a += Math.Atan2(Nrm(Cross(r, q)), Dot(r, q));
                r = q;
            }
            return a * sg;
        }

        // ---- after NH: a correction on the way to the same point (NCC), then NSR
        bool AfterNh(ref double t, ref double[] r, ref double[] v)
        {
            if (T3 <= 0) { Err = "NO NSR TIME: SOLVE LEG PHASE"; return false; }
            if (T3 < T0 + 60) { Err = "NSR TIME PAST: SOLVE LEG TI"; return false; }
            Eph e = Ephemeris(true, T0 - Tau - 60, T3 + 60);
            double[] R, V;
            e.At(T3 - Tau, out R, out V);
            double tn = T0 + Lead;
            double[] rn = C(r), vn = C(v);
            if (T3 - tn >= Gap * 0.6)
            {
                Go(true, t, rn, vn, tn);
                double[] vq;
                if (!Shot(tn, rn, vn, T3, R, out vq)) return false;
                double[] d = Sub(vq, vn);
                if (Nrm(d) >= DvMin)
                {
                    Put("NCC", tn, rn, vn, d);
                    t = tn; r = rn; v = vq;
                }
            }
            Go(true, t, r, v, T3);
            Wedge = WedgeOf(r, v, R, V) * 180 / Math.PI;
            Match("NSR", e, T3, r, ref v);
            t = T3; OutT3 = T3; RevsOut = (T3 - T0) / Pt;
            return true;
        }

        // the velocity at (t, r) that arrives at rAim at tAim on the full coast, from the guess v: 3 x 3 Newton
        bool Shot(double t, double[] r, double[] v, double tAim, double[] rAim, out double[] vq)
        {
            vq = C(v);
            double fn = 1e30;
            for (int it = 0; it < 14; it++)
            {
                double[] f = End(t, r, vq, tAim, rAim);
                fn = Nrm(f);
                if (fn < 0.05) return true;
                const double del = 0.02;
                var J = new double[3, 3];
                for (int c = 0; c < 3; c++)
                {
                    double[] w = C(vq); w[c] += del;
                    double[] g = End(t, r, w, tAim, rAim);
                    for (int k = 0; k < 3; k++) J[k, c] = (g[k] - f[k]) / del;
                }
                // least squares with a little damping: the across-track part of a half or a whole revolution is not the shot's to fix
                var A = new double[3, 3]; var b = new double[3];
                double W = 0.02 * (tAim - t);
                for (int i = 0; i < 3; i++)
                {
                    for (int j = 0; j < 3; j++) { double s = 0; for (int k = 0; k < 3; k++) s += J[k, i] * J[k, j]; A[i, j] = s + (i == j ? W * W : 0); }
                    double q = 0; for (int k = 0; k < 3; k++) q += J[k, i] * f[k];
                    b[i] = -q;
                }
                double[] d = Solve3(A, b);
                if (d == null) { Err = "TRANSFER SINGULAR"; return false; }
                double dn = Nrm(d);
                if (dn > 100) d = Mul(d, 100 / dn);
                vq = Add(vq, d);
                if (dn < 2e-5) break;
            }
            fn = Nrm(End(t, r, vq, tAim, rAim));
            if (fn > 50) { Err = "TRANSFER: NO CONVERGENCE (" + Math.Round(fn) + " M)"; return false; }
            return true;
        }
        double[] End(double t, double[] r, double[] v, double t1, double[] aim)
        {
            double[] a = C(r), b = C(v);
            Go(true, t, a, b, t1);
            return Sub(a, aim);
        }
        static double[] Solve3(double[,] A, double[] b)
        {
            double d = A[0, 0] * (A[1, 1] * A[2, 2] - A[1, 2] * A[2, 1]) - A[0, 1] * (A[1, 0] * A[2, 2] - A[1, 2] * A[2, 0]) + A[0, 2] * (A[1, 0] * A[2, 1] - A[1, 1] * A[2, 0]);
            if (Math.Abs(d) < 1e-300) return null;
            var x = new double[3];
            for (int c = 0; c < 3; c++)
            {
                var M = (double[,])A.Clone();
                for (int r = 0; r < 3; r++) M[r, c] = b[r];
                x[c] = (M[0, 0] * (M[1, 1] * M[2, 2] - M[1, 2] * M[2, 1]) - M[0, 1] * (M[1, 0] * M[2, 2] - M[1, 2] * M[2, 0]) + M[0, 2] * (M[1, 0] * M[2, 1] - M[1, 1] * M[2, 0])) / d;
            }
            return x;
        }

        // the point Off from the target (its LVLH) and that point's own velocity: the frame turns with the target's orbit
        public static void Point(double[] R, double[] V, double[] off, bool lh, out double[] r, out double[] v)
        {
            double[][] f = Lvlh(R, V, lh);
            double[] o = From(off, f), w = Mul(Cross(R, V), 1 / Dot(R, R));
            r = Add(R, o); v = Add(V, Cross(w, o));
        }

        // ---- TI, the corrections, the braking, from (r, v) at t (after NSR of this plan, or now)
        bool Final(double t, double[] r, double[] v)
        {
            r = C(r); v = C(v);
            double t2 = T2, t4 = 0;
            if (Leg <= TI)
            {
                t4 = Leg == TI ? Math.Max(T0 + Lead, T4) : t + Wait;
                t2 = t4 + Frac * Pt;
            }
            else if (t2 < T0 + 5) { Err = "T2 PAST: SOLVE LEG TI"; return false; }
            Eph e = Ephemeris(true, T0 - 60, t2 + 60 + (Leg <= TI ? 0.1 * Pt : 0));
            double[] R, V, ra, va;
            MinRng = 1e30;
            if (Leg <= TI)
            {
                Go(true, t, r, v, t4);
                // the transfer's length: Frac, or the nearest to it whose way in stays outside Off
                double[] vq = null;
                double bm = -1, off = Nrm(Off);
                foreach (double df in new[] { 0, 0.05, -0.05, 0.1, -0.1 })
                {
                    double tq = t4 + (Frac + df) * Pt;
                    double[] vs;
                    e.At(tq, out R, out V);
                    Point(R, V, Off, Lh, out ra, out va);
                    if (!Shot(t4, r, v, tq, ra, out vs)) continue;
                    double m = Near(e, t4, r, vs, tq);
                    if (m > bm) { bm = m; t2 = tq; vq = vs; }
                    if (m >= 0.8 * off) break;
                }
                if (vq == null) return false;
                Err = "";
                Put("TI", t4, r, v, Sub(vq, v));
                v = vq; t = t4;
                OutT4 = t4;
            }
            else OutT4 = T4;
            e.At(t2, out R, out V);
            Point(R, V, Off, Lh, out ra, out va);
            if (Leg == MC)
            {
                // the next one worth flying: what is too small at one correction's time grows to the next
                double from = T0 + Lead;
                for (int i = 0; i < 6; i++)
                {
                    double tm = NextMc(from, T4, t2);
                    if (tm <= 0) break;
                    Go(true, t, r, v, tm);
                    t = tm; from = tm + 1;
                    double[] vq;
                    if (!Shot(tm, r, v, t2, ra, out vq)) return false;
                    double[] d = Sub(vq, v);
                    if (Nrm(d) >= McMin) { Put("MC", tm, r, v, d); v = vq; break; }
                    if (T4 <= 0) break;
                }
            }
            // to T2, the closest on the way
            double[] q, w;
            int ns = 0;
            for (double h = Math.Max(2, (t2 - t) / 200); ; ns++)
            {
                e.At(t, out q, out w);
                double[] c = Curv(r, q, w);
                if (ns > 0) MinRng = Math.Min(MinRng, Nrm(Sub(r, q)));
                if (ns % 6 == 0 || t >= t2 - 1e-6) Path.Add(new[] { t, c[0], -c[1] });
                if (t >= t2 - 1e-6) break;
                double tn = Math.Min(t2, t + h);
                Go(true, t, r, v, tn); t = tn;
            }
            double[] db = Sub(va, v);
            VArr = Nrm(db);
            Put("BRK", t2, r, v, db);
            OutT2 = t2;
            return true;
        }
        double Near(Eph e, double t, double[] r0, double[] v0, double t2)   // m: the nearest of a coast to the target
        {
            double[] r = C(r0), v = C(v0), R, V;
            double best = 1e30, h = (t2 - t) / 100;
            for (int i = 1; i <= 100; i++) { double tn = i == 100 ? t2 : t + h; Go(true, t, r, v, tn); t = tn; e.At(t, out R, out V); best = Math.Min(best, Nrm(Sub(r, R))); }
            return best;
        }
        double NextMc(double from, double t4, double t2)   // the next correction's time, 0 = none left (each keeps 200 s to T2)
        {
            if (t4 > 0 && t4 < t2)
                foreach (double f in McF) { double x = t4 + f * (t2 - t4); if (x >= from) return x; }
            return from < t2 - 200 ? from : 0;
        }

        // ---- the relative state for the page: LIST(range, range rate, phase deg (the target ahead of us +), wedge deg, dx dy dz (us from the target, its LVLH
        // measured along its orbit, m), their rates m/s)
        public static double[] Rel(double[] rc, double[] vc, double[] rt, double[] vt, bool lh)
        {
            double[] d = Sub(rc, rt), dv = Sub(vc, vt);
            double rg = Nrm(d);
            double[] q = Curv(rc, rt, vt);
            double s = lh ? 1 : -1;
            double[][] f = Lvlh(rt, vt, lh);
            double[] w = Mul(Cross(rt, vt), 1 / Dot(rt, rt)), vr = To(Sub(dv, Cross(w, d)), f);
            return new[] { rg, rg > 1e-9 ? Dot(d, dv) / rg : 0, -q[0] / Nrm(rt) * 180 / Math.PI, WedgeOf(rc, vc, rt, vt) * 180 / Math.PI,
                q[0], q[2] * s, -q[1], vr[0], vr[1], vr[2] };
        }
    }
}
