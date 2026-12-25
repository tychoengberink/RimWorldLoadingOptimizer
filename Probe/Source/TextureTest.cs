using System;
using System.Collections.Generic;
using System.Linq;
using LudeonTK;
using Unity.Collections;
using UnityEngine;
using Verse;
using Texture2D = UnityEngine.Texture2D;
using RenderTexture = UnityEngine.RenderTexture;

namespace MenuProbe
{
    public static class TextureTest
    {
        private static readonly Dictionary<string, Texture2D> made = new Dictionary<string, Texture2D>();
        private static Texture2D content;
        private static string contentPath;

        private static Texture2D Make(string name, int size, bool mips, bool generateOnCard = false)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, mips) { name = "RloTest_" + name };
            var pixels = new Color32[size * size];
            for (var i = 0; i < pixels.Length; i++)
            {
                int x = i % size * 8 / size, y = i / size * 8 / size;
                pixels[i] = new Color32((byte)(x * 32), (byte)(y * 32), (byte)((x ^ y) * 32), 255);
            }
            texture.SetPixels32(pixels);
            texture.Apply(!generateOnCard);
            if (generateOnCard) GenTexture.GenerateMipmaps(texture, 1);
            return made[name] = texture;
        }

        public static void Prepare()
        {
            foreach (var name in new[] { "small-copy", "small-read", "small-free" }) Make(name, 64, false);
            foreach (var name in new[] { "copy", "copy-part", "read", "free", "change", "change-free", "raw", "rawset", "compress", "png", "read-copy", "resize", "readpixels", "mips-later" }) Make(name, 512, true);
            Make("mips-on-card", 512, true, true);
            contentPath = "UI/Commands/DesirePower";
            content = ContentFinder<Texture2D>.Get(contentPath, false);
            if (content == null) { Log.Error("[TexTest] no content texture"); return; }
            var old = content.GetPixels32();
            content.SetPixels32(old.Select(p => new Color32(255, 0, p.b, 255)).ToArray());
            content.Apply(true, true);
        }

        private static string Look(Texture2D texture) => string.Join(" / ", new[] { 512, 64, 16 }.Select(size => Look(texture, size))) + $" {texture.width}x{texture.height} {texture.format} mips {texture.mipmapCount} readable {texture.isReadable}";

        private static string Look(Texture2D texture, int size)
        {
            var target = new RenderTexture(size, size, 24); target.Create();
            RenderTexture.active = target;
            GL.Clear(true, true, new Color(1f, 0f, 1f, 1f));
            UnityEngine.Graphics.Blit(texture, target);
            RenderTexture.active = target;
            var read = new Texture2D(size, size, TextureFormat.RGBA32, false);
            read.ReadPixels(new Rect(0, 0, size, size), 0, 0);
            RenderTexture.active = null;
            var bytes = read.GetRawTextureData();
            var hash = 14695981039346656037UL;
            var sums = new long[4];
            for (var i = 0; i < bytes.Length; i++) { hash = (hash ^ bytes[i]) * 1099511628211UL; sums[i % 4] += bytes[i]; }
            return $"{hash:x} colour {string.Join(",", sums.Select(s => s / (size * size)))}";
        }

        private static RenderTexture Red(int size)
        {
            var target = new RenderTexture(size, size, 0, RenderTextureFormat.ARGB32); target.Create();
            RenderTexture.active = target;
            GL.Clear(true, true, new Color(1f, 0.25f, 0f, 1f));
            RenderTexture.active = null;
            return target;
        }

        private static void Case(string name, Action<Texture2D> work)
        {
            var texture = made[name];
            try { work(texture); Log.Message($"[TexTest] {name}: {Look(texture)}"); }
            catch (Exception e) { Log.Message($"[TexTest] {name}: {e.GetType().Name} {e.Message}"); }
        }

        private static string Sum(IEnumerable<Color32> pixels) { var h = 14695981039346656037UL; foreach (var p in pixels) h = (h ^ (uint)(p.r | p.g << 8 | p.b << 16 | p.a << 24)) * 1099511628211UL; return h.ToString("x"); }

        public static void Run()
        {
            foreach (var name in made.Keys) Log.Message($"[TexTest-state] {name}: gpu {(made[name].CoreTexture.GpuResource == null ? "no" : "yes")} key {made[name].CoreTexture.CacheKey ?? "-"} cpu {made[name].CoreTexture.CpuData?.HasData}");
            Log.Message($"[TexTest-state] content: gpu {(content.CoreTexture.GpuResource == null ? "no" : "yes")} cpu {content.CoreTexture.CpuData?.HasData}");
            Case("small-copy", t => UnityEngine.Graphics.CopyTexture(Red(64), t));
            Case("small-read", t => Log.Message("[TexTest] small-read pixels " + Sum(t.GetPixels32())));
            Case("small-free", t => t.Apply(false, true));
            Case("copy", t => UnityEngine.Graphics.CopyTexture(Red(512), 0, 0, t, 0, 0));
            Case("copy-part", t => UnityEngine.Graphics.CopyTexture(Red(512), 0, 0, 0, 0, 256, 256, t, 0, 0, 128, 128));
            Case("read", t => Log.Message("[TexTest] read pixels " + Sum(t.GetPixels32()) + " mip2 " + Sum(t.GetPixels32(2))));
            Case("read-copy", t => { t.GetPixels32(); UnityEngine.Graphics.CopyTexture(Red(512), 0, 0, t, 0, 0); });
            Case("free", t => t.Apply(false, true));
            Case("change", t => { for (var i = 0; i < 512 * 200; i++) t.SetPixel(i % 512, i / 512, Color.white); t.Apply(); });
            Case("change-free", t => { for (var i = 0; i < 512 * 200; i++) t.SetPixel(i % 512, i / 512, Color.yellow); t.Apply(true, true); });
            Case("raw", t => { NativeArray<byte> raw = t.GetRawTextureData<byte>(); for (var i = 0; i < 512 * 512 * 2; i++) raw[i] = 200; t.Apply(false); });
            Case("rawset", t => { var raw = t.GetRawTextureData(); for (var i = 0; i < raw.Length / 2; i++) raw[i] = 90; t.LoadRawTextureData(raw); t.Apply(false); });
            Case("compress", t => t.Compress(true));
            Case("png", t => { var png = t.EncodeToPNG(); var again = new Texture2D(2, 2); again.LoadImage(png); Log.Message("[TexTest] png pixels " + Sum(again.GetPixels32())); });
            Case("resize", t => { t.Reinitialize(128, 128); t.SetPixels32(Enumerable.Repeat(new Color32(9, 200, 30, 255), 128 * 128).ToArray()); t.Apply(); });
            Case("readpixels", t => { RenderTexture.active = Red(512); t.ReadPixels(new Rect(0, 0, 256, 512), 0, 0); RenderTexture.active = null; t.Apply(); });
            Case("mips-later", t => GenTexture.GenerateMipmaps(t, 1));
            Case("mips-on-card", t => { });
            Log.Message($"[TexTest] content: {Look(content)}");
            Log.Message("[TexTest] ready");
        }
    }
}
