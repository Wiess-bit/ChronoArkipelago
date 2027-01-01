using ChronoArkAP.Bridge;
using UnityEngine;

namespace ChronoArkAP.UI
{
    internal static class DrawerGui
    {
        private static Texture2D _emblemTex;
        private static bool _emblemLoaded;

        internal static Texture2D EmblemTexture
        {
            get
            {
                if (!_emblemLoaded)
                {
                    _emblemLoaded = true;
                    _emblemTex = LoadEmblemTexture();
                }
                return _emblemTex;
            }
        }

        private static Texture2D LoadEmblemTexture()
        {
            var tex = TextureLoader.LoadEmbedded("archipelago.png")
                      ?? TextureLoader.LoadFromModFolder("Assets", "archipelago.png");
            if (tex == null)
            {
                Plugin.Log("archipelago.png emblem not found; AP toggle renders text only");
                return null;
            }

            tex.name = "ChronoArkAP_Archipelago_Emblem";
            tex.hideFlags = HideFlags.HideAndDontSave;
            return tex;
        }
    }
}
