// The game reads of lib_ascdisp.ks's adCsIn, done here (T1368): ADDRAWS(asc, ext) builds the same input list ADDRAW takes
// (Ad.cs reads it by index) from kOS's own structures, so every value is the one kOS's code reads (SHIP:VELOCITY:SURFACE:MAG,
// en:THRUST, ... through each structure's GetSuffix) but costs no kOS instruction. kOS passes only what C# cannot reach:
//   ext = LIST(now, SHIP, hasRl, vh, vl, site1, site2, site3, bu, dtp, LIST(G0, ATMTOKPA))
//   now = TIME:SECONDS, hasRl/vh/vl = the RTLS reads (asc_rtls_*; FALSE, 0, 0 with no rl), siteN = asc_abr_site(N, vi)
//   (or "" with no asc["abr"]), bu = asc_burnable (odd updates, 0 otherwise), dtp = asc_rtls_dt_pitch (odd updates with rl).
// The layout built (index: what) is adCsIn's: 0 now, 1 VREL, 2 VI, 3 H, 4 HDOT, 5 mass, 6 q, 7 G0, 8 ATMTOKPA, 9 SRB thrust sum,
// 10 SRB peak sum, 11 SSME + OMS thrust, 12 hasRl, 13 vh, 14 vl, 15-17 facing fore / top / star, 18 has steering target,
// 19-20 its fore / top, 21-23 sites, 24 the page's own list (even: engines; odd: apo, peri, surface velocity, bu, dtp).
// adPk (each SRB's peak thrust by UID) is the kOS global, written here as adState wrote it.
using System;
using System.Collections.Generic;
using kOS.Safe.Encapsulation;

namespace KalsCoproc
{
    public static class AdIn
    {
        static Structure G(Structure s, string n)
        {
            if (s == null) throw new Exception("null before " + n);
            var r = s.GetSuffix(n);
            if (r == null || r.Value == null) throw new Exception("no suffix " + n);
            return r.Value;
        }
        static Structure K(Lexicon x, string k) { return x[new StringValue(k)]; }
        static bool Has(Lexicon x, string k) { return x.ContainsKey(new StringValue(k)); }
        static ListValue Ls(Structure s) { var l = s as ListValue; if (l == null) throw new Exception("not a LIST"); return l; }

        public static ListValue Build(AdEnv env, Lexicon asc, ListValue ext)
        {
            var pkx = env.Raw("adPk") as Lexicon;
            if (pkx == null) throw new Exception("adPk not a LEXICON");
            var adIds = env.Raw("adIds") as Lexicon;
            if (adIds == null) throw new Exception("adIds not a LEXICON");
            return Build(pkx, adIds, Adm.D(env.G("adCyc")), asc, ext);
        }

