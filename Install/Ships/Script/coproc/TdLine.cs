// HORIZ SIT TRACK UP: the runway layer (the runway strip and its extended dashed centreline) as ONE anti-aliased image, drawn
// here at the true angle and the exact sub-pixel place, in place of lib_taemdisp's 72 pre-rotated dash sprites (cld_NN / rwd_NN /
// rws_NN: 32 fixed angles, whole-pixel places = the stair-step).
//   Render: a pure raster (mscorlib only; the offline test runs it) into an RGBA buffer, row 0 = the top; every shape is an
//     oriented rectangle, its alpha the product of its two 1-D edge coverages (an edge's ramp is one pixel's extent across the edge).
//   Upload: the buffer into the Texture2D kOS already loaded for the slot's image (Widget.textureCache, keyed by the path string,
//     as Od.cs reads it), in place: SetPixels / LoadRawTextureData + Apply, no file, no PNG. Any failure: Live false, kOS
//     keeps its dashes (TdCalc reads Live).
using System;
using System.Collections;
using System.Diagnostics;
using System.Reflection;

namespace KalsCoproc
{
    public static class TdLine
    {
        public const byte CR = 60, CG = 224, CB = 60;          // the page's green (gen_taem_bg CRT_GREEN)
        public static bool Live = true;                        // false after a failed upload: the dashes draw
        public static string Error = "";
        public static long N;                                  // uploads
        static double renderMs, uploadMs; static long msN;
        public static string Ms() { return msN == 0 ? "-" : (renderMs / msN).ToString("F3") + " ms render + " + (uploadMs / msN).ToString("F3") + " ms upload over " + msN; }

        // one rectangle: centre (cx, cy), unit axis (ax, ay), half-length hl along it, half-width hw across, into rgba (W x H)
        static void Rect(byte[] rgba, int W, int H, int lo, int hiX, int hiY, double cx, double cy, double ax, double ay, double hl, double hw)
        {
            double nx = -ay, ny = ax;
            double ex = hl * Math.Abs(ax) + hw * Math.Abs(nx) + 1, ey = hl * Math.Abs(ay) + hw * Math.Abs(ny) + 1;
            int i0 = Math.Max(lo, (int)Math.Floor(cx - ex)), i1 = Math.Min(hiX, (int)Math.Ceiling(cx + ex));
            int j0 = Math.Max(lo, (int)Math.Floor(cy - ey)), j1 = Math.Min(hiY, (int)Math.Ceiling(cy + ey));
            double w = Math.Abs(ax) + Math.Abs(ay);                // a pixel's extent across an edge (1 .. sqrt 2)
            for (int j = j0; j <= j1; j++)
            {
                for (int i = i0; i <= i1; i++)
                {
                    double px = i + 0.5 - cx, py = j + 0.5 - cy;
                    double da = (hl - Math.Abs(px * ax + py * ay)) / w + 0.5;
                    if (da <= 0) continue;
                    double db = (hw - Math.Abs(px * nx + py * ny)) / w + 0.5;
                    if (db <= 0) continue;
                    double cov = (da > 1 ? 1 : da) * (db > 1 ? 1 : db);
                    int a = (int)(cov * 255 + 0.5);
                    int k = 4 * (j * W + i);
                    if (a > rgba[k + 3]) rgba[k + 3] = (byte)a;
                }
            }
        }

