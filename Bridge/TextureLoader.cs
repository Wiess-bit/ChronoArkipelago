using System;
using System.IO;
using UnityEngine;

namespace ChronoArkAP.Bridge
{
    // single home for our two texture sources: embedded manifest resources and
    // files shipped next to the deployed dll (Mod/<id>/Assets/...)
    internal static class TextureLoader
    {
        internal static Texture2D LoadEmbedded(string suffix)
        {
            var asm = typeof(TextureLoader).Assembly;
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
                        tex.filterMode = FilterMode.Bilinear;
                        return tex;
                    }
                    UnityEngine.Object.Destroy(tex);
                }
            }
            return null;
        }

        internal static Texture2D LoadFromModFolder(string subDir, string fileName)
        {
            try
            {
                var loc = typeof(TextureLoader).Assembly.Location;
                if (string.IsNullOrWhiteSpace(loc)) return null;

                string asmDir;
                try { asmDir = Path.GetDirectoryName(loc); }
                catch (ArgumentException) { return null; }
                if (string.IsNullOrWhiteSpace(asmDir)) return null;

                var modDir = Directory.GetParent(asmDir);
                if (modDir == null) return null;

                var file = Path.Combine(modDir.FullName, subDir, fileName);
                if (!File.Exists(file)) return null;

                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (tex.LoadImage(File.ReadAllBytes(file)))
                {
                    tex.filterMode = FilterMode.Bilinear;
                    return tex;
                }
                UnityEngine.Object.Destroy(tex);
            }
            catch (Exception ex)
            {
                Plugin.Log($"asset load failed: {subDir}/{fileName} ({ex.Message})");
            }
            return null;
        }
    }
}