// ops1q.ks's asc_csd_pass per-pass body (the target's turn rate for the C# ascent DAP), done here (T1381):
//   ADDONS:KALS:ASCDAPPASS(asc, LIST(dir, t, wmax deg/s)) -> 0 done, 1 error (nothing was written: kOS runs its own body).
// dir = asc_dir (the steering target), t = TIME:SECONDS, wmax = asc_csd_wmax (deg/s). The state stays where kOS keeps it:
// asc["csd_dir"], asc["csd_t"], asc["csd_wff"]. Ported 1:1 from asc_csd_pass:
//   dt = t - csd_t; if dt > 0.001: wf = (VCRS(o:STAR, n:STAR) + VCRS(o:FORE, n:FORE) + VCRS(o:TOP, n:TOP)) * (0.5 / dt), zeroed
//   if |wf| > wmax; csd_wff = wf, csd_dir = dir, csd_t = t. Then the DAP's target is the new dir with the rate csd_wff
//   (the caller sets it: ASCDAPTGT's body). The direction's vectors are kOS's own (rotation * Vector3.right / up / forward,
//   single precision, as kOS.Suffixed.Direction), VCRS = Vector3d.Cross.
using System;
using kOS.Safe.Encapsulation;
using UnityEngine;

namespace KalsCoproc
{
    public static class AscDapPass
    {
        static Structure K(Lexicon x, string k) { return x[new StringValue(k)]; }

        static double D(Structure s)
        {
            var sv = s as ScalarValue;
            if (sv == null) throw new Exception("not a number");
            return sv;
        }

        // the kOS vector of a Direction axis: a float rotation * a float unit vector, widened (kOS.Suffixed.Direction)
        static Vector3d Ax(Quaternion q, Vector3 u) { Vector3 v = q * u; return new Vector3d(v.x, v.y, v.z); }

        // the rate: wf from the old and new target (dt > 0.001 only; wmaxRad zeroes a jump), the kOS rule alone, no kOS objects
        public static Vector3d Rate(Quaternion oq, Quaternion nq, double dt, double wmaxRad)
        {
            Vector3d w = (Vector3d.Cross(Ax(oq, Vector3.right), Ax(nq, Vector3.right)) + Vector3d.Cross(Ax(oq, Vector3.forward), Ax(nq, Vector3.forward))
                + Vector3d.Cross(Ax(oq, Vector3.up), Ax(nq, Vector3.up))) * (0.5 / dt);
            if (w.magnitude > wmaxRad) w = new Vector3d(0, 0, 0);
            return w;
        }

        // returns the target's rotation and the rate to feed; throws before any write
        public static void Run(Lexicon asc, ListValue a, out Quaternion nq, out Vector3d wf)
        {
            if (a == null || a.Count < 3) throw new Exception("args");
            var nd = a[0] as kOS.Suffixed.Direction;
            if (nd == null) throw new Exception("dir");
            double t = D(a[1]), wmax = D(a[2]) * 0.0174532925199433;   // kOS's CONSTANT:DEGTORAD
            var od = K(asc, "csd_dir") as kOS.Suffixed.Direction;
            if (od == null) throw new Exception("csd_dir");
            var wv = K(asc, "csd_wff") as kOS.Suffixed.Vector;
            if (wv == null) throw new Exception("csd_wff");
            double dt = t - D(K(asc, "csd_t"));
            nq = nd.Rotation;
            wf = wv.ToVector3D();
            if (dt > 0.001)
            {
                Vector3d w = Rate(od.Rotation, nq, dt, wmax);
                wf = w;
                asc[new StringValue("csd_wff")] = new kOS.Suffixed.Vector(w);
                asc[new StringValue("csd_dir")] = nd;
                asc[new StringValue("csd_t")] = ScalarValue.Create(t);
            }
        }
    }
}
