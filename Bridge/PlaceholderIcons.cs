using System;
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

            var tex = TextureLoader.LoadEmbedded("archipelago.png");
            if (tex != null)
            {
                tex.name = "ChronoArkAP_Archipelago";
                Standard = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height),
                    new Vector2(0.5f, 0.5f), 100f);
            }
            else
            {
                Plugin.Log("archipelago.png not found; procedural disc fallback");
                Standard = Build(false);
            }

            var progTex = TextureLoader.LoadFromModFolder("Assets", "Progression.png")
                          ?? TextureLoader.LoadEmbedded("Progression.png");
            if (progTex != null)
            {
                progTex.name = "ChronoArkAP_Progression";
                Prog = Sprite.Create(progTex, new Rect(0, 0, progTex.width, progTex.height),
                    new Vector2(0.5f, 0.5f), 100f);
            }
            else
            {
                Plugin.Log("Progression.png not found; procedural arrow disc fallback");
                Prog = Build(true);
            }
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
                    int halfWidth = y >= 44 ? (56 - y) * 2 + 2 : 4;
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
