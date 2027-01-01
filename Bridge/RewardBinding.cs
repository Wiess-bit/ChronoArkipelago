using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Archipelago.MultiClient.Net.Enums;
using ChronoArkAP.AP;
using HarmonyLib;

namespace ChronoArkAP.Bridge
{
    internal static class RewardBinding
    {
        private sealed class Box
        {
            public int Id;
            public Box(int id) { Id = id; }
        }

        private static readonly ConditionalWeakTable<ItemBase, Box> _bindings =
            new ConditionalWeakTable<ItemBase, Box>();

        private static readonly ConditionalWeakTable<ItemBase, string> _ownMaskKeys =
            new ConditionalWeakTable<ItemBase, string>();

        private static readonly Dictionary<string, UnityEngine.Sprite> _resolvedSprites =
            new Dictionary<string, UnityEngine.Sprite>(StringComparer.Ordinal);

        private static readonly Dictionary<string, string> _resolvedNames =
            new Dictionary<string, string>(StringComparer.Ordinal);

        private static readonly Dictionary<string, string> _resolvedTooltipBodies =
            new Dictionary<string, string>(StringComparer.Ordinal);

        private static int _patched;

        internal static bool Enabled => Volatile.Read(ref _patched) > 0;

        private static FieldInfo _keyDictionaryField;
        private static readonly object _keyDictLock = new object();

        internal static void Bind(ItemBase item, int poolSlotLocationId)
        {
            if (item == null || poolSlotLocationId <= 0) return;
            try { _bindings.Add(item, new Box(poolSlotLocationId)); }
            catch (ArgumentException) { }
        }

        internal static bool TryGet(ItemBase item, out int poolSlotLocationId)
        {
            poolSlotLocationId = 0;
            if (item != null && _bindings.TryGetValue(item, out var bound) && bound != null && bound.Id > 0)
            {
                poolSlotLocationId = bound.Id;
                return true;
            }
            return false;
        }

        internal static void BindOwnMask(ItemBase item, int locId, string ownKey)
        {
            if (item == null || string.IsNullOrEmpty(ownKey)) return;
            try { _ownMaskKeys.Add(item, ownKey); }
            catch (ArgumentException) { }
        }

        internal static bool TryGetOwnMaskKey(ItemBase item, out string ownKey)
        {
            ownKey = null;
            if (item != null && _ownMaskKeys.TryGetValue(item, out var key) && !string.IsNullOrEmpty(key))
            {
                ownKey = key;
                return true;
            }
            return false;
        }

        internal static void Install(Harmony harmony)
        {
            try
            {
                var invType = typeof(InventoryManager);

                MethodInfo rewardMethod = null;
                foreach (var m in invType.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance))
                {
                    if (m.Name != nameof(InventoryManager.Reward)) continue;
                    var ps = m.GetParameters();
                    if (ps.Length == 1 && ps[0].ParameterType == typeof(List<ItemBase>))
                    {
                        rewardMethod = m;
                        break;
                    }
                }
                if (rewardMethod != null)
                {
                    harmony.Patch(rewardMethod,
                        prefix: new HarmonyMethod(typeof(RewardBinding).GetMethod(nameof(RewardPrefix),
                            BindingFlags.NonPublic | BindingFlags.Static)));
                    Plugin.Log("Patched InventoryManager.Reward(List) for reward binding");
                }

                MethodInfo rewardSingleMethod = null;
                foreach (var m in invType.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance))
                {
                    if (m.Name != nameof(InventoryManager.Reward)) continue;
                    var ps = m.GetParameters();
                    if (ps.Length == 1 && ps[0].ParameterType == typeof(ItemBase))
                    {
                        rewardSingleMethod = m;
                        break;
                    }
                }
                if (rewardSingleMethod != null)
                {
                    harmony.Patch(rewardSingleMethod,
                        prefix: new HarmonyMethod(typeof(RewardBinding).GetMethod(nameof(RewardSinglePrefix),
                            BindingFlags.NonPublic | BindingFlags.Static)));
                    Plugin.Log("Patched InventoryManager.Reward(ItemBase) for reward binding");
                }

