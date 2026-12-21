// THE GUI SCALE (T1140). The display windows are laid out in 4K pixels (kOS GUI units are screen pixels); on a smaller screen
// they are too big. ONE scale S (< 1) is applied to every kOS GUI window except the HUD's: the window's OnGUI runs with
// GUI.matrix = scale(S), so the window, its widgets, its sprites and its text are drawn S times the size at S times the place.
// The scripts keep their 4K layout in a VIRTUAL screen of (Screen / S) pixels (lib_screen.ks SCR_VW / SCR_VH).
//   - kOS.Screen.GUIWindow.OnGUI (private): prefix sets GUI.matrix, the finalizer restores it. IMGUI maps the mouse through the
//     matrix itself, so the buttons, the drag and the popups work in the virtual pixels.
//   - kOS.Screen.RectExtensions.ScreenRect (static): kOS clamps each window to the screen rect (EnsureCompletelyVisible); while
//     a scaled window's OnGUI runs it answers the virtual screen, or a window could not leave the left (Screen) pixels.
//   - kOS.Screen.KOSManagedWindow.UpdateLogic / FocusClickLocationCheck / IsInsideMyExposedPortion: kOS compares the REAL mouse
//     position with each window's windowRect (the focus, the click-through input lock). For their duration every scaled window's
//     rect is the real on-screen rect (virtual x S), and is put back after.
//   - HUD windows (lib_hud hdBuild: ADDONS:KALS:GUINATIVE(window)) are left unscaled: their pixels are the screen's.
// S = 1 (3840x2160) runs no code at all: nothing is patched until a scale below 1 is asked for.
// Nothing here throws into kOS: on a failure the scale is dropped to 1 and ERR says why.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace KalsCoproc
{
    public static class GuiScale
    {
        public static double S = 1.0;               // asked (0.3 .. 1)
        public static string Error = "";
        static bool patched, patchTried;
        static float cur = 1f;                      // the scale in effect inside a scaled window's OnGUI (1 outside)
        static Matrix4x4 savedM;
        static FieldInfo fWidgets, fRect;
        static readonly HashSet<object> native = new HashSet<object>(new RefEq());           // GUIWidgets (kOS's Gui) left unscaled
        static readonly Dictionary<object, bool> wins = new Dictionary<object, bool>(new RefEq());   // GUIWindow -> drawn scaled
        static int depth;
        static readonly List<KeyValuePair<object, Rect>> saved = new List<KeyValuePair<object, Rect>>();
        public static int Scaled, Native;           // windows seen, for the log / STATE

        public static string Set(double s)
        {
            if (double.IsNaN(s) || s <= 0) s = 1;
            if (s > 1) s = 1;
            if (s < 0.3) s = 0.3;
            if (s >= 0.9999) { S = 1.0; return Error; }
            if (!patched) { string e = Patch(); if (e != "") { S = 1.0; return e; } }
            S = s;
            return "";
        }

        // a kOS Gui widget (GUIWidgets) the scale leaves alone (the HUD window)
        public static string MarkNative(object widget)
        {
            if (widget == null) return "no widget";
            native.Add(widget);
            return "";
        }

        public static string Patch()
        {
            if (patched) return "";
            if (patchTried) return Error == "" ? "the GUI scale patch failed" : Error;
            patchTried = true;
            try
            {
                const BindingFlags A = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                Type tGw = typeof(kOS.Screen.GUIWindow);
                Type tMw = typeof(kOS.Screen.KOSManagedWindow);
                fWidgets = tGw.GetField("widgets", A);
                fRect = tMw.GetField("windowRect", A);
                if (fWidgets == null) throw new Exception("GUIWindow has no 'widgets'");
                if (fRect == null) throw new Exception("KOSManagedWindow has no 'windowRect'");
                MethodInfo onGui = tGw.GetMethod("OnGUI", A);
                MethodInfo scr = typeof(kOS.Screen.RectExtensions).GetMethod("ScreenRect", A);
                MethodInfo ul = tMw.GetMethod("UpdateLogic", A);
                MethodInfo fc = tMw.GetMethod("FocusClickLocationCheck", A);
                MethodInfo ie = tMw.GetMethod("IsInsideMyExposedPortion", A);
                if (onGui == null) throw new Exception("GUIWindow has no OnGUI");
                if (scr == null) throw new Exception("no RectExtensions.ScreenRect");
                HarmonyApply(onGui, scr, new[] { ul, fc, ie });   // the only code that names HarmonyLib, in its own method (below)
                patched = true;
                return "";
            }
            catch (Exception ex) { Error = "patch: " + ex.GetType().Name + ": " + ex.Message; Say("not scaled (no Harmony?): " + Error); return Error; }
        }

        // THE HARMONY CALLS, ALONE IN A METHOD OF THEIR OWN (the reasoning for AudioGuard, RcsJets, Paint and KalsAddon.Rails too): Mono
        // JIT-compiles a method's whole body on its first call, and a body that names HarmonyLib's types throws (FileNotFoundException) when
        // GameData/000_Harmony is missing. In Patch() that would be outside Patch()'s own try (and Set()'s caller would get it); called from
        // inside the try, it lands in the catch above. NoInlining keeps the JIT from folding it back into Patch(). PadFrame.Patch() has the
        // same shape.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void HarmonyApply(MethodInfo onGui, MethodInfo scr, MethodInfo[] mouse)
        {
            var h = new HarmonyLib.Harmony("kals.guiscale");
            var pre = new HarmonyLib.HarmonyMethod(typeof(GuiScale).GetMethod("PreGui", BindingFlags.Static | BindingFlags.NonPublic));
            var fin = new HarmonyLib.HarmonyMethod(typeof(GuiScale).GetMethod("FinGui", BindingFlags.Static | BindingFlags.NonPublic));
            h.Patch(onGui, prefix: pre, finalizer: fin);
            h.Patch(scr, postfix: new HarmonyLib.HarmonyMethod(typeof(GuiScale).GetMethod("PostScreen", BindingFlags.Static | BindingFlags.NonPublic)));
            var enter = new HarmonyLib.HarmonyMethod(typeof(GuiScale).GetMethod("PreMouse", BindingFlags.Static | BindingFlags.NonPublic));
            var leave = new HarmonyLib.HarmonyMethod(typeof(GuiScale).GetMethod("FinMouse", BindingFlags.Static | BindingFlags.NonPublic));
            foreach (MethodInfo m in mouse)
                if (m != null) h.Patch(m, prefix: enter, finalizer: leave);
        }

        static void Say(string s) { try { Debug.Log("[KalsGuiScale] " + s); } catch (Exception) { } }

        // ---- GUIWindow.OnGUI
        static void PreGui(object __instance, ref bool __state)
        {
            __state = false;
            try
            {
                if (S >= 0.9999) return;
                bool nat = false;
                object w = fWidgets.GetValue(__instance);
                if (w != null && native.Contains(w)) nat = true;
                bool had;
                if (!wins.TryGetValue(__instance, out had)) { if (nat) Native++; else Scaled++; }
                wins[__instance] = !nat;
                if (nat) return;
                savedM = GUI.matrix;
                GUI.matrix = savedM * Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3((float)S, (float)S, 1f));
                cur = (float)S;
                __state = true;
            }
            catch (Exception ex) { Error = "OnGUI: " + ex.Message; S = 1.0; }
        }

        static Exception FinGui(bool __state, Exception __exception)
        {
            if (__state) { try { GUI.matrix = savedM; } catch (Exception) { } cur = 1f; }
            return __exception;
        }

        // ---- RectExtensions.ScreenRect: the virtual screen while a scaled window is drawn
        static void PostScreen(ref Rect __result)
        {
            if (cur < 0.9999f && cur > 0.01f)
                __result = new Rect(__result.x / cur, __result.y / cur, __result.width / cur, __result.height / cur);
        }

        // ---- the mouse logic: the scaled windows' rects are real pixels meanwhile
        static void PreMouse()
        {
            try
            {
                if (depth++ != 0 || S >= 0.9999) return;
                saved.Clear();
                var dead = new List<object>();
                foreach (var kv in wins)
                {
                    var uo = kv.Key as UnityEngine.Object;
                    if (uo == null) { dead.Add(kv.Key); continue; }
                    if (!kv.Value) continue;
                    Rect r = (Rect)fRect.GetValue(kv.Key);
                    saved.Add(new KeyValuePair<object, Rect>(kv.Key, r));
                    float s = (float)S;
                    fRect.SetValue(kv.Key, new Rect(r.x * s, r.y * s, r.width * s, r.height * s));
                }
                foreach (object d in dead) wins.Remove(d);
            }
            catch (Exception ex) { Error = "mouse: " + ex.Message; }
        }

        static Exception FinMouse(Exception __exception)
        {
            try
            {
                if (--depth == 0)
                {
                    foreach (var kv in saved) fRect.SetValue(kv.Key, kv.Value);
                    saved.Clear();
                }
            }
            catch (Exception) { depth = 0; }
            return __exception;
        }

        public static string State()
        {
            return "S=" + S.ToString("0.###") + " patched=" + patched + " scaledWindows=" + Scaled + " nativeWindows=" + Native
                + " known=" + wins.Count + (Error != "" ? " err=" + Error : "");
        }
    }
}
