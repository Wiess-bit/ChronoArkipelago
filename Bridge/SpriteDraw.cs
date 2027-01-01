using UnityEngine;

namespace ChronoArkAP.Bridge
{
    internal static class SpriteDraw
    {
        public static void DrawSprite(Rect rect, Sprite sprite)
        {
            if (sprite == null || sprite.texture == null) return;
            Texture tex = sprite.texture;
            Rect tr = sprite.textureRect;
            Rect uv = new Rect(
                tr.x / tex.width,
                tr.y / tex.height,
                tr.width / tex.width,
                tr.height / tex.height);
            GUI.DrawTextureWithTexCoords(rect, tex, uv, true);
        }
    }
}
