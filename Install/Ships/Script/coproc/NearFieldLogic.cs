// The decisions of CapeNearField (the near-field addon), with no KSP / Unity type in them so that tools/check_t1138.py can
// compile this one file with a console test and prove them without the game: the on / off hysteresis of one site, and the
// values a body's materials take from its sites. CapeNearField.cs calls these and does the KSP work (camera, bodies, materials).
using System.Collections.Generic;

namespace KalsCoproc
{
    // one place where Earth's PQS terrain (and the KK map decals in it) must be drawn out to a long distance from the camera
    public sealed class NearFieldSite
    {
        public string Name, Body;
        public double Lat, Lon;
        public double OnM, OffM;   // the camera comes within OnM of the centre: ON; it is farther than OffM: OFF (OffM >= OnM)
        public float End, Blend;   // the _NearFieldEnd / _BlendWidth the body's materials take while this site is ON
        public bool On;
    }

    public static class NearFieldLogic
    {
        // the new state of one site after a camera distance d (metres; infinity = no camera): the hysteresis
        public static bool Step(bool on, double d, double onM, double offM)
        {
            if (!on && d < onM) return true;
            if (on && d > offM) return false;
            return on;
        }

        // the _NearFieldEnd / _BlendWidth a body's materials take: the values of the ON site of this body that reaches farthest
        // (End + Blend), or the values read at load when no site of the body is ON
        public static void Wanted(IList<NearFieldSite> sites, string body, float origEnd, float origBlend, out float end, out float blend)
        {
            end = origEnd; blend = origBlend;
            float best = -1f;
            foreach (NearFieldSite s in sites)
            {
                if (!s.On || s.Body != body) continue;
                float reach = s.End + s.Blend;
                if (reach > best) { best = reach; end = s.End; blend = s.Blend; }
            }
        }
    }
}