        public static ListValue Build(Lexicon pkx, Lexicon adIds, double adCyc, Lexicon asc, ListValue ext)
        {
            double now = Adm.D(ext[0]);
            Structure ship = ext[1];
            var k0 = Ls(ext[10]);
            string ph = Adm.T(K(asc, "phase"));
            bool s1 = Adm.SEq(ph, "PAD") || Adm.SEq(ph, "STAGE1");
            var inp = new ListValue();
            var vel = G(ship, "VELOCITY");
            inp.Add(ext[0]);
            inp.Add(G(G(vel, "SURFACE"), "MAG"));
            inp.Add(G(G(vel, "ORBIT"), "MAG"));
            inp.Add(G(ship, "ALTITUDE"));
            inp.Add(G(ship, "VERTICALSPEED"));
            inp.Add(G(ship, "MASS"));
            inp.Add(G(ship, "DYNAMICPRESSURE"));
            inp.Add(k0[0]);
            inp.Add(k0[1]);

            var ssme = Ls(K(asc, "ssme"));
            double fs = 0, pk = 0;
            if (s1)
            {
                foreach (var en in Ls(K(asc, "srbs")))
                {
                    double f = Adm.D(G(en, "THRUST"));
                    fs += f;
                    var uid = G(en, "UID");
                    if (!pkx.ContainsKey(uid)) pkx[uid] = ScalarValue.Create(f);
                    if (f > Adm.D(pkx[uid])) pkx[uid] = ScalarValue.Create(f);
                    pk += Adm.D(pkx[uid]);
                }
            }
            double fl = 0;
            foreach (var en in ssme) fl += Adm.D(G(en, "THRUST"));
            if (Has(asc, "oms")) foreach (var en in Ls(K(asc, "oms"))) fl += Adm.D(G(en, "THRUST"));
            inp.Add(ScalarValue.Create(fs)); inp.Add(ScalarValue.Create(pk)); inp.Add(ScalarValue.Create(fl));

            inp.Add(ext[2]); inp.Add(ext[3]); inp.Add(ext[4]);

            var fc = G(ship, "FACING");
            inp.Add(G(fc, "FOREVECTOR")); inp.Add(G(fc, "TOPVECTOR")); inp.Add(G(fc, "STARVECTOR"));
            if (Has(asc, "dir"))
            {
                var tg = K(asc, "dir");
                inp.Add(BooleanValue.True); inp.Add(G(tg, "FOREVECTOR")); inp.Add(G(tg, "TOPVECTOR"));
            }
            else { inp.Add(BooleanValue.False); inp.Add(ScalarValue.Create(0)); inp.Add(ScalarValue.Create(0)); }
            inp.Add(ext[5]); inp.Add(ext[6]); inp.Add(ext[7]);

            var pg = new ListValue();
            if (Adm.Mod(adCyc, 2) == 0)
            {
                foreach (var k in new[] { "L", "C", "R" })
                {
                    var e = new ListValue();
                    if (Has(adIds, k))
                    {
                        var en = K(adIds, k);
                        e.Add(BooleanValue.True); e.Add(G(en, "IGNITION")); e.Add(G(en, "FLAMEOUT"));
                        e.Add(G(en, "AVAILABLETHRUST")); e.Add(G(en, "THRUST"));
                    }
                    else e.Add(BooleanValue.False);
                    pg.Add(e);
                }
                foreach (var k in new[] { "SL", "SR" })
                {
                    var e = new ListValue();
                    if (s1 && Has(adIds, k))
                    {
                        var en = K(adIds, k);
                        var uid = G(en, "UID");
                        Structure p = ScalarValue.Create(0);
                        if (pkx.ContainsKey(uid)) p = pkx[uid];
                        e.Add(BooleanValue.True); e.Add(p); e.Add(G(en, "THRUST"));
                    }
                    else e.Add(BooleanValue.False);
                    pg.Add(e);
                }
                var crl = new ListValue();
                bool gb = false;
                if (ssme.Count > 0)
                {
                    var e0 = ssme[0];
                    foreach (var cr in Ls(G(G(e0, "CONSUMEDRESOURCES"), "VALUES")))
                    { crl.Add(G(cr, "NAME")); crl.Add(G(cr, "AMOUNT")); crl.Add(G(cr, "CAPACITY")); }
                    if (Adm.B(G(e0, "HASGIMBAL"))) { if (Adm.B(G(G(e0, "GIMBAL"), "LOCK"))) gb = true; }
                }
                pg.Add(crl);
                var lf = new ListValue();
                foreach (var rs in Ls(G(ship, "RESOURCES")))
                    if (string.Equals(Adm.T(G(rs, "NAME")), "LiquidFuel", StringComparison.OrdinalIgnoreCase))
                    { lf.Add(G(rs, "AMOUNT")); lf.Add(G(rs, "CAPACITY")); }
                pg.Add(lf);
                pg.Add(gb ? BooleanValue.True : BooleanValue.False);
            }
            else
            {
                pg.Add(G(ship, "APOAPSIS")); pg.Add(G(ship, "PERIAPSIS")); pg.Add(G(vel, "SURFACE"));
                pg.Add(ext[8]); pg.Add(ext[9]);
            }
            inp.Add(pg);
            return inp;
        }
    }
}
