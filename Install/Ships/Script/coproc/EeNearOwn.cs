// T1232: WHO HOLDS THE EE CAM'S NEAR CLIP (the owner K73: "Yes", the addon puts it back by itself). ADDONS:KALS:EENEAR(m > 0) from a
// kOS program holds the near clip at m metres; the program that asked is remembered (its kOS processor's KalsSndOwner, SndPop.cs, the
// T1198 mechanism): when kOS pops that program's context (the program ended, Ctrl+C in the terminal) the hold is dropped at once, and
// a reboot, which pops nothing, is caught by Poll() (EeNear.Apply calls it once per frame): the processor's current context is no
// longer the one the hold was asked in. An explicit EENEAR(0) drops it as before. A hold asked by one processor is not dropped by
// the end of another processor's program. Only System and the kOS.Safe types here: the offline VM test compiles this file as it is.
using System;

namespace KalsCoproc
{
    public static class EeNearState
    {
        public static float Want;                    // the near clip plane asked for, m; 0 = off (the stock one)
        static KalsSndOwner owner;                   // the processor + program context that asked (null = none / asked without one)

        // The kOS call: m <= 0 (or NaN) = off; else m clamped to 0.005 .. 1 m. own = the asking processor's owner (may be null).
        public static float Ask(double m, KalsSndOwner own)
        {
            if (double.IsNaN(m) || m <= 0) { Want = 0f; owner = null; }
            else
            {
                Want = (float)Math.Max(0.005, Math.Min(1.0, m));
                owner = own;
                if (own != null) own.Stamp();
            }
            return Want;
        }

        // The pop callback of a processor: drop the hold when that processor's program asked for it
        public static void StopOwned(KalsSndOwner own)
        {
            if (own != null && owner != null && ReferenceEquals(owner, own)) { Want = 0f; owner = null; }
        }

        // Once per frame: a reboot clears the program contexts without a pop notice, so drop the hold when its context is gone
        public static bool Poll()
        {
            if (owner != null && owner.Gone()) { Want = 0f; owner = null; return true; }
            return false;
        }

        public static void Reset() { Want = 0f; owner = null; }
    }
}
