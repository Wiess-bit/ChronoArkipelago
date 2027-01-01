using System;
using System.Collections.Generic;
using GameDataEditor;
using HarmonyLib;

namespace ChronoArkAP.Bridge
{
    internal static class ScrollImagePadding
    {
        internal static void Install(Harmony harmony)
        {
            var target = AccessTools.Method(typeof(PlayData), nameof(PlayData.init), Type.EmptyTypes);
            if (target == null)
            {
                Plugin.Log("failed to patch PlayData.init()");
                return;
            }

            harmony.Patch(target, prefix: new HarmonyMethod(typeof(ScrollImagePadding), nameof(PadSpritesPrefix)));
            Plugin.Log("patched PlayData.init (scroll sprite padding)");
        }

        private static void PadSpritesPrefix()
        {
            try
            {
                GDEDataManager.GetAllDataKeysBySchema(GDESchemaKeys.Item_Scroll, out var keys);
                if (keys == null || keys.Count == 0) return;

                var master = GDEDataManager.masterData;
                if (master == null || !master.TryGetValue("Image_Scrolls", out var obj)) return;
                if (!(obj is Dictionary<string, object> dict)) return;
                if (!dict.TryGetValue("Sprites", out var field) || !(field is List<object> list)) return;

                while (list.Count < keys.Count && list.Count > 0)
                    list.Add(list[0]);
            }
            catch (Exception ex)
            {
                Plugin.Log($"Scroll sprite padding failed: {ex.Message}");
            }
        }
    }
}