                int patchedCount = 0;
                foreach (var m in typeof(SelectItemUI).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
                {
                    if (m.Name != nameof(SelectItemUI.Init)) continue;
                    var ps = m.GetParameters();
                    if (ps.Length >= 1 && ps[0].ParameterType == typeof(List<ItemBase>))
                    {
                        harmony.Patch(m,
                            prefix: new HarmonyMethod(typeof(RewardBinding).GetMethod(nameof(InitPrefix),
                                BindingFlags.NonPublic | BindingFlags.Static)));
                        patchedCount++;
                    }
                }
                Plugin.Log($"Patched SelectItemUI.Init overloads: {patchedCount}");

                MethodInfo ribInit = null;
                foreach (var m in typeof(RandomItemBtn).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
                {
                    if (m.Name != nameof(RandomItemBtn.Init)) continue;
                    var ribPs = m.GetParameters();
                    if (ribPs.Length == 1 && ribPs[0].ParameterType == typeof(ItemBase))
                    {
                        ribInit = m;
                        break;
                    }
                }
                if (ribInit != null)
                {
                    harmony.Patch(ribInit,
                        postfix: new HarmonyMethod(typeof(RewardBinding).GetMethod(nameof(RandomItemBtnInitPostfix),
                            BindingFlags.NonPublic | BindingFlags.Static)));
                    Plugin.Log("Patched RandomItemBtn.Init for reward binding");
                }
                else
                {
                    Plugin.Log("failed to find RandomItemBtn.Init(ItemBase)");
                }

                int getItemOverloads = 0;
                foreach (var getItemM in typeof(ItemBase).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (getItemM.Name != nameof(ItemBase.GetItem)) continue;
                    var getItemPs = getItemM.GetParameters();
                    if (getItemPs.Length >= 1 && getItemPs[0].ParameterType == typeof(string))
                    {
                        harmony.Patch(getItemM,
                            postfix: new HarmonyMethod(typeof(RewardBinding).GetMethod(nameof(ItemBaseGetItemPostfix),
                                BindingFlags.NonPublic | BindingFlags.Static)));
                        getItemOverloads++;
                    }
                }
                Plugin.Log($"Patched ItemBase.GetItem(string, ...) overloads: {getItemOverloads}");

                var getSpriteGetter = typeof(ItemBase).GetProperty(nameof(ItemBase.GetSprite))?.GetGetMethod(true);
                if (getSpriteGetter != null)
                {
                    harmony.Patch(getSpriteGetter,
                        postfix: new HarmonyMethod(typeof(RewardBinding).GetMethod(nameof(ItemBaseGetSpritePostfix),
                            BindingFlags.NonPublic | BindingFlags.Static)));
                    Plugin.Log("Patched ItemBase.GetSprite property getter for placeholder icons");
                }
                else
                {
                    Plugin.Log("failed to find ItemBase.GetSprite getter");
                }

                var getNameGetter = typeof(ItemBase).GetProperty(nameof(ItemBase.GetName))?.GetGetMethod(true);
                if (getNameGetter != null)
                {
                    harmony.Patch(getNameGetter,
                        postfix: new HarmonyMethod(typeof(RewardBinding).GetMethod(nameof(ItemBaseGetNamePostfix),
                            BindingFlags.NonPublic | BindingFlags.Static)));
                    Plugin.Log("Patched ItemBase.GetName property getter for AP own-slot names");
                }
                else
                {
                    Plugin.Log("failed to find ItemBase.GetName getter");
                }

                Interlocked.Increment(ref _patched);
            }
            catch (Exception e)
            {
                Plugin.Log($"RewardBinding.Install failed: {e}");
            }
        }

