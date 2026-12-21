// lib_ascent_css.ks's ascCssTgt (the guidance target's filtered rate) + ops1q's T1322 "did a CSS arbiter input change" test, each
// ascent main-loop pass, done here (T1382):
//   ADDONS:KALS:ASCCSSIN(ascCss, LIST(dir, t, tau, phase, wp, wr, sw, s1cLen, allow, en)) -> 0 no-op pass (the arbiter is skipped),
//       1 run the arbiter, 2 error (nothing was written: kOS runs ascCssTgt and its own key test this pass).
//   ADDONS:KALS:ASCCSSKEY(LIST(phase, wp, wr, sw, s1cLen, allow, en)) -> 0: remembers the inputs of a no-op pass (ascCssKeep);
//       an empty list forgets them (the next pass runs the arbiter). kOS keeps its own ascCssK* globals too, for the fallback.
// ascCssTgt ported 1:1: tgt = dir always; if tgt_t > 0 and t > tgt_t and (on or t - tgt_t >= 0.25): dt = t - tgt_t,
//   raw = ((p x d)fore + (p x d)top + (p x d)star) * 0.5 * (57.2958 / dt); if |raw| < 20: wf += (raw - wf) * min(1, dt / tau);
//   else if tgt_t > 0 and t > tgt_t: return (tgp / tgt_t kept); then tgp = dir, tgt_t = t. Direction vectors as kOS.Suffixed.Direction
//   (rotation * Vector3.forward / up / right, single precision, widened); VCRS = Vector3d.Cross.
using System;
using kOS.Safe.Encapsulation;
using UnityEngine;

namespace KalsCoproc
{
    public static class AscCssIn
    {
        static Structure K(Lexicon x, string k) { return x[new StringValue(k)]; }
        static double D(Structure s) { var sv = s as ScalarValue; if (sv == null) throw new Exception("not a number"); return sv; }
        static bool B(Structure s) { var b = s as BooleanValue; if (b == null) throw new Exception("not a bool"); return b; }
        static Vector3d Ax(Quaternion q, Vector3 u) { Vector3 v = q * u; return new Vector3d(v.x, v.y, v.z); }

        // the filter step alone (no kOS objects). returns 0 = rate updated (wf, then tgp / tgt_t move), 1 = early return (tgp / tgt_t kept), 2 = tgp / tgt_t move only
        public static int Filter(Quaternion p, double tgtT, Vector3d wf, out Vector3d wfOut, Quaternion d, double t, bool on, double tau)
        {
            wfOut = wf;
            if (tgtT > 0 && t > tgtT && (on || t - tgtT >= 0.25))
            {
                double dt = t - tgtT;
                Vector3d s = Vector3d.Cross(Ax(p, Vector3.forward), Ax(d, Vector3.forward)) + Vector3d.Cross(Ax(p, Vector3.up), Ax(d, Vector3.up))
                    + Vector3d.Cross(Ax(p, Vector3.right), Ax(d, Vector3.right));
                Vector3d raw = (s * 0.5) * (57.2958 / dt);
                if (raw.magnitude < 20) wfOut = wf + (raw - wf) * Math.Min(1.0, dt / tau);
                return 0;
            }
            if (tgtT > 0 && t > tgtT) return 1;
            return 2;
        }

        // the key (T1322); null phase = none remembered
        static string kPh; static bool kWp, kWr, kSw, kAl, kEn; static double kSn;
        public static void Key(ListValue a)
        {
            if (a == null) throw new Exception("args");
            if (a.Count == 0) { kPh = null; return; }
            if (a.Count < 7) throw new Exception("args");
            string ph = a[0].ToString(); bool wp = B(a[1]), wr = B(a[2]), sw = B(a[3]), al = B(a[5]), en = B(a[6]); double sn = D(a[4]);
            kPh = ph; kWp = wp; kWr = wr; kSw = sw; kSn = sn; kAl = al; kEn = en;
        }
        public static bool Changed(bool on, string ph, bool wp, bool wr, bool sw, double sn, bool al, bool en)
        {
            return on || kPh == null || ph != kPh || wp != kWp || wr != kWr || sw != kSw || sn != kSn || al != kAl || en != kEn;
        }

        public static int Run(Lexicon c, ListValue a)
        {
            if (a == null || a.Count < 10) throw new Exception("args");
            var nd = a[0] as kOS.Suffixed.Direction; if (nd == null) throw new Exception("dir");
            double t = D(a[1]), tau = D(a[2]);
            string ph = a[3].ToString(); bool wp = B(a[4]), wr = B(a[5]), sw = B(a[6]), al = B(a[8]), en = B(a[9]); double sn = D(a[7]);
            bool on = B(K(c, "on"));
            var pd = K(c, "tgp") as kOS.Suffixed.Direction; if (pd == null) throw new Exception("tgp");
            double tgtT = D(K(c, "tgt_t"));
            var wv = K(c, "wf") as kOS.Suffixed.Vector; if (wv == null) throw new Exception("wf");
            Vector3d wo;
            int m = Filter(pd.Rotation, tgtT, wv.ToVector3D(), out wo, nd.Rotation, t, on, tau);
            // writes (nothing above can throw now)
            c[new StringValue("tgt")] = nd;
            if (m == 0) c[new StringValue("wf")] = new kOS.Suffixed.Vector(wo);
            if (m != 1) { c[new StringValue("tgp")] = nd; c[new StringValue("tgt_t")] = ScalarValue.Create(t); }
            return Changed(on, ph, wp, wr, sw, sn, al, en) ? 1 : 0;
        }
    }
}
