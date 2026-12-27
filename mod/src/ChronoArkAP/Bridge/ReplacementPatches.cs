using System;
using System.Reflection;
using HarmonyLib;
using ChronoArkAP.AP;

namespace ChronoArkAP.Bridge
{
    internal static class ReplacementPatches
    {
        private static bool _enabled;
        private static int _patched;

        private static long _eligibleDropsSeenThisRun;

        private static int _addNewItemDepth;

        internal static void ResetRunCounter()
        {
            System.Threading.Interlocked.Exchange(ref _eligibleDropsSeenThisRun, 0L);
            InEquipSwap = false; 
            _addNewItemDepth = 0; 
            _partyItemSnapshot.Clear(); 
        }

        internal static bool Enabled { get { return _enabled; } }

        internal static long EligibleDropsSeen
        {
            get { return System.Threading.Interlocked.Read(ref _eligibleDropsSeenThisRun); }
        }

        internal static bool InOwnGrant;

        internal static bool InEquipSwap;

        private static readonly System.Collections.Generic.HashSet<ItemBase> _partyItemSnapshot =
            new System.Collections.Generic.HashSet<ItemBase>();

        internal static void Install(Harmony harmony)
        {
            try
            {
                var t = typeof(InventoryManager);

                TryPatch(harmony,
                    AccessTools.Method(t, "AddNewItem", new[] { typeof(ItemBase) }),
                    nameof(ChokeAddNewItemBase), null, nameof(AddNewItemDepthFinalizer));
                TryPatch(harmony,
                    AccessTools.Method(t, "AddNewItem", new[] { typeof(int), typeof(ItemBase) }),
                    nameof(ChokeAddNewItemInt), null, nameof(AddNewItemDepthFinalizer));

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

                _enabled = _patched > 0;
                Plugin.Log(string.Format("[choke] Itemsanity AddNewItem choke point: {0} patch(es) applied, enabled: {1}",
                    _patched, _enabled));
            }
            catch (Exception ex)
            {
                Plugin.Log("[choke] install failed: " + ex);
            }
        }

        private static bool TryPatch(Harmony harmony, MethodBase orig, string prefixName, string postfixName = null, string finalizerName = null)
        {
            if (orig == null)
            {
                Plugin.Log("[choke] WARN: target method not found for prefix " + prefixName);
                return false;
            }
            var prefix = AccessTools.Method(typeof(ReplacementPatches), prefixName);
            if (prefix == null)
            {
                Plugin.Log("[choke] WARN: prefix method missing: " + prefixName);
                return false;
            }
            HarmonyMethod postfix = null;
            if (postfixName != null)
            {
                var pm = AccessTools.Method(typeof(ReplacementPatches), postfixName);
                if (pm == null)
                {
                    Plugin.Log("[choke] WARN: postfix method missing: " + postfixName);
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
                    Plugin.Log("[choke] WARN: finalizer method missing: " + finalizerName);
                    return false;
                }
                finalizer = new HarmonyMethod(fm);
            }
            harmony.Patch(orig, prefix: prefix, postfix: postfix, finalizer: finalizer);
            _patched++;
            return true;
        }

