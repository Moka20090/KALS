// The game's real screen, ADDONS:KALS (T1126, the owner's T1124: the HUD was drawn for 3840x2160 on a 1920x1080 window).
//     ADDONS:KALS:SCREEN -> LIST(width, height, fullscreen 1 / 0, KSP UI scale)
//         width, height: UnityEngine.Screen.width / .height in pixels: the game window's drawing area when windowed, the
//         display's mode when fullscreen. The same pixels the kOS GUI and the HUD's IMGUI window are placed in. KSP's UI
//         scale is a uGUI canvas factor and does not enter them (the fourth number is only reported, for the log).
//         On any failure the list is LIST(0, 0, 0, 0) (lib_screen.ks then falls back to display.txt). Never throws into kOS.
// lib_screen.ks reads it once when a program loads it: the size of the screen the displays are drawn for comes from the
// game, display.txt is only the fallback for a DLL without this suffix.
// Needs in KalsAddon.cs: `partial void RegisterScreen();` and the call `RegisterScreen();`.
using System;
using kOS.Safe.Encapsulation;
using kOS.Safe.Encapsulation.Suffixes;
using UnityEngine;

namespace KalsCoproc
{
    public partial class KalsAddon
    {
        partial void RegisterScreen()
        {
            AddSuffix("SCREEN", new Suffix<ListValue>(ScreenInfo));
        }

        static ListValue ScreenInfo()
        {
            double w = 0, h = 0, fs = 0, ui = 0;
            try
            {
                w = Screen.width;
                h = Screen.height;
                fs = Screen.fullScreen ? 1 : 0;
            }
            catch (Exception) { w = 0; h = 0; fs = 0; }
            try { ui = GameSettings.UI_SCALE; } catch (Exception) { ui = 0; }
            var l = new ListValue();
            l.Add(ScalarValue.Create(w));
            l.Add(ScalarValue.Create(h));
            l.Add(ScalarValue.Create(fs));
            l.Add(ScalarValue.Create(ui));
            return l;
        }
    }
}
