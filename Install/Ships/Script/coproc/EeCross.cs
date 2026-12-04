// A plain white cross at the screen centre while the
// EE CAM view is on. Each arm's total length = 10 % of Screen.width (horizontal and vertical the same), 2 px thick, no fill, no text.
// kOS side (arm_body.ks, the EE CAM on / off): ADDONS:KALS:EECROSS(1) / (0) -> KalsAddon.Paint.cs's suffix sets EeCross.On.
// The OnGUI runs on the Repaint event only (the frame's own draw; no layout cost).
// T1127 (the owner: "The end effector looks clipped"): the same view's NEAR CLIP PLANE. KSP's flight camera (Camera 00) clips
// everything nearer than camera00DefaultNearClipPlane = 0.21 m, and the whole LEE housing the EE CAM sees is nearer than that
// (ht_C1_LEE.mu: the nearest surface in the picture is 0.082 .. 0.100 m along the boresight, the dev tools),
// so only its far rim was drawn and the sky showed through the rest. kOS side (arm_body.ks): ADDONS:KALS:EENEAR(m) holds the near
// clip at m metres (0 = the stock value back) while the EE CAM view is on; kOS StockCamera has no near-clip suffix and its own
// restore (ENABLED FALSE) sets the near clip it read when it took the camera, so EENEAR(m) is sent AFTER the camera is taken.
// The FOV is not touched.
// T1232: the hold is dropped by the addon itself when the kOS program that asked ends, is broken (Ctrl+C) or the processor reboots
// (EeNearOwn.cs, the T1198 pop mechanism); an explicit EENEAR(0) still works.
using System;
using System.Reflection;
using UnityEngine;

namespace KalsCoproc
{
    public static class EeCross
    {
        public static bool On;
    }

    public static class EeNear
    {
        // the near clip plane asked for, m; 0 = off (the stock one). T1232: kept in EeNearState with the asking program
        public static float Want { get { return EeNearState.Want; } set { if (value <= 0f) EeNearState.Reset(); else EeNearState.Want = value; } }
        static bool held;                            // the camera carries Want now (orig below is what to give back)
        static float orig;
        static bool refused;
        static readonly FieldInfo DefF = typeof(FlightCamera).GetField("camera00DefaultNearClipPlane",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        static void Log(string s) { Debug.Log("[KalsEeNear] " + s); }

        // The kOS call: m <= 0 (or NaN) = off; else m clamped to 0.005 .. 1 m. Returns what is asked now.
        public static float Ask(double m, KalsSndOwner own = null) { return EeNearState.Ask(m, own); }

        // Camera.onPreCull: the last word before a camera draws (after KSP's own LateUpdate), so a stock reassignment cannot undo it.
        public static void Apply(Camera c)
        {
            if (Want <= 0f && !held) { return; }
            FlightCamera fc = FlightCamera.fetch;
            if (fc == null || c == null || c != fc.mainCamera) { return; }
            EeNearState.Poll();                       // T1232: the asking program's context is gone (reboot) -> Want is 0 now
            if (Want > 0f)
            {
                if (!held)
                {
                    float cur = c.nearClipPlane;
                    if (cur > 5f)   // not the near camera: leave it alone
                    {
                        if (!refused) { refused = true; Log("refused: the main flight camera's near clip is " + cur.ToString("F3") + " m, not the near camera's"); }
                        return;
                    }
                    orig = cur;
                    try { if (DefF != null) orig = Convert.ToSingle(DefF.GetValue(fc)); } catch (Exception) { orig = cur; }
                    held = true;
                    Log("EE CAM near clip " + cur.ToString("F3") + " -> " + Want.ToString("F3") + " m (camera '" + c.name
                        + "', stock default " + orig.ToString("F3") + " m, field " + (DefF != null ? "found" : "missing") + ")");
                }
                try
                {
                    if (DefF != null && Math.Abs(Convert.ToSingle(DefF.GetValue(fc)) - Want) > 1e-6f)
                        DefF.SetValue(fc, Convert.ChangeType(Want, DefF.FieldType));
                }
                catch (Exception) { }
                if (c.nearClipPlane != Want) { c.nearClipPlane = Want; }
            }
            else if (held)
            {
                held = false;
                try { if (DefF != null) DefF.SetValue(fc, Convert.ChangeType(orig, DefF.FieldType)); } catch (Exception) { }
                c.nearClipPlane = orig;
                Log("EE CAM near clip back to " + orig.ToString("F3") + " m");
            }
        }

        // The flight scene went away (its camera with it): nothing to give back.
        public static void Reset() { Want = 0f; held = false; refused = false; }
    }

    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class EeCrossGui : MonoBehaviour
    {
        // T1022: the cross belongs to one flight view. This addon is made again in every flight scene (a revert, a load),
        // so a new one starts with the cross off; a vessel change and the addon going away turn it off too (the kOS side
        // only sends EECROSS(0) on its own camera exits, and a revert kills the script before that).
        void Awake() { EeCross.On = false; EeNear.Reset(); }
        void Start()
        {
            try { GameEvents.onVesselChange.Add(OnVesselChange); } catch (Exception) { }
            try { Camera.onPreCull += EeNear.Apply; } catch (Exception) { }   // T1127
        }
        void OnDestroy()
        {
            EeCross.On = false;
            try { Camera.onPreCull -= EeNear.Apply; } catch (Exception) { }
            EeNear.Reset();
            try { GameEvents.onVesselChange.Remove(OnVesselChange); } catch (Exception) { }
        }
        void OnVesselChange(Vessel v) { EeCross.On = false; EeNear.Want = 0f; }   // T1127: the camera gives the near clip back at its next draw
        void OnGUI()
        {
            try
            {
                if (!EeCross.On) { return; }
                if (Event.current == null || Event.current.type != EventType.Repaint) { return; }
                float len = Screen.width * 0.10f;   // the total length of each arm
                const float th = 2f;                  // the stroke, px
                float cx = Screen.width / 2f;
                float cy = Screen.height / 2f;
                GUI.color = Color.white;
                GUI.DrawTexture(new Rect(cx - len / 2f, cy - th / 2f, len, th), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(cx - th / 2f, cy - len / 2f, th, len), Texture2D.whiteTexture);
            }
            catch (Exception) { }
        }
    }
}
