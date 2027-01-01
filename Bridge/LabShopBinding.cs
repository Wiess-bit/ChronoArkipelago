using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Archipelago.MultiClient.Net.Enums;
using ChronoArkAP.AP;
using HarmonyLib;
using UnityEngine;

namespace ChronoArkAP.Bridge
{
    internal static class LabShopBinding
    {
        private static readonly ConditionalWeakTable<ArkUpgradeButton, string> _shopNames =
            new ConditionalWeakTable<ArkUpgradeButton, string>();

        internal static void Install(Harmony harmony)
        {
            try
            {
                var initMethod = AccessTools.Method(typeof(ArkUpgrade), nameof(ArkUpgrade.Init), Type.EmptyTypes);
                if (initMethod == null)
                    Plugin.Log("failed to patch ArkUpgrade.Init()");
                else
                    harmony.Patch(initMethod, postfix: new HarmonyMethod(typeof(LabShopBinding), nameof(InitPostfix)));

                var enterMethod = AccessTools.Method(typeof(ArkUpgradeButton), nameof(ArkUpgradeButton.OnPointerEnter), Type.EmptyTypes);
                if (enterMethod == null)
                    Plugin.Log("failed to patch ArkUpgradeButton.OnPointerEnter()");
                else
                    harmony.Patch(enterMethod, prefix: new HarmonyMethod(typeof(LabShopBinding), nameof(OnPointerEnterPrefix)));

                Plugin.Log("LabShopBinding installed");
            }
            catch (Exception ex)
            {
                Plugin.Log($"LabShopBinding install failed: {ex}");
            }
        }

        private static bool ResolveScout(string shopCheckName, out bool foreign,
            out string ownerName, out string rewardName, out int flags)
        {
            foreign = true;
            ownerName = "?";
            rewardName = "?";
            flags = 0;
            if (string.IsNullOrEmpty(shopCheckName)) return false;

            if (!APTables.TryGetLocationId(shopCheckName, out int locId)) return false;

            if (APConnection.TryGetScoutOwner(locId, out int ownerSlot))
            {
                foreign = ownerSlot != APConnection.OwnSlotId;
                var n = APConnection.GetSlotName(ownerSlot);
                if (!string.IsNullOrEmpty(n)) ownerName = n;
            }

            if (APConnection.TryGetScoutItemInfo(locId, out string scouted, out int scoutFlags))
            {
                if (!string.IsNullOrEmpty(scouted)) rewardName = scouted;
                flags = scoutFlags;
            }
            return true;
        }

        private static void InitPostfix(ArkUpgrade __instance)
        {
            try
            {
                if (__instance == null || !APTables.ShopChecksEnabled) return;

                List<string> names = APTables.UncheckedShopCheckNames();
                if (names == null || names.Count == 0) return;

                List<ArkUpgradeButton> buttons = __instance.ItemButtons;
                if (buttons == null || buttons.Count == 0) return;

                PlaceholderIcons.Ensure();
                int limit = Math.Min(buttons.Count, names.Count);
                int done = 0;
                for (int i = 0; i < limit; i++)
                {
                    ArkUpgradeButton b = buttons[i];
                    if (b == null) continue;
                    try
                    {
                        bool resolved = ResolveScout(names[i], out bool foreign, out _, out string rewardName, out int flags);

                        bool showPlaceholder = !resolved || foreign;
                        bool prog = resolved && ((ItemFlags)flags & ItemFlags.Advancement) != 0;

                        if (b.Icon != null)
                        {
                            if (showPlaceholder)
                            {
                                b.Icon.sprite = prog ? PlaceholderIcons.Prog : PlaceholderIcons.Standard;
                            }
                            else
                            {
                                var sp = ItemBase.GetItem(rewardName)?.GetSprite;
                                if (sp != null) b.Icon.sprite = sp;
                            }
                        }
                        if (b.NameText != null)
                        {
                            if (showPlaceholder)
                            {
                                b.NameText.text = "Multi-World Item";
                            }
                            else
                            {
                                var real = ItemBase.GetItem(rewardName);
                                string rn = null;
                                try { rn = real?.GetName; }
                                catch { rn = null; }
                                b.NameText.text = !string.IsNullOrEmpty(rn) ? rn : rewardName;
                            }
                        }
                        try { _shopNames.Add(b, names[i]); }
                        catch (ArgumentException) { }
                        done++;
                    }
                    catch (Exception ex)
                    {
                        Plugin.Log($"LabShopBinding slot override failed: {ex}");
                    }
                }
                if (done > 0)
                    Plugin.Log($"LabShopBinding: overrode {done} of {names.Count} uncollected Shop Check slots in the lab shop list");
            }
            catch (Exception ex)
            {
                Plugin.Log($"LabShopBinding Init postfix failed: {ex}");
            }
        }

        private static bool OnPointerEnterPrefix(ArkUpgradeButton __instance)
        {
            if (__instance == null || !_shopNames.TryGetValue(__instance, out string shopCheckName))
                return true;

            try
            {
                if (__instance.OverEffect != null && __instance.button != null && __instance.button.interactable)
                    __instance.OverEffect.SetActive(true);

                ResolveScout(shopCheckName, out bool foreign, out string ownerName, out string rewardName, out int flags);

                if (!foreign)
                {
                    var real = ItemBase.GetItem(rewardName);
                    if (real != null)
                    {
                        ToolTipWindow.itemTooltip(__instance.transform, real);
                        return false;
                    }
                }

                ToolTipWindow.NewToolTip(__instance.transform,
                    "Multi-World Item\n" + APTables.ScoutRewardLine(ownerName, rewardName, flags),
                    500, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f));
            }
            catch (Exception ex)
            {
                Plugin.Log($"LabShopBinding hover tooltip failed: {ex}");
            }
            return false;
        }
    }
}