        private static bool RewardPrefix([HarmonyArgument(0)] List<ItemBase> items)
        {
            BindWindow(items);
            return true;
        }

        private static void RandomItemBtnInitPostfix(object __instance, ItemBase item)
        {
            try
            {
                if (__instance == null || item == null) return;
                string ik = item.itemkey;
                if (!APTables.IsAPPlaceholderKey(ik)) return;
                PlaceholderIcons.Ensure();
                var sprite = ik.StartsWith("AP_Prog_", StringComparison.Ordinal) ? PlaceholderIcons.Prog : PlaceholderIcons.Standard;
                if (sprite == null) return;
                item.IconPath = null;
                item.icon = sprite;
            }
            catch (Exception e)
            {
                Plugin.Log($"RandomItemBtnInitPostfix failed: {e}");
            }
        }

        // prevent recursion
        [ThreadStatic]
        private static bool _inGetItemPostfix;

        private static void ItemBaseGetItemPostfix([HarmonyArgument(0)] string key, ref ItemBase __result)
        {
            if (_inGetItemPostfix) return;
            _inGetItemPostfix = true;
            try
            {
                if (__result == null || !APTables.IsAPPlaceholderKey(key)) return;
                PlaceholderIcons.Ensure();
                var sprite = key.StartsWith("AP_Prog_", StringComparison.Ordinal) ? PlaceholderIcons.Prog : PlaceholderIcons.Standard;
                if (sprite == null) return;
                __result.IconPath = null;
                __result.icon = sprite;
            }
            catch (Exception e)
            {
                Plugin.Log($"ItemBaseGetItemPostfix failed: {e}");
            }
            finally
            {
                _inGetItemPostfix = false;
            }
        }

        // prevent recursion
        [ThreadStatic]
        private static bool _inGetSpritePostfix;

        private static UnityEngine.Sprite ResolveOwnKeySprite(string ownKey)
        {
            try
            {
                return ItemBase.GetItem(ownKey)?.GetSprite;
            }
            catch (Exception e)
            {
                Plugin.Log($"ResolveOwnKeySprite failed: {e}");
                return null;
            }
        }

        private static string ResolveOwnKeyItemName(string ownKey)
        {
            try
            {
                return ItemBase.GetItem(ownKey)?.GetName;
            }
            catch (Exception e)
            {
                Plugin.Log($"ResolveOwnKeyItemName failed: {e}");
                return null;
            }
        }

        internal static string ResolveOwnKeyTooltipBody(string ownKey)
        {
            if (_resolvedTooltipBodies.TryGetValue(ownKey, out var cached)) return cached;
            string body;
            try
            {
                var real = ItemBase.GetItem(ownKey);
                body = real != null ? $"{real.GetName}\n{real.GetDescription}" : "Character / Skill Unlock";
            }
            catch (Exception e)
            {
                Plugin.Log($"ResolveOwnKeyTooltipBody failed: {e}");
                body = "Character / Skill Unlock";
            }
            _resolvedTooltipBodies[ownKey] = body;
            return body;
        }

        private static void ItemBaseGetSpritePostfix(ItemBase __instance, ref UnityEngine.Sprite __result)
        {
            if (_inGetSpritePostfix) return;
            _inGetSpritePostfix = true;
            try
            {
                if (__instance == null) return;
                string ik = __instance.itemkey;
                if (!APTables.IsAPPlaceholderKey(ik)) return;

                if (TryGetOwnMaskKey(__instance, out var ownKey) && !ItemBridge.IsFriendshipItemKey(ownKey))
                {
                    if (_resolvedSprites.TryGetValue(ownKey, out var cached) && cached != null)
                    {
                        __result = cached;
                        return;
                    }
                    cached = ResolveOwnKeySprite(ownKey);
                    if (cached != null)
                    {
                        _resolvedSprites[ownKey] = cached;
                        __result = cached;
                        return;
                    }
                }
                PlaceholderIcons.Ensure();
                var sprite = ik.StartsWith("AP_Prog_", StringComparison.Ordinal) ? PlaceholderIcons.Prog : PlaceholderIcons.Standard;
                if (sprite != null) __result = sprite;
            }
            catch (Exception e)
            {
                Plugin.Log($"ItemBaseGetSpritePostfix failed: {e}");
            }
            finally
            {
                _inGetSpritePostfix = false;
            }
        }

