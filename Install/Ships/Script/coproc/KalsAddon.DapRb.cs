// T1299 (the owner's K435, T1297 fix B): an elevon's MEASURED position for the DAP's stuck-surface feed-forward (Dap.cs ffTick).
// The surface's own actuator, in the units the DAP writes (deg; Dap.cs applies FAR_DSIGN):
//   stock  ModuleControlSurface.currentDeployAngle: where KSP's actuator has moved the deploy angle (40 deg/s on the elevons),
//          the angle that turns the surface's transform. The DAP writes "deploy angle" (deployAngle), the actuator's target.
//   FAR    FARControllableSurface.AoAcurrentFlap (by reflection: FAR is never referenced): the flap deflection FAR has moved
//          to, whose target is maxdeflectFlap ("flp/splr dflct", the field the DAP writes) x flapLocation x flapDeflectionLevel / 3
//          (FAR's AoAOffsetFromFlapDeflection): the read-back is AoAcurrentFlap / (flapLocation x level / 3), in the field's units.
// Nothing here knows a failure: a frozen surface is found only because its actuator does not reach the command.
// NaN = no reading (no part, an unknown module, FAR's fields not found, a zero flap gain): Dap.cs treats it as no data.
using System;
using System.Reflection;
using kOS.Safe.Encapsulation;

namespace KalsCoproc
{
    public partial class KalsAddon
    {
        static FieldInfo rbPmf;            // kOS PartModuleFields.partModule
        static bool rbFarInit;
        static FieldInfo rbFarCur, rbFarLoc, rbFarLvl;

        static double ElvReadBack(Structure s)
        {
            var pmf = s as kOS.Suffixed.PartModuleField.PartModuleFields;
            if (pmf == null) return double.NaN;
            if (rbPmf == null)
            {
                for (Type t = typeof(kOS.Suffixed.PartModuleField.PartModuleFields); t != null && rbPmf == null; t = t.BaseType)
                    rbPmf = t.GetField("partModule", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
                if (rbPmf == null) return double.NaN;
            }
            PartModule pm = rbPmf.GetValue(pmf) as PartModule;
            if (pm == null || pm.part == null) return double.NaN;
            ModuleControlSurface cs = pm as ModuleControlSurface;
            if (cs != null) return cs.currentDeployAngle;
            if (pm.moduleName != "FARControllableSurface") return double.NaN;
            if (!rbFarInit)
            {
                rbFarInit = true;
                BindingFlags bf = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                Type t = pm.GetType();
                rbFarCur = t.GetField("AoAcurrentFlap", bf); rbFarLoc = t.GetField("flapLocation", bf); rbFarLvl = t.GetField("flapDeflectionLevel", bf);
            }
            if (rbFarCur == null || rbFarLoc == null || rbFarLvl == null) return double.NaN;
            double cur = Convert.ToDouble(rbFarCur.GetValue(pm));
            double g = Convert.ToDouble(rbFarLoc.GetValue(pm)) * Convert.ToDouble(rbFarLvl.GetValue(pm)) / 3.0;
            if (Math.Abs(g) < 1e-6) return double.NaN;
            return cur / g;
        }
    }
}
