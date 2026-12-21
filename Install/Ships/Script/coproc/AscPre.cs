// lib_ascent_eo.ks's asc_eo_watch (the SSME-out detector), after its 0.16 s gate, done here (T1378): ADDONS:KALS:ASCEOW(asc, ext).
//   ext = LIST(SHIP, thr, adOut, floor, dt, pk, pt)
//   thr = ops1q's asc_thr, adOut = the failed-SSME lexicon, floor = ASC_ET_MECO_FRAC * asc["et_full"], dt = s since the last pass,
//   pk / pt = ASC_EO_PK / ASC_EO_PT.
// The state stays where kOS keeps it: asc["eo"]["recs"], one LEXICON(k, uid, en, tl, done) per SSME; this writes rc["tl"] and
// rc["done"] exactly as asc_eo_watch does. Returns the engines found out this pass: LIST of LIST(k, why), why "G" / "S" / "F" / "P"
// (asc_eo_why's rule, ported 1:1). On an error it throws before any write, so kOS runs its own asc_eo_watch body for that pass.
using System;
using System.Collections.Generic;
using kOS.Safe.Encapsulation;

namespace KalsCoproc
{
    public static class AscPre
    {
        static Structure G(Structure s, string n)
        {
            if (s == null) throw new Exception("null before " + n);
            var r = s.GetSuffix(n);
            if (r == null || r.Value == null) throw new Exception("no suffix " + n);
            return r.Value;
        }
        static Structure K(Lexicon x, string k) { return x[new StringValue(k)]; }
        static ListValue Ls(Structure s) { var l = s as ListValue; if (l == null) throw new Exception("not a LIST"); return l; }

        // asc_eo_why: why ("" running) and the new tl
        public static string Why(bool live, bool gone, bool ign, bool flame, double thr, double avail, double thrust,
            double tlow, double dt, double pk, double pt, out double tl)
        {
            tl = 0;
            if (!live) return "";
            if (gone) return "G";
            if (!ign) return "S";
            if (flame) return "F";
            if (thr > 0 && avail > 0 && thrust < pk * thr * avail)
            {
                tl = tlow + dt;
                if (tl >= pt - 0.001) return "P";
                return "";
            }
            return "";
        }

        // asc_burnable(LIST(en)): the propellant mass the engine can still burn
        public static double Burnable(Structure en)
        {
            double n = -1, mm = 0;
            foreach (var cr in Ls(G(G(en, "CONSUMEDRESOURCES"), "VALUES")))
            {
                double ratio = Adm.D(G(cr, "RATIO"));
                if (ratio > 0)
                {
                    double k = Adm.D(G(cr, "AMOUNT")) / ratio;
                    if (n < 0 || k < n) n = k;
                    mm += ratio * Adm.D(G(cr, "DENSITY"));
                }
            }
            return Math.Max(n, 0) * mm;
        }

        public static ListValue Watch(Lexicon asc, ListValue ext)
        {
            var ship = ext[0];
            double thr = Adm.D(ext[1]);
            var adOut = ext[2] as Lexicon;
            if (adOut == null) throw new Exception("adOut not a LEXICON");
            double floor = Adm.D(ext[3]), dt = Adm.D(ext[4]), pk = Adm.D(ext[5]), pt = Adm.D(ext[6]);
            var recs = Ls(K(K(asc, "eo") as Lexicon, "recs"));
            var alive = new HashSet<string>();
            foreach (var en in Ls(G(ship, "ENGINES"))) alive.Add(Adm.T(G(en, "UID")));
            bool live = false;
            foreach (Lexicon rc in recs)
            {
                if (!Adm.B(K(rc, "done")) && alive.Contains(Adm.T(K(rc, "uid"))) && !adOut.ContainsKey(K(rc, "k")) && !live)
                    live = Burnable(K(rc, "en")) > floor;
            }
            var tls = new double[recs.Count];
            var dones = new bool[recs.Count];
            var out_ = new ListValue();
            for (int i = 0; i < recs.Count; i++)
            {
                var rc = (Lexicon)recs[i];
                tls[i] = Adm.D(K(rc, "tl"));
                dones[i] = Adm.B(K(rc, "done"));
                if (dones[i]) continue;
                if (adOut.ContainsKey(K(rc, "k"))) { dones[i] = true; continue; }
                string why; double tl;
                if (!alive.Contains(Adm.T(K(rc, "uid"))))
                    why = Why(true, true, false, false, 0, 0, 0, 0, dt, pk, pt, out tl);
                else
                {
                    var en = K(rc, "en");
                    why = Why(live, false, Adm.B(G(en, "IGNITION")), Adm.B(G(en, "FLAMEOUT")), thr, Adm.D(G(en, "AVAILABLETHRUST")),
                        Adm.D(G(en, "THRUST")), tls[i], dt, pk, pt, out tl);
                }
                tls[i] = tl;
                if (why != "")
                {
                    dones[i] = true;
                    var hit = new ListValue(); hit.Add(K(rc, "k")); hit.Add(new StringValue(why)); out_.Add(hit);
                }
            }
            for (int i = 0; i < recs.Count; i++)     // the writes, after every read passed
            {
                var rc = (Lexicon)recs[i];
                rc[new StringValue("tl")] = ScalarValue.Create(tls[i]);
                rc[new StringValue("done")] = dones[i] ? BooleanValue.True : BooleanValue.False;
            }
            return out_;
        }
    }
}