        // prevent recursion
        [ThreadStatic]
        private static bool _inGetNamePostfix;

        private static void ItemBaseGetNamePostfix(ItemBase __instance, ref string __result)
        {
            if (_inGetNamePostfix) return;
            _inGetNamePostfix = true;
            try
            {
                if (__instance == null || !TryGetOwnMaskKey(__instance, out var ownKey)) return;
                if (ItemBridge.IsFriendshipItemKey(ownKey))
                {
                    __result = CharacterLock.CharacterDataPrefix + CharacterLock.DisplayName(ownKey);
                    return;
                }
                if (!_resolvedNames.TryGetValue(ownKey, out var cached))
                {
                    cached = ResolveOwnKeyItemName(ownKey);
                    if (cached != null) _resolvedNames[ownKey] = cached;
                }
                if (!string.IsNullOrEmpty(cached)) __result = cached;
            }
            catch (Exception e)
            {
                Plugin.Log($"ItemBaseGetNamePostfix failed: {e}");
            }
            finally
            {
                _inGetNamePostfix = false;
            }
        }

        private static bool RewardSinglePrefix(object[] __args)
        {
            try
            {
                if (!ReplacementPatches.Enabled || __args == null || __args.Length < 1) return true;
                if (!(__args[0] is ItemBase single)) return true;

                var wrapper = new List<ItemBase> { single };
                BindWindow(wrapper);
                if (wrapper.Count == 1) __args[0] = wrapper[0];
                return !ConsumeForeignRewardItem(wrapper.Count == 1 ? wrapper[0] : single);
            }
            catch (Exception e)
            {
                Plugin.Log($"RewardSinglePrefix failed: {e}");
                return true;
            }
        }

        private static bool ConsumeForeignRewardItem(ItemBase item)
        {
            try
            {
                if (item == null || !ReplacementPatches.Enabled) return false;
                string ik = item.itemkey;
                bool isPlaceholder = APTables.IsAPPlaceholderKey(ik);
                bool hasBinding = TryGet(item, out var locId) && locId > 0;
                int ownerSlot = -1;
                bool foreign = hasBinding && (!APConnection.TryGetScoutOwner(locId, out ownerSlot) || ownerSlot != APConnection.OwnSlotId);
                if (!foreign && !isPlaceholder) return false;

                PlaceholderIcons.Ensure();
                int flags = 0;
                string rewardName = null;
                if (hasBinding) APConnection.TryGetScoutItemInfo(locId, out rewardName, out flags);

                var toastSprite = (flags & (int)ItemFlags.Advancement) != 0 ? PlaceholderIcons.Prog : PlaceholderIcons.Standard;

                if (hasBinding)
                {
                    int poolNum = APTables.PoolSlotNumber(locId);
                    ItemBridge.EnqueueLocationCheck($"Item Reward {poolNum}");
                    string shown = string.IsNullOrEmpty(rewardName) ? "Multi-World Item" : rewardName;
                    int sent = SaveStore.BumpMultiWorldSent();
                    string slotName = APConnection.GetSlotName(ownerSlot);
                    Plugin.Log($"[reward-choke] blocked {shown} for slot {slotName} (Reward); multi-world sent: {sent}");
                    ToastOverlay.Show($"Sent {shown} to {slotName} (Item Reward {poolNum})", true, toastSprite);
                }
                else
                {
                    Plugin.Log($"[reward-choke] blocked unbound placeholder {ik} in Reward");
                    ToastOverlay.Show("Multi-World Item check sent!", true, toastSprite);
                }
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log($"ConsumeForeignRewardItem failed: {e}");
                return false;
            }
        }