        private static bool ChokePolicy(string key, ItemBase item, string source)
        {
            if (!Enabled) return true;             
            if (InOwnGrant) return true;           
            if (InEquipSwap) return true;          
            if (string.IsNullOrEmpty(key)) return true;
            if (!APTables.IsAPItemKey(key)) return true; 

            if (GameHooks.ShopPurchaseInProgress && APTables.ShopChecksEnabled) return true;

            if (PartyAlreadyOwnsItem(item)) return true;

            long dropCount = System.Threading.Interlocked.Increment(ref _eligibleDropsSeenThisRun);

            int slotId;
            int boundId;
            bool unbound; 
            if (RewardBinding.TryGet(item, out boundId) && boundId > 0)
            {
                slotId = boundId;
                unbound = false;
            }
            else
            {
                unbound = true;
                bool odd = (dropCount % 2L) == 1L;
                if (!odd) return true;

                slotId = APTables.NextUncheckedPoolSlotId();
            }
            if (slotId == 0) return true;

            ItemBridge.EnqueueLocationCheck("Item Reward " + APTables.PoolSlotNumber(slotId));

            int owner;
            if (APConnection.TryGetScoutOwner(slotId, out owner) && owner != APConnection.OwnSlotId)
            {
                string scouted;
                int flags;
                APConnection.TryGetScoutItemInfo(slotId, out scouted, out flags);
                string shown = string.IsNullOrEmpty(scouted) ? key : scouted;
                int sent = SaveStore.BumpMultiWorldSent();
                Plugin.Log(string.Format("[choke] blocked {0} for slot {1} (AddNewItem {2}); multi-world sent: {3}",
                    shown, APConnection.GetSlotName(owner), source, sent));
                ToastOverlay.Show(string.Format("Sent {0} to {1} (Item Reward {2})",
                    shown, APConnection.GetSlotName(owner), APTables.PoolSlotNumber(slotId)), true);
                return false;
            }

            string ownScouted;
            int ownFlags;
            APConnection.TryGetScoutItemInfo(slotId, out ownScouted, out ownFlags);
            int ownOwner;
            bool scoutedIsOwn = APConnection.TryGetScoutOwner(slotId, out ownOwner) && ownOwner == APConnection.OwnSlotId;
            string ownShown = string.IsNullOrEmpty(ownScouted) ? key : ownScouted;

            if (unbound && scoutedIsOwn && !string.IsNullOrEmpty(ownScouted) && ItemBase.GetItem(ownScouted) != null)
            {
                bool granted = ItemBridge.TryGrantInventoryItem(ownScouted);
                if (granted)
                {
                    ItemBridge.SuppressOwnSlotEcho(ownScouted);
                    Plugin.Log(string.Format("[choke] Part 4: blocked unbound event item {0}; granted scouted {1} directly (Item Reward {2})",
                        key, ownScouted, APTables.PoolSlotNumber(slotId)));
                    ToastOverlay.Show("Found " + ownShown + " — check sent!", true);
                    return false;
                }
                Plugin.Log("[choke] Part 4: direct grant of " + ownScouted + " failed (no party inventory); network echo will deliver instead");
            }

            ItemBridge.SuppressOwnSlotEcho(key);
            ToastOverlay.Show("Found " + ownShown + " — check sent!", true);
            return true;
        }

        private static bool ChokeAddNewItemBase(ItemBase Item, ref bool __result)
        {
            _addNewItemDepth++;
            if (_addNewItemDepth == 1 && !ChokePolicy(Item != null ? Item.itemkey : null, Item, "(ItemBase)"))
            {
                __result = true;
                return false; 
            }
            return true;
        }

        private static bool ChokeAddNewItemInt(int ItemNum, ItemBase Item, ref bool __result)
        {
            _addNewItemDepth++;
            if (_addNewItemDepth == 1 && !ChokePolicy(Item != null ? Item.itemkey : null, Item, "(int,ItemBase)"))
            {
                __result = true;
                return false;
            }
            return true;
        }

        private static void AddNewItemDepthFinalizer()
        {
            if (_addNewItemDepth > 0) _addNewItemDepth--;
        }

        private static bool EquipSwapPrefix()
        {
            InEquipSwap = true;
            return true;
        }

        private static void EquipSwapFinalizer()
        {
            InEquipSwap = false;
        }

        private static bool RightClickEquipPrefix()
        {
            InEquipSwap = true;
            CapturePartyItems();
            return true;
        }

        private static void CapturePartyItems()
        {
            _partyItemSnapshot.Clear();
            try
            {
                var inv = PartyInventory.InvenM != null ? PartyInventory.InvenM.InventoryItems : null;
                if (inv != null)
                {
                    foreach (ItemBase ib in inv)
                    {
                        if (ib == null) continue;
                        _partyItemSnapshot.Add(ib);
                    }
                }
            }
            catch {  }
            try
            {
                var equips = PlayData.CharEquips;
                if (equips != null)
                {
                    foreach (var ci in equips)
                    {
                        if (ci == null) continue;
                        var list = ci.InventoryItems;
                        if (list == null) continue;
                        foreach (ItemBase ib in list)
                        {
                            if (ib == null) continue;
                            _partyItemSnapshot.Add(ib);
                        }
                    }
                }
            }
            catch {  }
        }

        private static bool PartyAlreadyOwnsItem(ItemBase item)
        {
            if (item == null) return false;
            if (_partyItemSnapshot.Contains(item)) return true;
            try
            {
                var inv = PartyInventory.InvenM != null ? PartyInventory.InvenM.InventoryItems : null;
                if (inv != null)
                {
                    foreach (ItemBase ib in inv)
                    {
                        if (ReferenceEquals(ib, item)) return true;
                    }
                }
            }
            catch {  }
            try
            {
                var equips = PlayData.CharEquips;
                if (equips != null)
                {
                    foreach (var ci in equips)
                    {
                        if (ci == null) continue;
                        var list = ci.InventoryItems;
                        if (list == null) continue;
                        foreach (ItemBase ib in list)
                        {
                            if (ReferenceEquals(ib, item)) return true;
                        }
                    }
                }
            }
            catch {  }
            return false;
        }
    }
}
