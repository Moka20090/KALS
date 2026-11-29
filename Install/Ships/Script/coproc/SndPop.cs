// T1198: THE KOS PROCESSOR'S PROGRAM ENDS (the script finished, Ctrl+C in the terminal, a reboot) -> a callback.
// kOS pops the program context in all three cases (CPU.PopContext) and calls every registered IPopContextNotifyee; the
// sound code stops the sounds the processor started from there, because no kOS code runs after a break and so a script-side
// SNDSTOP never happens. Only kOS.Safe types here (the offline VM test compiles this file as it is).
// kOS keeps a notifyee by weak reference: the owner must hold this object. OnPopContext returns TRUE = stay registered.
// A reboot (CPU.Boot) clears the contexts WITHOUT notifying (checked offline), so KalsSndOwner also remembers the program context
// the sound was started in; Gone() (polled by KalsSnd.Poll) is true once the processor's current context is another object.
using System;

namespace KalsCoproc
{
    public class KalsPopStop : kOS.Safe.Execution.IPopContextNotifyee
    {
        readonly Action stop;
        public KalsPopStop(Action onPop) { stop = onPop; }

        public bool OnPopContext(kOS.Safe.Execution.IProgramContext context)
        {
            try { if (stop != null) stop(); } catch (Exception) { }
            return true;
        }
    }

    // one per kOS processor (its KalsAddon): the CPU, the context its latest sound started in, and the pop notifyee kept alive
    public class KalsSndOwner
    {
        readonly kOS.Safe.Execution.ICpu cpu;
        readonly KalsPopStop pop;
        object ctx;

        public KalsSndOwner(kOS.Safe.Execution.ICpu c, Action onPop)
        {
            cpu = c;
            pop = new KalsPopStop(onPop);
            cpu.AddPopContextNotifyee(pop);
        }

        public void Stamp() { ctx = cpu.GetCurrentContext(); }

        // true when the context the sound started in is no longer the processor's current one (program ended, break, reboot)
        public bool Gone()
        {
            try { return ctx != null && !ReferenceEquals(ctx, cpu.GetCurrentContext()); }
            catch (Exception) { return false; }
        }
    }
}
