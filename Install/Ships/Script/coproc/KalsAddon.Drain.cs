// The CG dump valves' drain rate (ModuleResourceDrain "drain rate"), written by the coprocessor so it cannot throw into kOS.
//     ADDONS:KALS:SETDRAINRATE(rate)   every ModuleResourceDrain of shared.Vessel's parts gets drainRate = rate (percent, the
//                                      field's own unit), limited to the module's [minDrainRate, maxDrainRate]. Returns how many
//                                      valves were written, 0 when the vessel has none, -1 when nothing could be written (the
//                                      vessel is packed or not loaded: write again next tick; or every write threw).
// Why: kOS's SETFIELD on that control throws while the vessel unpacks (a read-only UI_Label for a moment; SAIL FAR run
// 20261128_004419, T1208) and kOS has no try. The module is matched by TYPE, never a part title (T1200 / T1204 locale lesson),
// and its public field is written directly, so no UI control stands in the way. The logic is in DrainCore.cs (System only).
using System;
using System.Collections.Generic;
using kOS.Safe.Encapsulation;
using kOS.Safe.Encapsulation.Suffixes;

namespace KalsCoproc
{
    public partial class KalsAddon
    {
        partial void RegisterDrain()
        {
            AddSuffix("SETDRAINRATE", new OneArgsSuffix<ScalarValue, ScalarValue>(r => ScalarValue.Create(DrainSet(shared.Vessel, r.GetDoubleValue()))));
        }

        sealed class DrainValve : IDrainValve
        {
            readonly ModuleResourceDrain m;
            public DrainValve(ModuleResourceDrain module) { m = module; }

            public float Min { get { return Bound(true); } }
            public float Max { get { return Bound(false); } }

            // the module's own limits; when they are unset (max <= min) the slider's range, else NaN (= no limit)
            float Bound(bool lo)
            {
                float a = m.minDrainRate, b = m.maxDrainRate;
                if (b > a && b > 0f) return lo ? a : b;
                try
                {
                    BaseField f = m.Fields["drainRate"];
                    var fr = f == null ? null : f.uiControlFlight as UI_FloatRange;
                    if (fr != null && fr.maxValue > fr.minValue) return lo ? fr.minValue : fr.maxValue;
                }
                catch (Exception) { }
                return float.NaN;
            }

            public void Write(float rate) { m.drainRate = rate; }
        }

        static int DrainSet(Vessel v, double rate)
        {
            try
            {
                if (v == null || !v.loaded || v.packed) return -1;
                var valves = new List<IDrainValve>();
                foreach (Part p in v.parts)
                    foreach (PartModule pm in p.Modules)
                    {
                        var md = pm as ModuleResourceDrain;
                        if (md != null) valves.Add(new DrainValve(md));
                    }
                return DrainCore.Apply(valves, (float)rate, false);
            }
            catch (Exception) { return -1; }
        }
    }
}
