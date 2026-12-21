// THE RCS JETS OF THE VESSEL: the part models' thrusters mapped to the real pods / manifolds / directions (RcsMap.cs, the pure part), and the
// HOLD that takes jets out of fire for the failures (FailEnforce.RcsPass):
//   HOW A JET IS TAKEN OUT: the lists are NEVER touched now. A held jet's thruster GameObject is
//   SetActive(false): ModuleRCS.FixedUpdate skips a thruster that is not activeInHierarchy (thrustForces[i] stays 0, no force, no FX power), and its plume
//   (a child of the thruster) is hidden. The list, thrustForces and the thrusterFX stay whole and in step, so Waterfall / the stock FX keep their indices.
//   RCS 01 manifold valves closed    the group's jets are held (inactive)
//   RCS 02 thrust low                a ModuleRCS has ONE thrust limit for all its jets and the pods share modules (the aft fuselage's 3 modules hold both
//                                    pods' 24 jets), so a pod / manifold cannot be capped by the module's limit: the group's jets are let fire on a duty
//                                    of the ticks (RcsMap.DutyStep: 50 % = every other physics tick, 75 % = three in four), the impulse the cap gives.
//                                    The duty is applied by a Harmony prefix on ModuleRCS.FixedUpdate (Pre), at the START of the module's tick: Hold
//                                    (FailVessel.FixedUpdate, no fixed order against the modules') switching the thruster AFTER the module's FixedUpdate cut
//                                    the plume of every firing tick before the render (FxOff + SetActive(false)): THRUST LOW jets showed no plume at all.
//   RCS 04 stuck off                 the one jet is held; stuck ON is FailEnforce.JetOn (the force ModuleRCS itself would apply)
//   RCS 04 stuck ON, the picture     T1244: JetOn's force never lit the jet (ModuleRCS did not fire it: thrustForces[i] 0, no plume, nothing for Waterfall),
//                                    so the jets JetOn fires are listed each tick (LitBegin / LitAdd) and a Harmony POSTFIX on ModuleRCS.FixedUpdate sets their
//                                    thrustForces and runs the module's own UpdatePowerFX AFTER the module's tick (which zeroed / switched them off). No force is added.
// STATELESS: every tick each jet is made what the standing failures say; the jets WE deactivated are the set `deact` (a jet the model itself ships inactive is
// never touched), so a jet two entries hold (RCS 01 L MANIFOLD 3 + RCS 04 L3D stuck off) stays down until BOTH are gone, and a
// released failure gives its jets back.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace KalsCoproc
{
    public sealed class RcsJets
    {
        public sealed class Jet
        {
            public char Pod, Dir;
            public int Man;
            public string Name;
            public Part Part;
            public ModuleRCS Mod;
            public int ModIdx, JetIdx;          // the part's n-th ModuleRCS, the place in its WHOLE list
            public Transform Tr;
        }

        readonly HashSet<Transform> deact = new HashSet<Transform>();       // the thrusters this class deactivated (to give back)
        readonly Dictionary<Transform, float> acc = new Dictionary<Transform, float>();
        readonly HashSet<Transform> off = new HashSet<Transform>();        // the jets the failures hold OFF now (not the duty's off ticks): what the page counts
        // The duty jets' word for the module's next tick (jet -> fires), applied by Pre() at the start of each ModuleRCS.FixedUpdate
        readonly Dictionary<Transform, bool> duty = new Dictionary<Transform, bool>();
        static readonly Dictionary<ModuleRCS, RcsJets> owner = new Dictionary<ModuleRCS, RcsJets>();
        static bool pfTried, pfOk;
        public static string PreError = "";
        List<Jet> jets = new List<Jet>();
        Vessel built;
        int builtParts = -1;
        public string MapText = "";

        public bool Active { get { return deact.Count > 0 || acc.Count > 0 || lit.Count > 0; } }

        // ---- T1244: A STUCK-ON JET LOOKS FIRED
        sealed class LitJet { public int Idx; public float Force; }
        readonly Dictionary<ModuleRCS, List<LitJet>> lit = new Dictionary<ModuleRCS, List<LitJet>>();       // the jets JetOn fired this tick, per module
        float litStamp;                                                                                        // Time.fixedTime of the last LitBegin / LitAdd
        static readonly Dictionary<ModuleRCS, RcsJets> litOwner = new Dictionary<ModuleRCS, RcsJets>();
        static bool lpTried, lpOk, fxErr;
        static MethodInfo updFx;                                                                               // ModuleRCS.UpdatePowerFX(bool running, int idx, float power), protected virtual
        public static string PostError = "";
        const float LitMaxAge = 0.25f;

        // ---- T1248: the lit jet's FX stays on (see RcsMap.HoldOff)
        static bool fgTried, fgOk;
        static int heldOffs, audioStarts, repStarts, repHeld;
        static float repStamp = -1f;
        public static string GuardError = "";
        const float RepEvery = 5f;

        // start of a pass: the list is rebuilt from what JetOn fires now (an ended failure simply stops adding)
        public void LitBegin()
        {
            foreach (ModuleRCS k in new List<ModuleRCS>(litOwner.Keys)) if (k == null || litOwner[k] == this) litOwner.Remove(k);
            lit.Clear();
            litStamp = Time.fixedTime;
        }

        // JetOn fired thruster t of module r at this force (kN): remember it for the postfix
        public void LitAdd(ModuleRCS r, Transform t, float force)
        {
            if (r == null || t == null || r.thrusterTransforms == null || force <= 0f) return;
            int idx = r.thrusterTransforms.IndexOf(t);
            if (idx < 0) return;
            InstallPostfix();
            if (!lpOk) return;                                                                   // no postfix: nothing to light, RcsDv keeps counting as before
            List<LitJet> l;
            if (!lit.TryGetValue(r, out l)) { l = new List<LitJet>(); lit[r] = l; }
            var j = new LitJet(); j.Idx = idx; j.Force = force;
            l.Add(j);
            litOwner[r] = this;
            litStamp = Time.fixedTime;
        }

        // RcsDv's question: is this thruster one we lit? (its thrustForces is then the picture only: the force is JetOn's, as before T1244, and the drag measurement
        // must see what it saw before)
        public static bool IsLit(ModuleRCS r, int idx)
        {
            if (litOwner.Count == 0) return false;
            RcsJets o;
            if (r == null || !litOwner.TryGetValue(r, out o) || !RcsMap.LitFresh(Time.fixedTime, o.litStamp, LitMaxAge)) return false;
            List<LitJet> l;
            if (!o.lit.TryGetValue(r, out l)) return false;
            foreach (LitJet j in l) if (j.Idx == idx) return true;
            return false;
        }

        static void InstallPostfix()
        {
            if (lpTried) return;
            lpTried = true;
            try
            {
                var h = new HarmonyLib.Harmony("kals.rcslit");
                var post = new HarmonyLib.HarmonyMethod(typeof(RcsJets).GetMethod("PostFixed", BindingFlags.Static | BindingFlags.NonPublic));
                updFx = typeof(ModuleRCS).GetMethod("UpdatePowerFX", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (updFx == null) throw new Exception("no ModuleRCS.UpdatePowerFX");
                int n = 0;
                foreach (Type ty in new Type[] { typeof(ModuleRCS), typeof(ModuleRCSFX) })
                {
                    MethodInfo mi = ty.GetMethod("FixedUpdate", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
                    if (mi == null) continue;
                    h.Patch(mi, postfix: post);
                    n++;
                }
                if (n == 0) throw new Exception("no ModuleRCS.FixedUpdate");
                lpOk = true;
                InstallFxGuard(h);
                Debug.Log("[KalsCoproc] T1244 RCS stuck-on picture: " + n + " FixedUpdate method(s) patched (a stuck-on jet's thrustForces and FX set after the module's tick)");
            }
            catch (Exception ex) { PostError = ex.GetType().Name + ": " + ex.Message; Debug.Log("[KalsCoproc] T1244 RCS stuck-on picture not installed: " + PostError + " (a stuck-on jet burns without a plume)"); }
        }

        // T1248: the guard. Prefixes on UpdatePowerFX / DeactivateFX / DeactivatePowerFX of ModuleRCS and ModuleRCSFX (each declares its own; the FX version does not call the base):
        // a switch-off of a jet we lit this tick is dropped, DeactivateFX of a module with lit jets switches off the OTHER jets only. A counter on the pooled audio source
        // start (BorrowAndPlay) gives SAIL a number to read (logged every 5 s while a jet is lit). KALS_NO_FXGUARD=1 in the environment leaves the guard out (the A/B run).
        static void InstallFxGuard(HarmonyLib.Harmony h)
        {
            if (fgTried) return;
            fgTried = true;
            try
            {
                Type fx = typeof(Part).Assembly.GetType("AudioMultiPooledFX", false);
                Type ps = fx == null ? null : fx.GetNestedType("PooledAudioSource", BindingFlags.NonPublic | BindingFlags.Public);
                MethodInfo ba = ps == null ? null : ps.GetMethod("BorrowAndPlay", BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
                if (ba != null) h.Patch(ba, prefix: new HarmonyLib.HarmonyMethod(typeof(RcsJets).GetMethod("CountStart", BindingFlags.Static | BindingFlags.NonPublic)));
            }
            catch (Exception ex) { Debug.Log("[KalsCoproc] T1248 audio start counter not installed: " + ex.GetType().Name + ": " + ex.Message); }
            if (Environment.GetEnvironmentVariable("KALS_NO_FXGUARD") == "1") { GuardError = "off (KALS_NO_FXGUARD=1)"; Debug.Log("[KalsCoproc] T1248 stuck-on FX guard OFF by KALS_NO_FXGUARD=1"); return; }
            try
            {
                var pu = new HarmonyLib.HarmonyMethod(typeof(RcsJets).GetMethod("PreUpd", BindingFlags.Static | BindingFlags.NonPublic));
                var pd = new HarmonyLib.HarmonyMethod(typeof(RcsJets).GetMethod("PreDeact", BindingFlags.Static | BindingFlags.NonPublic));
                BindingFlags bf = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;
                int n = 0;
                foreach (Type ty in new Type[] { typeof(ModuleRCS), typeof(ModuleRCSFX) })
                {
                    MethodInfo m = ty.GetMethod("UpdatePowerFX", bf);
                    if (m != null) { h.Patch(m, prefix: pu); n++; }
                    foreach (string nm in new string[] { "DeactivateFX", "DeactivatePowerFX" })
                    {
                        m = ty.GetMethod(nm, bf);
                        if (m != null) { h.Patch(m, prefix: pd); n++; }
                    }
                }
                if (n == 0) throw new Exception("no FX method");
                fgOk = true;
                Debug.Log("[KalsCoproc] T1248 stuck-on FX guard: " + n + " ModuleRCS / ModuleRCSFX FX method(s) patched (a lit jet's plume and sound are no longer switched off and on every tick)");
            }
            catch (Exception ex) { GuardError = ex.GetType().Name + ": " + ex.Message; Debug.Log("[KalsCoproc] T1248 stuck-on FX guard not installed: " + GuardError); }
        }

        static void CountStart() { audioStarts++; }

        // the lit jets' indices of a module (fresh list, vessel in physics), false when it has none
        static bool LitIdxOf(ModuleRCS r, out int[] idx)
        {
            idx = null;
            RcsJets o;
            List<LitJet> l;
            if (litOwner.Count == 0 || r == null || r.vessel == null || r.vessel.packed) return false;
            if (!litOwner.TryGetValue(r, out o) || !RcsMap.LitFresh(Time.fixedTime, o.litStamp, LitMaxAge) || !o.lit.TryGetValue(r, out l) || l.Count == 0) return false;
            idx = new int[l.Count];
            for (int i = 0; i < idx.Length; i++) idx[i] = l[i].Idx;
            return true;
        }

        // UpdatePowerFX(bool running, int idx, float power): the switch-off of a lit jet is dropped
        static bool PreUpd(ModuleRCS __instance, bool __0, int __1)
        {
            if (__0 || litOwner.Count == 0) return true;
            try
            {
                if (__instance.vessel != null && !__instance.vessel.packed && RcsMap.HoldOff(__0, IsLit(__instance, __1))) { heldOffs++; return false; }
            }
            catch { }
            return true;
        }

        // DeactivateFX / DeactivatePowerFX (all jets off): of a module with lit jets, only the others are switched off
        static bool PreDeact(ModuleRCS __instance)
        {
            try
            {
                int[] li;
                if (!LitIdxOf(__instance, out li) || updFx == null) return true;
                int n = __instance.thrusterTransforms == null ? 0 : __instance.thrusterTransforms.Count;
                foreach (int i in RcsMap.OffIdx(n, li)) updFx.Invoke(__instance, new object[] { false, i, 0f });
                heldOffs++;
                return false;
            }
            catch { return true; }
        }

        // SAIL's number: every 5 s of the physics clock while a jet is lit
        void Report()
        {
            float now = Time.fixedTime;
            if (repStamp < 0f || now < repStamp) { repStamp = now; repStarts = audioStarts; repHeld = heldOffs; return; }
            if (now - repStamp < RepEvery) return;
            Debug.Log("[KalsCoproc] T1248 stuck-on FX: " + (audioStarts - repStarts) + " audio source start(s) (all sounds) and " + (heldOffs - repHeld) + " switch-off(s) held back in " + (now - repStamp).ToString("F1", CultureInfo.InvariantCulture) + " s; guard " + (fgOk ? "ON" : "OFF " + GuardError));
            repStamp = now; repStarts = audioStarts; repHeld = heldOffs;
        }

        static void PostFixed(ModuleRCS __instance)
        {
            try
            {
                RcsJets o;
                if (litOwner.Count > 0 && __instance != null && litOwner.TryGetValue(__instance, out o)) o.Post(__instance);
            }
            catch { }
        }

        // AFTER the module's FixedUpdate (it zeroed thrustForces and ran DeactivateFX / UpdatePowerFX(false) for a jet nobody commanded): the jets JetOn fired are made
        // what ModuleRCS makes a firing jet: thrustForces[i] = the force, the FX group (ModuleRCSFX: the part effect) at power force / thrusterPower, 0.1 .. 1.
        void Post(ModuleRCS r)
        {
            Report();
            List<LitJet> l;
            if (!RcsMap.LitFresh(Time.fixedTime, litStamp, LitMaxAge) || !lit.TryGetValue(r, out l)) return;
            if (r.vessel == null || r.vessel.packed || r.thrustForces == null || r.thrusterTransforms == null) return;
            float power;
            foreach (LitJet j in l)
            {
                if (j.Idx >= r.thrustForces.Length || j.Idx >= r.thrusterTransforms.Count) continue;
                r.thrustForces[j.Idx] = j.Force;
                Transform t = r.thrusterTransforms[j.Idx];
                if (t == null || !t.gameObject.activeInHierarchy) continue;           // a thruster switched off (a duty tick, a model-inactive one) has no plume to light
                power = RcsMap.LitPower(j.Force, r.thrusterPower);
                try { updFx.Invoke(r, new object[] { true, j.Idx, power }); }
                catch (Exception ex)
                {
                    if (!fxErr) { fxErr = true; Debug.Log("[KalsFail] RCS stuck-on jet FX not lit: " + ex.GetType().Name + ": " + ex.Message); }
                }
            }
        }

        // a module's whole list (the live list is always whole)
        static List<Transform> Full(ModuleRCS r)
        {
            return r.thrusterTransforms;
        }

        // the map of the vessel's jets (built once, again when its part count changes or it is another vessel)
        public List<Jet> Map(Vessel v)
        {
            if (v == null) return jets;
            if (built == v && builtParts == v.parts.Count) return jets;
            built = v; builtParts = v.parts.Count;
            jets = new List<Jet>();
            var parts = new List<Part>();
            bool shuttle = PayloadRcs.IsShuttle(v);                     // T1017: on a shuttle only the orbiter's own RCS parts make jets; a payload's thrusters are not the shuttle's
            foreach (Part p in v.parts)
            {
                if (PayloadRcs.IsPayload(shuttle, p)) continue;
                foreach (PartModule pm in p.Modules) if (pm is ModuleRCS) { parts.Add(p); break; }
            }
            parts.Sort((a, b) => a.flightID.CompareTo(b.flightID));
            Transform rt = v.ReferenceTransform;
            Vector3 com = v.CurrentCoM;
            var ins = new List<RcsJetIn>();
            foreach (Part p in parts)
            {
                bool fwd = PayloadRcs.IsFwdPart(shuttle, v, p);       // T1032: by the part's identity on a shuttle (a payload moves the c.g. aft of the aft fuselage's origin)
                int m = 0;
                foreach (PartModule pm in p.Modules)
                {
                    ModuleRCS r = pm as ModuleRCS;
                    if (r == null) continue;
                    List<Transform> f = Full(r);
                    for (int j = 0; j < f.Count; j++)
                    {
                        Transform t = f[j];
                        if (t == null) continue;
                        Vector3 d = r.useZaxis ? t.forward : t.up;          // the exhaust (the force on the ship is -d, FailEnforce.JetOn)
                        Vector3 pos = t.position - com;
                        var ji = new RcsJetIn();
                        ji.Fore = Vector3.Dot(pos, rt.up); ji.Top = Vector3.Dot(pos, -rt.forward); ji.Star = Vector3.Dot(pos, rt.right);
                        ji.DFore = Vector3.Dot(d, rt.up); ji.DTop = Vector3.Dot(d, -rt.forward); ji.DStar = Vector3.Dot(d, rt.right);
                        ji.PartKey = unchecked((int)p.flightID); ji.Module = m; ji.Jet = j; ji.Fwd = fwd;
                        ins.Add(ji);
                        var jt = new Jet(); jt.Part = p; jt.Mod = r; jt.ModIdx = m; jt.JetIdx = j; jt.Tr = t;
                        jets.Add(jt);
                    }
                    m++;
                }
            }
            RcsJetOut[] o = RcsMap.Deal(ins.ToArray());
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < o.Length; i++)
            {
                jets[i].Pod = o[i].Pod; jets[i].Man = o[i].Man; jets[i].Dir = o[i].Dir; jets[i].Name = o[i].Name;
                if (i < 200) sb.Append(o[i].Name).Append(" part ").Append(jets[i].Part.flightID.ToString(CultureInfo.InvariantCulture)).Append(" mod ").Append(jets[i].ModIdx).Append(" jet ").Append(jets[i].JetIdx)
                    .Append(" at (fore ").Append(ins[i].Fore.ToString("F2", CultureInfo.InvariantCulture)).Append(", top ").Append(ins[i].Top.ToString("F2", CultureInfo.InvariantCulture))
                    .Append(", star ").Append(ins[i].Star.ToString("F2", CultureInfo.InvariantCulture)).Append(") fires (").Append(ins[i].DFore.ToString("F2", CultureInfo.InvariantCulture)).Append(", ")
                    .Append(ins[i].DTop.ToString("F2", CultureInfo.InvariantCulture)).Append(", ").Append(ins[i].DStar.ToString("F2", CultureInfo.InvariantCulture)).Append("); ");
            }
            MapText = jets.Count + " jets: " + sb;
            if (jets.Count > 0) Debug.Log("[KalsFail] RCS jet map of " + v.vesselName + ": " + MapText);
            return jets;
        }

        // make the jets what the standing failures say: offNow = the jets held out (valves closed, stuck off), cap = a jet -> the fraction of the ticks it may
        // fire. Returns how many held jets had to be taken out this tick (the first tick of a hold).
        public int Hold(List<Jet> js, HashSet<Transform> offNow, Dictionary<Transform, float> cap)
        {
            int removed = 0;
            AudioGuard.Install();
            if (cap.Count > 0) InstallPrefix();
            off.Clear();
            duty.Clear();
            var dutyMods = new HashSet<ModuleRCS>();
            foreach (Transform t in offNow) off.Add(t);
            var mods = new List<ModuleRCS>();
            foreach (Jet j in js) if (j.Mod != null && !mods.Contains(j.Mod)) mods.Add(j.Mod);
            var seen = new HashSet<Transform>();
            foreach (ModuleRCS r in mods)
            {
                List<Transform> f = Full(r);
                if (f == null) continue;
                for (int ti = 0; ti < f.Count; ti++)
                {
                    Transform t = f[ti];
                    if (t == null) continue;
                    seen.Add(t);
                    bool hold = offNow.Contains(t);
                    float c;
                    if (!hold && cap.TryGetValue(t, out c))
                    {
                        float a;
                        acc.TryGetValue(t, out a);
                        bool on = RcsMap.DutyStep(ref a, c);
                        acc[t] = a;
                        if (pfOk) { duty[t] = on; dutyMods.Add(r); continue; }       // Pre() switches it at the start of the module's tick
                        if (!on) hold = true;                                         // (no prefix: the old switch after the module's tick, no plume)
                    }
                    GameObject go = t.gameObject;
                    if (hold)
                    {
                        if (go.activeSelf) { FxOff(r, ti); go.SetActive(false); deact.Add(t); if (offNow.Contains(t)) removed++; }
                    }
                    else if (deact.Remove(t)) go.SetActive(true);
                }
            }
            // a thruster we deactivated that is gone or no longer on a module of this vessel (a decoupled part): give it back / forget it
            foreach (Transform t in new List<Transform>(deact))
            {
                if (t == null) { deact.Remove(t); continue; }
                if (!seen.Contains(t)) { deact.Remove(t); t.gameObject.SetActive(true); }
            }
            foreach (Transform k in new List<Transform>(acc.Keys)) if (!cap.ContainsKey(k)) acc.Remove(k);
            foreach (ModuleRCS k in new List<ModuleRCS>(owner.Keys)) if (k == null || (owner[k] == this && !dutyMods.Contains(k))) owner.Remove(k);
            foreach (ModuleRCS k in dutyMods) owner[k] = this;
            return removed;
        }

        // THE DUTY AT THE START OF THE MODULE'S TICK. Harmony prefix on ModuleRCS.FixedUpdate (ModuleRCSFX too if it declares its own): the module's duty jets are
        // made what Hold said for this tick before the module reads its thrusters, so a firing jet is active when FixedUpdate sets the thrust, the force and the
        // plume, and stays so through the render; a jet off this tick has its FX zeroed (FxOff) and its thruster switched off, as before.
        static void InstallPrefix()
        {
            if (pfTried) return;
            pfTried = true;
            try
            {
                int n = HarmonyApply();       // the only code that names HarmonyLib, in its own method (below)
                if (n == 0) throw new Exception("no ModuleRCS.FixedUpdate");
                pfOk = true;
                Debug.Log("[KalsCoproc] T927 RCS duty prefix: " + n + " FixedUpdate method(s) patched (THRUST LOW switched at the start of the module's tick)");
            }
            catch (Exception ex) { PreError = ex.GetType().Name + ": " + ex.Message; Debug.Log("[KalsCoproc] T927 RCS duty prefix not installed: " + PreError + " (THRUST LOW by the old Hold switch, no plume)"); }
        }

        // The Harmony calls, alone in a method of their own (NoInlining): a missing GameData/000_Harmony then throws inside InstallPrefix()'s try
        // (the catch above), not in Hold()'s frame on every call. The reasoning: GuiScale.HarmonyApply.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int HarmonyApply()
        {
            var h = new HarmonyLib.Harmony("kals.rcsduty");
            var pre = new HarmonyLib.HarmonyMethod(typeof(RcsJets).GetMethod("PreFixed", BindingFlags.Static | BindingFlags.NonPublic));
            int n = 0;
            foreach (Type ty in new Type[] { typeof(ModuleRCS), typeof(ModuleRCSFX) })
            {
                MethodInfo mi = ty.GetMethod("FixedUpdate", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
                if (mi == null) continue;
                h.Patch(mi, prefix: pre);
                n++;
            }
            return n;
        }

        static void PreFixed(ModuleRCS __instance)
        {
            try
            {
                RcsJets o;
                if (__instance != null && owner.TryGetValue(__instance, out o)) o.Pre(__instance);
            }
            catch { }
        }

        void Pre(ModuleRCS r)
        {
            List<Transform> f = Full(r);
            if (f == null) return;
            for (int ti = 0; ti < f.Count; ti++)
            {
                Transform t = f[ti];
                bool fire;
                if (t == null || !duty.TryGetValue(t, out fire)) continue;
                GameObject go = t.gameObject;
                int d = RcsMap.DutyDecide(fire, go.activeSelf, deact.Contains(t));
                if (d == RcsMap.DutyOff) { FxOff(r, ti); go.SetActive(false); deact.Add(t); }
                else if (d == RcsMap.DutyOn) { deact.Remove(t); go.SetActive(true); }
            }
        }

        // ModuleRCS.FixedUpdate SKIPS a thruster that is not activeInHierarchy (no UpdatePowerFX for it), so the running sound's per-jet volume
        // (AudioMultiPooledFX.volumes[idx]) stays at whatever the jet last fired at. A module whose jets are all held then has stale volumes > 0 and
        // no active modelParent: the next DeactivateFX (RCS input 0) makes Play borrow a pooled source under an inactive parent, the source's CheckEnd
        // coroutine releases it INSIDE BorrowAndPlay (isPlaying false), and Play then stores the already released source in FX.source; every later
        // StopAndRelease runs Reset on it again, whose onRelease.Invoke() is null (KSPCommunityFixes nulls it after each Reset): a
        // NullReferenceException per module per physics tick. So the jet's sound and plume go to
        // power 0 while its thruster is still active (the effect finds its active parent), then the thruster is switched off.
        static void FxOff(ModuleRCS r, int idx)
        {
            try
            {
                ModuleRCSFX fx = r as ModuleRCSFX;
                if (fx != null && r.part != null && !string.IsNullOrEmpty(fx.runningEffectName)) r.part.Effect(fx.runningEffectName, 0f, idx);
                if (r.thrusterFX != null && idx >= 0 && idx < r.thrusterFX.Count && r.thrusterFX[idx] != null)
                {
                    r.thrusterFX[idx].setActive(false);
                    r.thrusterFX[idx].Power = 0f;
                }
            }
            catch (Exception ex) { Debug.Log("[KalsFail] RCS jet FX not zeroed: " + ex.GetType().Name + ": " + ex.Message); }
        }

        // the pods' jets: LIST of (total, working) for F, L, R: working = not held out by a failure and its module's RCS switched on
        public int[] Counts(Vessel v)
        {
            var c = new int[6];
            foreach (Jet j in Map(v))
            {
                int k = j.Pod == 'F' ? 0 : (j.Pod == 'L' ? 1 : 2);
                c[2 * k]++;
                if (!off.Contains(j.Tr) && j.Mod != null && j.Mod.rcsEnabled) c[2 * k + 1]++;
            }
            return c;
        }

        // the jets of a part in the pod(s) a leak names / all the part's jets
        public int PartJets(Vessel v, Part p, List<RcsGroup> gs)
        {
            int n = 0;
            foreach (Jet j in Map(v)) if (j.Part == p && (gs == null || RcsMap.InGroups(gs, j.Pod, j.Man))) n++;
            return n;
        }
    }
}
