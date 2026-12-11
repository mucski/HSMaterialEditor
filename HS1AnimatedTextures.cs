using System;
using System.Collections.Generic;
using UnityEngine;

namespace HSMaterialEditor
{
    /// <summary>
    /// Animated imported textures (GIF, APNG). The container keeps the file's own bytes; when its texture is
    /// built, every frame is decoded once into a GPU texture and one output RenderTexture shows the current
    /// frame. Materials use that output like any other imported texture, so nothing else needs to know a
    /// texture is animated. Frames are never saved: the scene keeps the original file (embedded saves also
    /// keep a still PNG of the first frame where older versions look for the image).
    /// </summary>
    internal static class HS1AnimatedTextures
    {
        private const float MinFrameTime = 0.02f;

        internal sealed class Player
        {
            public Texture2D[] Frames;
            public float[] Ends;   // end time of each frame, seconds from the start of a loop
            public float Total;
            public RenderTexture Output;
            public int Shown = -1;
        }

        private static readonly List<Player> Live = new List<Player>();

        // ------------------------------------------------------------------ detection

        public static bool IsAnimated(byte[] b)
        {
            return b != null && (IsGif(b) || IsApng(b));
        }

        private static bool IsGif(byte[] b)
        {
            return b.Length > 6 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F' && b[3] == '8';
        }

        // A PNG with an acTL chunk before its image data.
        private static bool IsApng(byte[] b)
        {
            if (b.Length < 16 || b[0] != 0x89 || b[1] != 'P' || b[2] != 'N' || b[3] != 'G') return false;
            int pos = 8;
            while (pos + 8 <= b.Length)
            {
                int len = (b[pos] << 24) | (b[pos + 1] << 16) | (b[pos + 2] << 8) | b[pos + 3];
                if (len < 0 || len > b.Length - pos - 12) return false;
                byte t0 = b[pos + 4], t1 = b[pos + 5], t2 = b[pos + 6], t3 = b[pos + 7];
                if (t0 == 'a' && t1 == 'c' && t2 == 'T' && t3 == 'L') return true;
                if (t0 == 'I' && t1 == 'D' && t2 == 'A' && t3 == 'T') return false;
                pos += 12 + len;
            }
            return false;
        }

        // ------------------------------------------------------------------ playback

        /// <summary>The output texture for an animated file, or null if it can't be decoded.</summary>
        public static RenderTexture Create(byte[] data, bool linear, out Player player)
        {
            player = null;
            List<Texture2D> frames = new List<Texture2D>();
            List<float> times = new List<float>();
            try
            {
                if (IsGif(data)) DecodeGif(data, linear, frames, times, false);
                else DecodeApng(data, linear, frames, times, false);
            }
            catch (Exception e)
            {
                Log.Write("Animated texture: decode failed: " + e.Message);
            }
            if (frames.Count == 0)
            {
                Destroy(frames);
                return null;
            }

            var p = new Player { Frames = frames.ToArray(), Ends = new float[times.Count] };
            float t = 0f;
            for (int i = 0; i < times.Count; i++)
            {
                t += Mathf.Max(times[i], MinFrameTime);
                p.Ends[i] = t;
            }
            p.Total = t;

            Texture2D first = p.Frames[0];
            p.Output = new RenderTexture(first.width, first.height, 0, RenderTextureFormat.ARGB32, linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.Default);
            p.Output.useMipMap = true;
            Show(p, 0);
            Live.Add(p);
            player = p;
            return p.Output;
        }

        public static void Release(Player p)
        {
            if (p == null) return;
            Live.Remove(p);
            Destroy(p.Frames);
            p.Frames = null;
            // Output is the container's texture; the container destroys it.
        }

        /// <summary>Advances every live animation; called each frame. No allocations.</summary>
        public static void Tick()
        {
            if (Live.Count == 0) return;
            float now = Time.time;
            for (int i = 0; i < Live.Count; i++)
            {
                Player p = Live[i];
                if (p.Output == null || p.Frames == null) continue;
                if (!p.Output.IsCreated()) p.Shown = -1; // contents lost (device reset): show the frame again
                if (p.Frames.Length == 1) { if (p.Shown != 0) Show(p, 0); continue; }

                float t = now % p.Total;
                int lo = 0, hi = p.Ends.Length - 1;
                while (lo < hi)
                {
                    int mid = (lo + hi) >> 1;
                    if (p.Ends[mid] <= t) lo = mid + 1; else hi = mid;
                }
                if (lo != p.Shown) Show(p, lo);
            }
        }

        private static void Show(Player p, int frame)
        {
            RenderTexture active = RenderTexture.active;
            Graphics.Blit(p.Frames[frame], p.Output);
            RenderTexture.active = active;
            p.Shown = frame;
        }

