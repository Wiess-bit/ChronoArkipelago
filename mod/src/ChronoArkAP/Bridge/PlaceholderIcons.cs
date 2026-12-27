using System;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace ChronoArkAP.Bridge
{
    internal static class PlaceholderIcons
    {
        private const int Size = 64; 

        internal static Sprite Standard;
        internal static Sprite Prog;

        private static readonly Color DiscColor = new Color(0.427f, 0.545f, 0.910f, 1f); 
        private static readonly Color ArrowColor = new Color(1f, 1f, 1f, 1f);

        internal static void Ensure()
        {
            if (Standard != null) return;

            var tex = LoadEmbeddedTexture("archipelago.png");
            if (tex != null)
            {
                Standard = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height),
                    new Vector2(0.5f, 0.5f), 100f);
            }
            else
            {
                Plugin.Log("WARN: archipelago.png resource not found; procedural disc fallback");
                Standard = Build(false);
            }

            var progTex = LoadDiskTexture("Assets", "Progression.png");
            bool progFromDisk = progTex != null;
            if (progTex == null) progTex = LoadEmbeddedTexture("Progression.png");
            if (progTex != null)
            {
                Prog = Sprite.Create(progTex, new Rect(0, 0, progTex.width, progTex.height),
                    new Vector2(0.5f, 0.5f), 100f);
                Plugin.Log("PlaceholderIcons: Progression.png loaded (" +
                    (progFromDisk ? "disk" : "embedded") +
                    ", " + progTex.width + "x" + progTex.height + ", Bilinear)");
            }
            else
            {
                Plugin.Log("WARN: Progression.png not found (disk or embedded); procedural arrow disc fallback");
                Prog = Build(true);
            }
        }

        private static Texture2D LoadDiskTexture(string subDir, string fileName)
        {
            try
            {
                var loc = typeof(PlaceholderIcons).Assembly.Location;
                if (string.IsNullOrWhiteSpace(loc)) return null;
                string asmDir;
                try { asmDir = Path.GetDirectoryName(loc); }
                catch (ArgumentException) { return null; }
                if (string.IsNullOrWhiteSpace(asmDir)) return null;
                var modDir = Directory.GetParent(asmDir);
                if (modDir == null) return null;
                var file = Path.Combine(modDir.FullName, subDir, fileName);
                if (!File.Exists(file)) return null;
                var bytes = File.ReadAllBytes(file);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (tex.LoadImage(bytes))
                {
                    tex.name = "ChronoArkAP_Progression_Disk";
                    tex.filterMode = FilterMode.Bilinear;
                    return tex;
                }
                UnityEngine.Object.Destroy(tex);
            }
            catch (Exception ex)
            {
                Plugin.Log("WARN: could not load disk asset " + subDir + "/" + fileName + ": " + ex.Message);
            }
            return null;
        }

        private static Texture2D LoadEmbeddedTexture(string suffix)
        {
            var asm = typeof(PlaceholderIcons).Assembly;
            foreach (var name in asm.GetManifestResourceNames())
            {
                if (!name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                using (var s = asm.GetManifestResourceStream(name))
                using (var ms = new MemoryStream())
                {
                    if (s == null) continue;
                    s.CopyTo(ms);
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (tex.LoadImage(ms.ToArray()))
                    {
                        tex.name = "ChronoArkAP_Archipelago";
                        tex.filterMode = FilterMode.Bilinear;
                        return tex;
                    }
                    UnityEngine.Object.Destroy(tex);
                }
            }
            return null;
        }

        private static Sprite BuildArrowOverlay(Texture2D src)
        {
            int w = src.width, h = src.height;
            var px = src.GetPixels();

            for (int gy = 24; gy <= 56; gy++)
            {
                int halfGrid;
                if (gy >= 44) halfGrid = (56 - gy) * 2 + 2;   
                else halfGrid = 4;                              

                int y0 = gy * h / Size;
                int y1 = ((gy + 1) * h + Size - 1) / Size;       
                if (y1 > h) y1 = h;
                float halfPx = (halfGrid + 0.5f) * w / (float)Size;
                float cx = w * 0.5f;

                for (int y = y0; y < y1; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        if (Math.Abs(x + 0.5f - cx) <= halfPx)
                            px[y * w + x] = ArrowColor;
                    }
                }
            }

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.name = "ChronoArkAP_Archipelago_Prog";
            tex.filterMode = FilterMode.Bilinear;
            tex.SetPixels(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Sprite Build(bool arrow)
        {
            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
            tex.name = arrow ? "ChronoArkAP_MultiWorld_Prog" : "ChronoArkAP_MultiWorld";
            tex.filterMode = FilterMode.Point;

            var px = new Color[Size * Size];
            float c = (Size - 1) * 0.5f;
            float discR = Size * 0.42f;
            float discR2 = discR * discR;

            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    float dx = x - c, dy = y - c;
                    if (dx * dx + dy * dy <= discR2) px[y * Size + x] = DiscColor;
                }
            }

            if (arrow)
            {
                for (int y = 24; y < 57; y++)
                {
                    int halfWidth;
                    if (y >= 44) halfWidth = (56 - y) * 2 + 2;      
                    else halfWidth = 4;                               
                    for (int x = 0; x < Size; x++)
                    {
                        if (Math.Abs(x - (int)c) <= halfWidth)
                            px[y * Size + x] = ArrowColor;
                    }
                }
            }

            tex.SetPixels(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, Size, Size), new Vector2(0.5f, 0.5f), Size);
        }
    }
}