        // The layer. Field-local px (the field's top-left = 0, 0, W x H): the threshold (t0x, t0y); (ux, uy) = the unit vector
        // along the runway's +x on the page; lpx the runway's length, strokeH half the strip's outline stroke (the strip adds it
        // at each end and each side), stripW the strip's own width; the centreline's dashes dashL x dashW, one every period px
        // along the axis from the threshold (dash k centred at k x period, the world's: they stream by), none under the strip
        // (centre in -strokeH .. lpx + strokeH); inset px kept clear at the field's edge (the frame's stroke).
        public static void Render(byte[] rgba, int W, int H, double t0x, double t0y, double ux, double uy, double lpx, double strokeH,
            double stripW, double dashL, double dashW, double period, double inset)
        {
            var sw = Stopwatch.StartNew();
            for (int k = 0; k < W * H; k++) { rgba[4 * k] = CR; rgba[4 * k + 1] = CG; rgba[4 * k + 2] = CB; rgba[4 * k + 3] = 0; }
            int lo = (int)Math.Ceiling(inset), hiX = W - 1 - (int)Math.Ceiling(inset), hiY = H - 1 - (int)Math.Ceiling(inset);
            double ls = lpx + 2 * strokeH;
            Rect(rgba, W, H, lo, hiX, hiY, t0x + ux * lpx / 2, t0y + uy * lpx / 2, ux, uy, ls / 2, stripW / 2 + strokeH);
            // the dash k that can reach the field: the field's corners projected on the axis
            double smin = double.MaxValue, smax = double.MinValue;
            for (int c = 0; c < 4; c++)
            {
                double s = ((c & 1) * W - t0x) * ux + ((c >> 1) * H - t0y) * uy;
                if (s < smin) smin = s; if (s > smax) smax = s;
            }
            double k1 = Math.Floor((smax + dashL) / period);
            for (double k = Math.Ceiling((smin - dashL) / period); k <= k1; k++)
            {
                double s = k * period;
                if (s < -strokeH || s > lpx + strokeH)
                    Rect(rgba, W, H, lo, hiX, hiY, t0x + ux * s, t0y + uy * s, ux, uy, dashL / 2, dashW / 2);
            }
            renderMs += sw.Elapsed.TotalMilliseconds; msN++;
        }

        // ---- the texture (Unity: the offline test never reaches this)
        static FieldInfo cacheF, texF;
        static IDictionary Dict()
        {
            if (cacheF == null)
            {
                Type wt = null;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies()) { wt = asm.GetType("kOS.Suffixed.Widget.Widget", false); if (wt != null) break; }
                if (wt == null) return null;
                cacheF = wt.GetField("textureCache", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (cacheF == null) return null;
            }
            return cacheF.GetValue(null) as IDictionary;
        }
        static UnityEngine.Texture2D Cached(string rel)
        {
            var d = Dict();
            if (d == null || !d.Contains(rel)) return null;
            object e = d[rel];
            if (texF == null) texF = e.GetType().GetField("texture", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            return texF == null ? null : texF.GetValue(e) as UnityEngine.Texture2D;
        }
        static UnityEngine.Color32[] px32;
        static int misses;

        // The buffer into the texture kOS holds for the image path rel (the string the script gave: tdSpr's sp[0]). true when shown;
        // a texture not loaded yet (the first draw after IMAGE was set: kOS loads it at the write) is a miss, tried again next
        // draw; 30 misses in a row or any exception ends it (Live false).
        public static bool Upload(string rel, byte[] rgba, int W, int H)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var t = Cached(rel);
                if (t == null) { if (++misses > 30) { Live = false; Error = "no texture for " + rel + " in kOS's cache"; } return false; }
                misses = 0;
                if (t.width != W || t.height != H) { Live = false; Error = "texture " + t.width + "x" + t.height + " is not " + W + "x" + H; return false; }
                if (px32 == null || px32.Length != W * H) px32 = new UnityEngine.Color32[W * H];
                for (int j = 0; j < H; j++)
                {
                    int src = 4 * (H - 1 - j) * W;                 // Unity's row 0 is the bottom
                    for (int i = 0; i < W; i++, src += 4)
                        px32[j * W + i] = new UnityEngine.Color32(rgba[src], rgba[src + 1], rgba[src + 2], rgba[src + 3]);
                }
                t.SetPixels32(px32);
                t.Apply(false);
                N++;
                return true;
            }
            catch (Exception ex) { Live = false; Error = ex.GetType().Name + ": " + ex.Message; return false; }
            finally { uploadMs += sw.Elapsed.TotalMilliseconds; }
        }
    }
}