        /// <summary>A still PNG of the first frame (for older versions reading embedded saves), or null.</summary>
        public static byte[] FirstFramePng(byte[] data)
        {
            List<Texture2D> frames = new List<Texture2D>();
            List<float> times = new List<float>();
            try
            {
                if (IsGif(data)) DecodeGif(data, false, frames, times, true);
                else if (IsApng(data)) DecodeApng(data, false, frames, times, true);
                return frames.Count > 0 ? frames[0].EncodeToPNG() : null;
            }
            catch (Exception e)
            {
                Log.Write("Animated texture: first frame failed: " + e.Message);
                return null;
            }
            finally { Destroy(frames); }
        }

        private static void Destroy(List<Texture2D> frames)
        {
            for (int i = 0; i < frames.Count; i++)
                if (frames[i] != null) UnityEngine.Object.Destroy(frames[i]);
        }

        private static void Destroy(Texture2D[] frames)
        {
            if (frames == null) return;
            for (int i = 0; i < frames.Length; i++)
                if (frames[i] != null) UnityEngine.Object.Destroy(frames[i]);
        }

        // Readable frames are kept only when first-frame encoding needs them.
        private static Texture2D MakeFrame(int w, int h, Color32[] pixels, bool linear, bool readable)
        {
            var tex = new Texture2D(w, h, TextureFormat.ARGB32, false, linear) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels32(pixels);
            tex.Apply(false, !readable);
            return tex;
        }

        // ------------------------------------------------------------------ GIF (mgGif, frames already composed)

        private static void DecodeGif(byte[] data, bool linear, List<Texture2D> frames, List<float> times, bool firstOnly)
        {
            using (var gif = new MG.GIF.Decoder(data))
            {
                MG.GIF.Image image = gif.NextImage();
                while (image != null)
                {
                    frames.Add(MakeFrame(image.Width, image.Height, image.RawImage, linear, firstOnly));
                    // Browsers show very short GIF delays (10 ms or less) at 100 ms; so do we.
                    times.Add(image.Delay <= 10 ? 0.1f : image.Delay / 1000f);
                    if (firstOnly) return;
                    image = gif.NextImage();
                }
            }
        }

        // ------------------------------------------------------------------ APNG (LibAPNG; composition as upstream ME)

        private static void DecodeApng(byte[] data, bool linear, List<Texture2D> frames, List<float> times, bool firstOnly)
        {
            var apng = new LibAPNG.APNG(data);
            int width = apng.IHDRChunk.Width;
            int height = apng.IHDRChunk.Height;
            Color32[] pixels = new Color32[width * height];
            Texture2D add = new Texture2D(1, 1, TextureFormat.ARGB32, false);
            try
            {
                foreach (LibAPNG.Frame frame in apng.Frames)
                {
                    var fctl = frame.fcTLChunk;
                    int den = fctl.DelayDen == 0 ? 100 : fctl.DelayDen;

                    add.LoadImage(frame.GetStream().ToArray());
                    Color32[] addPixels = add.GetPixels32();

                    uint frameWidth = fctl.Width;
                    uint frameHeight = fctl.Height;
                    uint offsetX = fctl.XOffset;
                    uint offsetY = (uint)height - (fctl.YOffset + frameHeight);
                    Color32[] previous = fctl.DisposeOp == LibAPNG.DisposeOps.APNGDisposeOpPrevious ? new Color32[frameWidth * frameHeight] : null;

                    bool over = fctl.BlendOp == LibAPNG.BlendOps.APNGBlendOpOver;
                    for (uint y = 0, offset = 0; y < frameHeight; ++y)
                    {
                        for (uint x = 0; x < frameWidth; ++x)
                        {
                            long o = (y + offsetY) * width + x + offsetX;
                            if (previous != null) previous[offset] = pixels[o];
                            Color32 q = addPixels[offset++];
                            if (!over) { pixels[o] = q; continue; }
                            Color32 p = pixels[o];
                            int s = 255 - q.a, t = q.a;
                            pixels[o] = new Color32((byte)((p.r * s + q.r * t) / 255), (byte)((p.g * s + q.g * t) / 255), (byte)((p.b * s + q.b * t) / 255), (byte)((p.a * s + q.a * t) / 255));
                        }
                    }

                    frames.Add(MakeFrame(width, height, pixels, linear, firstOnly));
                    times.Add(fctl.DelayNum == 0 ? MinFrameTime : fctl.DelayNum / (float)den);
                    if (firstOnly) return;

                    if (fctl.DisposeOp == LibAPNG.DisposeOps.APNGDisposeOpBackground)
                    {
                        Color32 clear = new Color32(0, 0, 0, 0);
                        for (uint y = 0; y < frameHeight; ++y)
                            for (uint x = 0; x < frameWidth; ++x)
                                pixels[(y + offsetY) * width + x + offsetX] = clear;
                    }
                    else if (previous != null)
                    {
                        for (uint y = 0, offset = 0; y < frameHeight; ++y)
                            for (uint x = 0; x < frameWidth; ++x)
                                pixels[(y + offsetY) * width + x + offsetX] = previous[offset++];
                    }
                }
            }
            finally { UnityEngine.Object.Destroy(add); }
        }
    }
}
