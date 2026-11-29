// The GUI scale, ADDONS:KALS (T1140; GuiScale.cs). The displays are laid out in 4K pixels; on a smaller screen every kOS GUI window
// except the HUD's is drawn scaled (GUI.matrix) and the scripts lay out a virtual screen (lib_screen.ks SCR_VW / SCR_VH).
//     ADDONS:KALS:GUISCALE(s)    -> "" when the scale s (0.3 .. 1) is set, else why not (1 = no scaling, nothing patched)
//     ADDONS:KALS:GUINATIVE(gui) -> "" ; the Gui (lib_hud's HUD window) is left unscaled, its pixels are the screen's
//     ADDONS:KALS:GUISTATE       -> one line for the log: scale, patched, windows seen, the last error
// Needs in KalsAddon.cs: `partial void RegisterGuiScale();` and the call `RegisterGuiScale();`.
using System;
using kOS.Safe.Encapsulation;
using kOS.Safe.Encapsulation.Suffixes;

namespace KalsCoproc
{
    public partial class KalsAddon
    {
        partial void RegisterGuiScale()
        {
            AddSuffix("GUISCALE", new OneArgsSuffix<StringValue, ScalarValue>(s => Str(GuiScale.Set(s.GetDoubleValue()))));
            AddSuffix("GUINATIVE", new OneArgsSuffix<StringValue, Structure>(w => Str(GuiScale.MarkNative(w))));
            AddSuffix("GUISTATE", new Suffix<StringValue>(() => Str(GuiScale.State())));
        }
    }
}
