using System;
using HarmonyLib;
using Archipelago.MultiClient.Net.Enums;
using ChronoArkAP.AP;

namespace ChronoArkAP.Bridge
{
    internal static class RandomEventPreview
    {
        private static int _patched;

        private static FieldEventSelectButton _previewed;
        private static string _previewedOriginal;

        internal static void Install(Harmony harmony)
        {
            try
            {
                var t = typeof(FieldEventSelectButton);
                var enter = AccessTools.Method(t, "OnPointerEnter");
                var exit = AccessTools.Method(t, "OnPointerExit");

                int applied = 0;
                if (enter != null)
                {
                    harmony.Patch(enter, postfix: new HarmonyMethod(typeof(RandomEventPreview), nameof(EnterPostfix)));
                    applied++;
                }
                if (exit != null)
                {
                    harmony.Patch(exit, postfix: new HarmonyMethod(typeof(RandomEventPreview), nameof(ExitPostfix)));
                    applied++;
                }
                _patched = applied;
                Plugin.Log(string.Format("[event-preview] FieldEventSelectButton hover preview: {0} patch(es) applied", applied));
            }
            catch (Exception ex)
            {
                Plugin.Log("[event-preview] install failed: " + ex);
            }
        }

        public static void EnterPostfix(FieldEventSelectButton __instance)
        {
            try
            {
                RestorePreview();

                if (!ReplacementPatches.Enabled) return;
                if (__instance == null) return;

                long nextDrop = ReplacementPatches.EligibleDropsSeen + 1;
                if ((nextDrop % 2L) != 1L) return;

                if (APTables.NextUncheckedPoolSlotId() == 0) return;

                var desc = __instance.Desc; 
                if (desc == null) return;

                _previewed = __instance;
                _previewedOriginal = desc.text;
                desc.text = _previewedOriginal + "\n" + BuildPreview();
            }
            catch (Exception ex)
            {
                Plugin.Log("[event-preview] EnterPostfix error: " + ex.Message);
            }
        }

        public static void ExitPostfix(FieldEventSelectButton __instance)
        {
            RestorePreview();
        }

        private static string BuildPreview()
        {
            int checkId = APTables.NextUncheckedPoolSlotId();
            if (checkId == 0) return null;

            string ownerName = "?";
            int owner;
            if (APConnection.TryGetScoutOwner(checkId, out owner))
            {
                var n = APConnection.GetSlotName(owner);
                if (!string.IsNullOrEmpty(n)) ownerName = n;
            }

            string rewardName = null;
            string colorHex = "#FFFFFF";
            int flags;
            string scouted;
            if (APConnection.TryGetScoutItemInfo(checkId, out scouted, out flags))
            {
                if (!string.IsNullOrEmpty(scouted)) rewardName = scouted;
                var f = (ItemFlags)flags;
                if ((f & ItemFlags.Advancement) != 0) colorHex = "#AF99EF";
                else if ((f & ItemFlags.NeverExclude) != 0) colorHex = "#00FFFF";
                else if ((f & ItemFlags.Trap) != 0) colorHex = "#FF4444";
            }

            if (!string.IsNullOrEmpty(rewardName))
            {
                string colorTag = "<" + "color=" + colorHex + ">" + rewardName + "</color>";
                return "[AP Check] next eligible drop -- For: " + ownerName + "\nReward: " + colorTag;
            }
            return "[AP Check] next eligible drop will claim an unchecked Archipelago check";
        }

        private static void RestorePreview()
        {
            var prev = _previewed;
            string original = _previewedOriginal;
            _previewed = null;
            _previewedOriginal = null;
            if (prev == null || original == null) return;
            try
            {
                var desc = prev.Desc;
                if (desc != null) desc.text = original;
            }
            catch
            {
            }
        }
    }
}