        private static void InitPrefix([HarmonyArgument(0)] List<ItemBase> items) => BindWindow(items);

        private static void BindWindow(List<ItemBase> items)
        {
            if (!ReplacementPatches.Enabled || items == null) return;

            var uncheckedPool = APTables.UncheckedPoolSlotIds();
            var assignedInWindow = new HashSet<int>();

            foreach (var existing in items)
            {
                if (existing != null && TryGet(existing, out var boundId) && boundId > 0)
                    assignedInWindow.Add(boundId);
            }

            for (int i = 0; i < items.Count; i++)
            {
                var displayed = items[i];
                if (displayed == null || !APTables.IsAPItemKey(displayed.itemkey)) continue;

                int slotId = 0;
                foreach (int id in uncheckedPool)
                {
                    if (!assignedInWindow.Contains(id))
                    {
                        slotId = id;
                        break;
                    }
                }
                if (slotId > 0)
                {
                    assignedInWindow.Add(slotId);
                    APTables.MarkPoolSlotOffered(slotId);
                    ApplyVisualReplacement(items, i, displayed, slotId);
                }
            }
        }

        private static void ApplyVisualReplacement(List<ItemBase> items, int index, ItemBase displayed, int slotId)
        {
            try
            {
                bool foreign = !APConnection.TryGetScoutOwner(slotId, out var ownerSlot)
                               || ownerSlot != APConnection.OwnSlotId;

                if (foreign)
                {
                    PlaceholderIcons.Ensure();
                    APConnection.TryGetScoutItemInfo(slotId, out _, out var flags);

                    bool prog = (flags & (int)ItemFlags.Advancement) != 0;
                    var placeholderSprite = prog ? PlaceholderIcons.Prog : PlaceholderIcons.Standard;

                    var placeholderItem = ItemBase.GetItem(APTables.ResolvePlaceholderKey(displayed, prog));
                    if (placeholderItem != null && index >= 0 && index < items.Count)
                    {
                        placeholderItem.icon = placeholderSprite;
                        OverrideDisplayName(placeholderItem, "Multi-World Item");
                        items[index] = placeholderItem;
                        Bind(placeholderItem, slotId);
                    }
                    else
                    {
                        displayed.icon = placeholderSprite;
                        OverrideDisplayName(displayed, "Multi-World Item");
                    }
                }
                else if (APConnection.TryGetScoutItemInfo(slotId, out var scoutedKey, out var flags))
                {
                    bool isProg = (flags & (int)ItemFlags.Advancement) != 0;
                    var carrier = ItemBase.GetItem(APTables.ResolvePlaceholderKey(displayed, isProg));
                    if (carrier != null && index >= 0 && index < items.Count)
                    {
                        items[index] = carrier;
                        BindOwnMask(carrier, slotId, scoutedKey);
                        Bind(carrier, slotId);
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Log($"ApplyVisualReplacement failed for slot {slotId}: {e}");
            }
        }

        private static void OverrideDisplayName(ItemBase item, string newName)
        {
            try
            {
                FieldInfo fi = _keyDictionaryField;
                if (fi == null)
                {
                    lock (_keyDictLock)
                    {
                        if (_keyDictionaryField == null)
                            _keyDictionaryField = typeof(ItemBase).GetField("KeyDictionary",
                                BindingFlags.Instance | BindingFlags.NonPublic); // protected in game assembly
                        fi = _keyDictionaryField;
                    }
                }
                if (fi?.GetValue(item) is Dictionary<string, object> dict)
                    dict["name"] = newName;
            }
            catch (Exception e)
            {
                Plugin.Log($"OverrideDisplayName failed: {e}");
            }
        }
    }
}
