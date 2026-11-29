// The near-field addon: terrain heights that a KK map decal sinks or levels, drawn out to a long distance from the camera at the
// places that need it. Mirage draws Earth's ground from its own height tiles past the PQS material's _NearFieldEnd (blended
// over _BlendWidth) from the camera, which drops every PQS mod after MirageTerrain, the KK map decals included. Sol ships
// 1000 / 500 m (250 / 125 on the Quarter scale), so a decal's effect showed only within a few hundred metres of the camera
// (the Cape's sunk ground, the Bermuda approach levelling). Widening it everywhere (a global cfg) costs the distant terrain's
// detail on all of Earth, so this addon widens it only while the camera is near a site: within onKm of the site's centre it
// sets the body's PQS materials to the site's nearFieldEnd / blendWidth, beyond offKm (hysteresis) it puts back the values
// it read from each material before its first write (Sol's, not hard-coded; 250 / 125 m on the Quarter scale). Several sites
// are fine (one node each); two ON at once on one body: the one that reaches farther (nearFieldEnd + blendWidth) wins.
// The check runs about once a second. Flight and Space Center scenes only.
// ON only where GameData holds a node (a site per node); no node = this addon does nothing. The node (KALS_NEARFIELD, or
// KALS_CAPE_NEARFIELD, the first name, still read):
//   KALS_NEARFIELD { name = (a label for the log; default the decal's), body = Earth, decal = (the KK_MapDecal Name: its
//   Latitude / Longitude are the centre; latitude / longitude here when there is no such decal), onKm = 150, offKm = 175,
//   nearFieldEnd = 60000, blendWidth = 20000 }
// GameData/KALS_CapeWater/KALS_CapeNearField.cfg (the Cape, stock tree) and GameData/KALS_Sites/KALS_BDA10_NearField.cfg (the
// Bermuda runway 10 approach decals, every tree). The decisions are in NearFieldLogic.cs (tools/check_t1138.py proves them).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace KalsCoproc
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public class CapeNearField : MonoBehaviour
    {
        static readonly string[] NodeNames = { "KALS_NEARFIELD", "KALS_CAPE_NEARFIELD" };
        const string PropEnd = "_NearFieldEnd", PropBlend = "_BlendWidth";

        readonly List<NearFieldSite> sites = new List<NearFieldSite>();
        string lastErr;
        readonly Dictionary<Material, float[]> orig = new Dictionary<Material, float[]>();

        static void Log(string s) { Debug.Log("[KalsCapeNearField] " + s); }

        static double Num(ConfigNode n, string key, double dflt)
        {
            double v;
            return n.HasValue(key) && double.TryParse(n.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : dflt;
        }

        static string Km(double m) { return (m / 1000.0).ToString("F1", CultureInfo.InvariantCulture); }

        bool armed, retired;

        void Start() { DontDestroyOnLoad(gameObject); StartCoroutine(Loop()); }

        // the GameDatabase is not ready at Instantly: read the nodes on the first tick after it is
        void Arm()
        {
            var nodes = new List<ConfigNode>();
            foreach (string nn in NodeNames)
            {
                ConfigNode[] a = GameDatabase.Instance.GetConfigNodes(nn);
                if (a != null) nodes.AddRange(a);
            }
            if (nodes.Count == 0) { Log("no " + string.Join(" / ", NodeNames) + " node in GameData: off"); retired = true; return; }
            foreach (ConfigNode n in nodes)
            {
                var s = new NearFieldSite();
                s.Body = n.HasValue("body") ? n.GetValue("body") : "Earth";
                s.Lat = Num(n, "latitude", double.NaN); s.Lon = Num(n, "longitude", double.NaN);
                string decal = n.HasValue("decal") ? n.GetValue("decal") : null;
                s.Name = n.HasValue("name") ? n.GetValue("name") : (decal ?? ("site" + sites.Count));
                if (decal != null)
                    foreach (ConfigNode d in GameDatabase.Instance.GetConfigNodes("KK_MapDecal"))
                        if (d.GetValue("Name") == decal)
                        {
                            s.Lat = Num(d, "Latitude", s.Lat); s.Lon = Num(d, "Longitude", s.Lon);
                            Log(s.Name + ": centre from the KK_MapDecal " + decal);
                            break;
                        }
                if (double.IsNaN(s.Lat) || double.IsNaN(s.Lon)) { Log(s.Name + ": no centre (no KK_MapDecal '" + decal + "', no latitude / longitude): skipped"); continue; }
                s.OnM = Num(n, "onKm", 150) * 1000.0; s.OffM = Math.Max(Num(n, "offKm", 175) * 1000.0, s.OnM);
                s.End = (float)Num(n, "nearFieldEnd", 60000); s.Blend = (float)Num(n, "blendWidth", 20000);
                sites.Add(s);
                Log("armed " + s.Name + ": " + s.Body + " centre " + s.Lat.ToString("F4", CultureInfo.InvariantCulture) + " " + s.Lon.ToString("F4", CultureInfo.InvariantCulture)
                    + ", on within " + Km(s.OnM) + " km, off beyond " + Km(s.OffM) + " km, " + PropEnd + " " + s.End + " " + PropBlend + " " + s.Blend);
            }
            if (sites.Count == 0) { Log("no usable site: off"); retired = true; return; }
            armed = true;
        }

        IEnumerator Loop()
        {
            while (!retired)
            {
                yield return new WaitForSecondsRealtime(1f);
                try { Tick(); }
                catch (Exception e)
                {
                    string m = e.GetType().Name + " " + e.Message;
                    if (m != lastErr) { lastErr = m; Log("tick failed: " + m); }
                }
            }
        }

        static Camera ViewCamera()
        {
            if (HighLogic.LoadedScene == GameScenes.FLIGHT && FlightCamera.fetch != null && FlightCamera.fetch.mainCamera != null)
                return FlightCamera.fetch.mainCamera;
            return Camera.main;
        }

        // every Material field of the body's PQS that carries the near-field property, once each
        List<Material> Materials(PQS p)
        {
            var l = new List<Material>();
            foreach (FieldInfo f in typeof(PQS).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                if (f.FieldType != typeof(Material)) continue;
                Material m = f.GetValue(p) as Material;
                if (m != null && m.HasProperty(PropEnd) && !l.Contains(m)) l.Add(m);
            }
            return l;
        }

        void Tick()
        {
            if (!armed)
            {
                if (GameDatabase.Instance != null && GameDatabase.Instance.IsReady()) Arm();
                return;
            }
            // FlightGlobals.Bodies reads a field of FlightGlobals.fetch, which is null from the start-up until the first scene that
            // has a FlightGlobals object (a NullReferenceException 'tick failed' once at KSP start, caught and retried each second):
            // wait for it instead
            if (FlightGlobals.fetch == null) return;
            if (FlightGlobals.Bodies == null) return;

            Camera cam = ViewCamera();
            bool haveCam = cam != null && (HighLogic.LoadedScene == GameScenes.FLIGHT || HighLogic.LoadedScene == GameScenes.SPACECENTER);

            var done = new List<string>();
            foreach (NearFieldSite s0 in sites)
            {
                if (done.Contains(s0.Body)) continue;
                done.Add(s0.Body);
                string body = s0.Body;
                CelestialBody b = FlightGlobals.Bodies.Find(x => x != null && x.name == body);
                if (b == null || b.pqsController == null) continue;
                List<Material> mats = Materials(b.pqsController);
                foreach (Material m in mats)
                    if (!orig.ContainsKey(m))
                    {
                        orig[m] = new float[] { m.GetFloat(PropEnd), m.HasProperty(PropBlend) ? m.GetFloat(PropBlend) : 0f };
                        Log("read " + body + " material '" + m.name + "': " + PropEnd + " " + orig[m][0] + " " + PropBlend + " " + orig[m][1]);
                    }

                foreach (NearFieldSite s in sites)
                {
                    if (s.Body != body) continue;
                    double d = double.PositiveInfinity;
                    if (haveCam)
                    {
                        Vector3d c = b.GetWorldSurfacePosition(s.Lat, s.Lon, 0.0);
                        Vector3 p = cam.transform.position;
                        d = (c - new Vector3d(p.x, p.y, p.z)).magnitude;
                    }
                    bool was = s.On;
                    s.On = NearFieldLogic.Step(s.On, d, s.OnM, s.OffM);
                    if (s.On && !was) Log("ON " + s.Name + ": camera " + Km(d) + " km from the centre, " + mats.Count + " material(s): " + PropEnd + " " + s.End + " " + PropBlend + " " + s.Blend);
                    else if (!s.On && was)
                        Log("OFF " + s.Name + ": " + (double.IsInfinity(d) ? "no Flight / Space Center camera" : "camera " + Km(d) + " km from the centre") + ", restoring the values read at load");
                }

                foreach (Material m in mats)
                {
                    float[] o = orig[m];
                    float e, w;
                    NearFieldLogic.Wanted(sites, body, o[0], o[1], out e, out w);
                    if (m.GetFloat(PropEnd) != e) m.SetFloat(PropEnd, e);
                    if (m.HasProperty(PropBlend) && m.GetFloat(PropBlend) != w) m.SetFloat(PropBlend, w);
                }
            }
        }
    }
}
