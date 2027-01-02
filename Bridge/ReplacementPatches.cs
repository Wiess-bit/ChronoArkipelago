using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using Archipelago.MultiClient.Net.Enums;
using ChronoArkAP.AP;
using HarmonyLib;

namespace ChronoArkAP.Bridge
{
    internal static class ReplacementPatches
    {
        private static bool _enabled;
        private static int _patched;
        private static long _eligibleDropsSeenThisRun;
        private static int _addNewItemDepth;
        private static bool _noPoolSlotWarned;

        internal static bool Enabled => _enabled;
        internal static long EligibleDropsSeen => Interlocked.Read(ref _eligibleDropsSeenThisRun);

        internal static bool InOwnGrant;
        internal static bool InEquipSwap;

        private static readonly HashSet<ItemBase> _knownRunItems = new HashSet<ItemBase>();

        internal static void ResetRunCounter()
        {
            Interlocked.Exchange(ref _eligibleDropsSeenThisRun, 0L);
            InEquipSwap = false;
            _addNewItemDepth = 0;
            _knownRunItems.Clear();
        }

        internal static void RegisterKnownItem(ItemBase item)
        {
            if (item != null) _knownRunItems.Add(item);
        }

        internal static void Install(Harmony harmony)
        {
            try
            {
                var t = typeof(InventoryManager);

                TryPatch(harmony,
                    AccessTools.Method(t, "AddNewItem", new[] { typeof(ItemBase) }),
                    nameof(ChokeAddNewItemBase), nameof(AddNewItemBasePostfix), nameof(AddNewItemDepthFinalizer));
                TryPatch(harmony,
                    AccessTools.Method(t, "AddNewItem", new[] { typeof(int), typeof(ItemBase) }),
                    nameof(ChokeAddNewItemInt), nameof(AddNewItemIntPostfix), nameof(AddNewItemDepthFinalizer));

                TryPatch(harmony, AccessTools.Method(t, "DelItem", new[] { typeof(ItemBase) }), nameof(DelItemBasePrefix));
                TryPatch(harmony, AccessTools.Method(t, "DelItem", new[] { typeof(int) }), nameof(DelItemIndexPrefix));

                TryPatch(harmony,
                    AccessTools.Method(typeof(ItemSlot), "ItemInput", new[] { typeof(ItemBase) }),
                    nameof(EquipSwapPrefix), null, nameof(EquipSwapFinalizer));
                TryPatch(harmony,
                    AccessTools.Method(typeof(ItemSlot), "SwapItem", new[] { typeof(ItemObject) }),
                    nameof(EquipSwapPrefix), null, nameof(EquipSwapFinalizer));
                TryPatch(harmony,
                    AccessTools.Method(typeof(CharEquipInven), "AddNewItem", new[] { typeof(int), typeof(ItemBase) }),
                    nameof(EquipSwapPrefix), null, nameof(EquipSwapFinalizer));
                TryPatch(harmony,
                    AccessTools.Method(typeof(Item_Equip), "RightClick", Type.EmptyTypes),
                    nameof(RightClickEquipPrefix), null, nameof(EquipSwapFinalizer));

                int movePatched = 0;
                try
                {
                    var gameAssembly = typeof(InventoryManager).Assembly;
                    foreach (var type in gameAssembly.GetTypes())
                    {
                        MethodInfo m = null;
                        try
                        {
                            m = AccessTools.Method(type, "MoveItemToInventory", new[] { typeof(ItemBase) });
                        }
                        catch (Exception) { }
                        if (m != null && TryPatch(harmony, m, nameof(MoveItemToInventoryPrefix)))
                            movePatched++;
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log($"[choke] MoveItemToInventory scan failed: {ex.Message}");
                }
                Plugin.Log($"[choke] MoveItemToInventory bypass patched on {movePatched} method(s)");

                _enabled = _patched > 0;
                Plugin.Log($"[choke] Itemsanity AddNewItem choke point: {_patched} patch(es) applied, enabled: {_enabled}");
            }
            catch (Exception ex)
            {
                Plugin.Log($"[choke] install failed: {ex}");
            }
        }

        private static bool TryPatch(Harmony harmony, MethodBase orig, string prefixName, string postfixName = null, string finalizerName = null)
        {
            if (orig == null)
            {
                Plugin.Log($"[choke] target method not found for prefix {prefixName}");
                return false;
            }
            var prefix = AccessTools.Method(typeof(ReplacementPatches), prefixName);
            if (prefix == null)
            {
                Plugin.Log($"[choke] prefix method missing: {prefixName}");
                return false;
            }
            HarmonyMethod postfix = null;
            if (postfixName != null)
            {
                var pm = AccessTools.Method(typeof(ReplacementPatches), postfixName);
                if (pm == null)
                {
                    Plugin.Log($"[choke] postfix method missing: {postfixName}");
                    return false;
                }
                postfix = new HarmonyMethod(pm);
            }
            HarmonyMethod finalizer = null;
            if (finalizerName != null)
            {
                var fm = AccessTools.Method(typeof(ReplacementPatches), finalizerName);
                if (fm == null)
                {
                    Plugin.Log($"[choke] finalizer method missing: {finalizerName}");
                    return false;
                }
                finalizer = new HarmonyMethod(fm);
            }
            harmony.Patch(orig, prefix: prefix, postfix: postfix, finalizer: finalizer);
            _patched++;
            return true;
        }

        private static bool IsPlaceholderKey(string key) => APTables.IsAPPlaceholderKey(key);

        private static void WarnNoPoolSlotOnce()
        {
            if (_noPoolSlotWarned) return;
            _noPoolSlotWarned = true;
            Plugin.Log("[choke] eligible drop hit the choke with no Item Reward pool slot available; no check sent");
        }

        private static bool ChokePolicy(string key, ItemBase item, string source)
        {
            if (!Enabled || InOwnGrant || InEquipSwap || string.IsNullOrEmpty(key)) return true;

            bool hasBinding = RewardBinding.TryGet(item, out var boundId) && boundId > 0;
            bool isPlaceholder = IsPlaceholderKey(key);
            if (!APTables.IsAPItemKey(key) && !APTables.IsRecordEligibleKey(key) && !hasBinding && !isPlaceholder) return true;

            if ((GameHooks.ShopPurchaseInProgress || GameHooks.ShopCartInProgress) && APTables.ShopChecksEnabled) return true;
            if (PartyAlreadyOwnsItem(item)) return true;

            Interlocked.Increment(ref _eligibleDropsSeenThisRun);

            int slotId;
            bool unbound;
            if (hasBinding)
            {
                slotId = boundId;
                unbound = false;
            }
            else
            {
                unbound = true;
                slotId = APTables.NextUncheckedPoolSlotId();
            }

            if (slotId == 0)
            {
                WarnNoPoolSlotOnce();
                return !isPlaceholder;
            }

            if (!hasBinding && !isPlaceholder && !APTables.ShouldSpawnAPCheck()) return true;

            int poolNum = APTables.PoolSlotNumber(slotId);
            ItemBridge.EnqueueLocationCheck($"Item Reward {poolNum}");

            if (APConnection.TryGetScoutOwner(slotId, out var owner) && owner != APConnection.OwnSlotId)
            {
                APConnection.TryGetScoutItemInfo(slotId, out var scouted, out var flags);
                string shown = string.IsNullOrEmpty(scouted) ? key : scouted;
                int sent = SaveStore.BumpMultiWorldSent();
                string slotName = APConnection.GetSlotName(owner);
                Plugin.Log($"[choke] blocked {shown} for slot {slotName} (AddNewItem {source}); multi-world sent: {sent}");
                PlaceholderIcons.Ensure();
                var foreignSp = (flags & (int)ItemFlags.Advancement) != 0 ? PlaceholderIcons.Prog : PlaceholderIcons.Standard;
                ToastOverlay.Show($"Sent {shown} to {slotName} (Item Reward {poolNum})", true, foreignSp);
                return false;
            }

            APConnection.TryGetScoutItemInfo(slotId, out var ownScouted, out _);
            bool scoutedIsOwn = APConnection.TryGetScoutOwner(slotId, out var ownOwner) && ownOwner == APConnection.OwnSlotId;
            string ownShown = string.IsNullOrEmpty(ownScouted) ? key : ownScouted;

            if (scoutedIsOwn && !string.IsNullOrEmpty(ownScouted) && APTables.TryCharacterDataGameKey(ownScouted, out var charGameKey))
            {
                ItemBridge.UnlockInvestigator(charGameKey);
                Plugin.Log($"[choke] blocked {ownScouted} for own slot via investigator unlock (Item Reward {poolNum})");
                ToastOverlay.Show($"Unlocked {ownScouted} | check sent!", true, ResolveOwnToastIcon(ownScouted));
                return false;
            }

            if (scoutedIsOwn && !string.IsNullOrEmpty(ownScouted) && APTables.TryGetLabSkillKey(ownScouted, out var labSkillKey))
            {
                SaveStore.RecordApUnlockedLabSkill(labSkillKey);
                Plugin.Log($"[choke] blocked {ownScouted} for own slot via lab skill record (Item Reward {poolNum})");
                ToastOverlay.Show($"Unlocked {ownScouted} | check sent!", true, ResolveOwnToastIcon(ownScouted));
                return false;
            }

            if (scoutedIsOwn && !string.IsNullOrEmpty(ownScouted) && ItemBridge.IsFriendshipItemKey(ownScouted))
            {
                bool granted = ItemBridge.TryGrantFriendshipGift(ownScouted, out var summary);
                Plugin.Log($"[choke] blocked {ownScouted} for own slot via friendship grant; granted: {summary ?? "FAILED"} (Item Reward {poolNum})");
                if (granted) ToastOverlay.Show(summary, true, ResolveOwnToastIcon(ownScouted));
                return false;
            }

            if (unbound && scoutedIsOwn && !string.IsNullOrEmpty(ownScouted) && ItemBase.GetItem(ownScouted) != null)
            {
                if (ItemBridge.TryGrantInventoryItem(ownScouted))
                {
                    Plugin.Log($"[choke] blocked unbound event item {key}; granted scouted {ownScouted} directly (Item Reward {poolNum})");
                    ToastOverlay.Show($"Found {ownShown} | check sent!", true, ResolveOwnToastIcon(ownScouted));
                    return false;
                }
                Plugin.Log($"[choke] direct grant of {ownScouted} failed (no party inventory); network echo will deliver instead");
            }

            ToastOverlay.Show($"Found {ownShown} | check sent!", true, ResolveOwnToastIcon(ownScouted));
            return !(isPlaceholder || hasBinding);
        }

        private static UnityEngine.Sprite ResolveOwnToastIcon(string scoutedKey)
        {
            if (string.IsNullOrEmpty(scoutedKey)) return null;
            try
            {
                return ItemBase.GetItem(scoutedKey)?.GetSprite;
            }
            catch (Exception ex)
            {
                Plugin.Log($"ResolveOwnToastIcon failed: {ex.Message}");
                return null;
            }
        }

        // shop events (RE_Souvenirshop etc.) call AddNewItem on their own shelf InventoryManager;
        // only the party inventory grant is an itemsanity choke point
        private static bool IsPartyChokeTarget(InventoryManager instance) =>
            PartyInventory.InvenM != null && ReferenceEquals(instance, PartyInventory.InvenM);

        private static bool ChokeAddNewItemBase(InventoryManager __instance, ItemBase Item, ref bool __result)
        {
            _addNewItemDepth++;
            if (_addNewItemDepth == 1 && IsPartyChokeTarget(__instance) && !ChokePolicy(Item?.itemkey, Item, "(ItemBase)"))
            {
                __result = true;
                return false;
            }
            return true;
        }

        private static bool ChokeAddNewItemInt(InventoryManager __instance, int ItemNum, ItemBase Item, ref bool __result)
        {
            _addNewItemDepth++;
            if (_addNewItemDepth == 1 && IsPartyChokeTarget(__instance) && !ChokePolicy(Item?.itemkey, Item, "(int,ItemBase)"))
            {
                __result = true;
                return false;
            }
            return true;
        }

        private static bool MoveItemToInventoryPrefix([HarmonyArgument(0)] ItemBase item)
        {
            try
            {
                if (!_enabled || item == null) return true;
                var inv = PartyInventory.InvenM;
                if (inv?.InventoryItems == null) return true;
                if (inv.InventoryItems.Any(v => v == null)) return true;
                if (!ChokePolicy(item.itemkey, item, "(MoveItemToInventory)"))
                {
                    item.MyManager?.DelItem(item);
                    return false;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log($"[choke] MoveItemToInventory prefix error: {ex.Message}");
            }
            return true;
        }

        private static void AddNewItemBasePostfix(InventoryManager __instance, ItemBase Item, bool __result)
        {
            if (__result && Item != null && IsPartyChokeTarget(__instance)) _knownRunItems.Add(Item);
        }

        private static void AddNewItemIntPostfix(InventoryManager __instance, ItemBase Item, bool __result)
        {
            if (__result && Item != null && IsPartyChokeTarget(__instance)) _knownRunItems.Add(Item);
        }

        private static void AddNewItemDepthFinalizer()
        {
            if (_addNewItemDepth > 0) _addNewItemDepth--;
        }

        // shop shelf inventories also delete/reroll through DelItem; only party-side deletions
        // should mark an ItemBase as owned, or PartyAlreadyOwnsItem silently swallows future checks
        private static bool IsPartySideInventory(InventoryManager instance)
        {
            if (instance == null) return false;
            if (ReferenceEquals(instance, PartyInventory.InvenM)) return true;
            try
            {
                var equips = PlayData.CharEquips;
                if (equips != null)
                    foreach (var ci in equips)
                        if (ReferenceEquals(ci, instance)) return true;
            }
            catch { }
            return false;
        }

        private static void DelItemBasePrefix(InventoryManager __instance, ItemBase Item)
        {
            if (Item != null && IsPartySideInventory(__instance)) _knownRunItems.Add(Item);
        }

        private static void DelItemIndexPrefix(InventoryManager __instance, [HarmonyArgument(0)] int index)
        {
            try
            {
                var items = __instance?.InventoryItems;
                if (items != null && IsPartySideInventory(__instance) && index >= 0 && index < items.Count && items[index] != null)
                    _knownRunItems.Add(items[index]);
            }
            catch { }
        }

        private static bool EquipSwapPrefix()
        {
            InEquipSwap = true;
            return true;
        }

        private static void EquipSwapFinalizer() => InEquipSwap = false;

        private static bool RightClickEquipPrefix()
        {
            InEquipSwap = true;
            CapturePartyItems();
            return true;
        }

        private static void CapturePartyItems()
        {
            try
            {
                var inv = PartyInventory.InvenM?.InventoryItems;
                if (inv != null)
                {
                    foreach (var ib in inv)
                        if (ib != null) _knownRunItems.Add(ib);
                }
            }
            catch { }
            try
            {
                var equips = PlayData.CharEquips;
                if (equips != null)
                {
                    foreach (var ci in equips)
                    {
                        if (ci?.InventoryItems == null) continue;
                        foreach (var ib in ci.InventoryItems)
                            if (ib != null) _knownRunItems.Add(ib);
                    }
                }
            }
            catch { }
        }

        private static bool PartyAlreadyOwnsItem(ItemBase item)
        {
            if (item == null) return false;
            if (_knownRunItems.Contains(item)) return true;
            try
            {
                var inv = PartyInventory.InvenM?.InventoryItems;
                if (inv != null && inv.Any(ib => ReferenceEquals(ib, item)))
                {
                    _knownRunItems.Add(item);
                    return true;
                }
            }
            catch { }
            try
            {
                var equips = PlayData.CharEquips;
                if (equips != null)
                {
                    foreach (var ci in equips)
                    {
                        if (ci?.InventoryItems != null && ci.InventoryItems.Any(ib => ReferenceEquals(ib, item)))
                        {
                            _knownRunItems.Add(item);
                            return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }
    }
}
