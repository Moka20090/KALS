// T1346 (the owner's K484, T1340 option A): the elevons' MEASURED fly-by-wire deflections for the entry / GRTLS DAP's follow
// re-mix (Grd.cs fwTick). Each tick: LIST of the 4 elevons (parts whose name holds "elevon", as lib_dap's dapFindSurfs),
// each as its position about the CoM (world axes, kOS's PART:POSITION), the control deflection its own actuator has moved to,
// and its lift weight (stock ModuleLiftingSurface.deflectionLiftCoeff; FAR: the wing model's area S; 0 = not read):
//   stock  ModuleControlSurface.deflection (non-public, by reflection): the fly-by-wire deflection, deg
//   FAR    FARControllableSurface.AoAcurrentControl (by reflection: FAR is never referenced)
// Only the motion is used (Grd.cs compares each one's range with its mate's), so the sign and the units do not matter.
// Nothing here knows a failure: a frozen surface is found only because its actuator does not move while its mate does.
// null = no reading (no vessel, a module or field not found, a part gone): Grd.cs then writes the loops' inputs unchanged.
using System;
using System.Collections.Generic;
using System.Reflection;

namespace KalsCoproc
{
    public partial class KalsAddon
    {
        static FieldInfo fwStockF, fwFarF, fwFarS;
        static bool fwStockInit, fwFarInit;
        Vessel fwVes;
        int fwParts = -1;
        readonly List<PartModule> fwMods = new List<PartModule>();

        static FieldInfo fwField(Type t, string n)
        {
            for (; t != null; t = t.BaseType)
            {
                FieldInfo f = t.GetField(n, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                if (f != null) return f;
            }
            return null;
        }

        static double fwRead(PartModule pm)
        {
            if (pm is ModuleControlSurface)
            {
                if (!fwStockInit) { fwStockInit = true; fwStockF = fwField(typeof(ModuleControlSurface), "deflection"); }
                if (fwStockF == null) return double.NaN;
                return Convert.ToDouble(fwStockF.GetValue(pm));
            }
            if (!fwFarInit) { fwFarInit = true; fwFarF = fwField(pm.GetType(), "AoAcurrentControl"); fwFarS = fwField(pm.GetType(), "S"); }
            if (fwFarF == null) return double.NaN;
            return Convert.ToDouble(fwFarF.GetValue(pm));
        }

        static double fwWeight(PartModule pm)
        {
            var ls = pm as ModuleLiftingSurface;
            if (ls != null) return ls.deflectionLiftCoeff;
            if (fwFarS == null) return 0;
            try { return Convert.ToDouble(fwFarS.GetValue(pm)); } catch (Exception) { return 0; }
        }

        double[] ElvFbwRead()
        {
            Vessel v = shared != null ? shared.Vessel : null;
            if (v == null || v.parts == null) return null;
            if (v != fwVes || v.parts.Count != fwParts)
            {
                fwVes = v; fwParts = v.parts.Count; fwMods.Clear();
                foreach (Part p in v.parts)
                {
                    if (p == null || p.name == null || !p.name.ToLowerInvariant().Contains("elevon")) continue;
                    PartModule pick = null;
                    foreach (PartModule m in p.Modules)
                    {
                        if (m.moduleName == "FARControllableSurface") { pick = m; break; }
                        if (pick == null && m is ModuleControlSurface) pick = m;
                    }
                    if (pick != null) fwMods.Add(pick);
                }
            }
            int n = fwMods.Count;
            if (n == 0) return null;
            var o = new double[5 * n];
            Vector3d c = v.CoMD;
            for (int i = 0; i < n; i++)
            {
                PartModule pm = fwMods[i];
                if (pm == null || pm.part == null || pm.part.vessel != v) { fwVes = null; return null; }
                Vector3d d = (Vector3d)pm.part.transform.position - c;
                o[5 * i] = d.x; o[5 * i + 1] = d.y; o[5 * i + 2] = d.z;
                o[5 * i + 3] = fwRead(pm);
                o[5 * i + 4] = fwWeight(pm);
            }
            return o;
        }
    }
}
