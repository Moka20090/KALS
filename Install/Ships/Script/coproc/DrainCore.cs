// T1209: THE CG DUMP VALVE'S RATE, written without ever throwing. Only System types here (the offline test compiles this
// file as it is); KalsAddon.Drain.cs wraps each ModuleResourceDrain in an IDrainValve.
// Why: kOS's SETFIELD on a ModuleResourceDrain "drain rate" throws KOSInvalidFieldValueException while the vessel unpacks
// (the control is a read-only UI_Label for that moment) and kOS has no try, so the script cannot guard it (SAIL FAR run
// 20261128_004419). The coprocessor writes the module's own field, which has no UI control in the way.
using System;
using System.Collections.Generic;

namespace KalsCoproc
{
    public interface IDrainValve
    {
        float Min { get; }          // the valve's lowest rate (<= 0 or NaN = not known)
        float Max { get; }          // the valve's highest rate (<= Min or NaN = not known)
        void Write(float rate);     // may throw: Apply catches it
    }

    public static class DrainCore
    {
        // rate limited to [min, max]; a bound that is not known (NaN, max <= min) is ignored, never below 0
        public static float Clamp(float rate, float min, float max)
        {
            if (float.IsNaN(rate) || float.IsInfinity(rate)) return float.NaN;
            bool known = !float.IsNaN(min) && !float.IsNaN(max) && !float.IsInfinity(max) && max > min && max > 0f;
            if (known) { if (rate < min) rate = min; if (rate > max) rate = max; }
            if (rate < 0f) rate = 0f;
            return rate;
        }

        // Writes rate to every valve. -1 = nothing written: the vessel is packed / not loaded, the rate is not a number, or
        // every valve that was tried threw. Otherwise the count of valves written (0 = the vessel has none). Never throws.
        public static int Apply(IEnumerable<IDrainValve> valves, float rate, bool packedOrUnloaded)
        {
            if (packedOrUnloaded || valves == null) return -1;
            if (float.IsNaN(rate) || float.IsInfinity(rate)) return -1;
            int tried = 0, written = 0;
            try
            {
                foreach (IDrainValve v in valves)
                {
                    tried++;
                    try
                    {
                        float r = Clamp(rate, v.Min, v.Max);
                        if (float.IsNaN(r)) continue;
                        v.Write(r);
                        written++;
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { return written > 0 ? written : -1; }
            return tried > 0 && written == 0 ? -1 : written;
        }
    }
}
