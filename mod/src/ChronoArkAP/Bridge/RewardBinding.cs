using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Archipelago.MultiClient.Net.Enums;
using ChronoArkAP.AP;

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

        private static int _patched;

        internal static bool Enabled { get { return System.Threading.Volatile.Read(ref _patched) > 0; } }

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
            if (item == null) return false;
            Box bound;
            if (_bindings.TryGetValue(item, out bound) && bound != null && bound.Id > 0)
            {
                poolSlotLocationId = bound.Id;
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
                foreach (MethodInfo m in invType.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance))
                {
                    if (m.Name != "Reward") continue;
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
                            BindingFlags.NonPublic | BindingFlags.Static)),
                        postfix: null);
                    Plugin.Log("Patched InventoryManager.Reward(List) for reward binding");
                }

                MethodInfo rewardSingleMethod = null;
                foreach (MethodInfo m in invType.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance))
                {
                    if (m.Name != "Reward") continue;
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
                            BindingFlags.NonPublic | BindingFlags.Static)),
                        postfix: null);
                    Plugin.Log("Patched InventoryManager.Reward(ItemBase) for reward binding");
                }

                Type selType = FindGlobalType("SelectItemUI");
                if (selType != null)
                {
                    MethodInfo initMethod = null;
                    foreach (MethodInfo m in selType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
                    {
                        if (m.Name != "Init") continue;
                        var ps = m.GetParameters();
                        if (ps.Length >= 1 && ps[0].ParameterType == typeof(List<ItemBase>))
                        {
                            initMethod = m;
                            break;
                        }
                    }
                    if (initMethod != null)
                    {
                        harmony.Patch(initMethod,
                            prefix: new HarmonyMethod(typeof(RewardBinding).GetMethod(nameof(InitPrefix),
                                BindingFlags.NonPublic | BindingFlags.Static)),
                            postfix: null);
                        Plugin.Log("Patched SelectItemUI.Init for reward binding");
                        System.Threading.Interlocked.Increment(ref _patched);
                        return;
                    }
                }

                Plugin.Log("RewardBinding: SelectItemUI.Init not found; Reward patched only");
                System.Threading.Interlocked.Increment(ref _patched);
            }
            catch (Exception e)
            {
                Plugin.Log("RewardBinding.Install failed: " + e);
            }
        }

        private static Type FindGlobalType(string name)
        {
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    Type t = asm.GetType(name, false);
                    if (t != null) return t;
                }
                catch { }
            }
            return null;
        }

        private static void RewardPrefix(List<ItemBase> Items)
        {
            BindWindow(Items);
        }

        private static void RewardSinglePrefix(object[] __args)
        {
            try
            {
                if (!ReplacementPatches.Enabled) return;
                if (__args == null || __args.Length < 1) return;
                var single = __args[0] as ItemBase;
                if (single == null) return;

                var wrapper = new List<ItemBase> { single };
                BindWindow(wrapper); 
                if (wrapper.Count == 1)
                    __args[0] = wrapper[0];
            }
            catch (Exception e)
            {
                Plugin.Log("RewardSinglePrefix failed: " + e);
            }
        }

        private static void InitPrefix(List<ItemBase> item)
        {
            BindWindow(item);
        }

        private static void BindWindow(List<ItemBase> items)
        {
            if (!ReplacementPatches.Enabled) return;
            if (items == null) return;

            long simIndex = ReplacementPatches.EligibleDropsSeen + 1;
            List<int> uncheckedIds = APTables.UncheckedPoolSlotIds();

            for (int i = 0; i < items.Count; i++)
            {
                ItemBase displayed = items[i];
                if (displayed == null) continue;

                if (!APTables.IsAPItemKey(displayed.itemkey)) continue;

                bool odd = (simIndex % 2L) == 1L;
                simIndex++; 

                int slotId = 0;
                if (odd && uncheckedIds.Count > 0)
                {
                    slotId = uncheckedIds[0];
                    uncheckedIds.RemoveAt(0); 
                    Bind(displayed, slotId);
                }

                if (slotId > 0)
                    ApplyVisualReplacement(items, i, displayed, slotId);
            }
        }

        private static void ApplyVisualReplacement(List<ItemBase> items, int index, ItemBase displayed, int slotId)
        {
            try
            {
                int ownerSlot;
                bool foreign = !APConnection.TryGetScoutOwner((long)slotId, out ownerSlot)
                               || ownerSlot != APConnection.OwnSlotId;

                if (foreign)
                {
                    PlaceholderIcons.Ensure();

                    int flags = 0;
                    string rewardName = null;
                    if (APConnection.TryGetScoutItemInfo((long)slotId, out rewardName, out flags)) { }

                    bool prog = (flags & (int)ItemFlags.Advancement) != 0;
                    var placeholderSprite = prog ? PlaceholderIcons.Prog : PlaceholderIcons.Standard;

                    ItemBase placeholderItem = ItemBase.GetItem(prog ? "MultiWorld_Item_Prog" : "MultiWorld_Item");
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
                else
                {
                    string scoutedKey;
                    int flags;
                    if (APConnection.TryGetScoutItemInfo((long)slotId, out scoutedKey, out flags))
                    {
                        ItemBase replacement = ItemBase.GetItem(scoutedKey);
                        if (replacement != null && index >= 0 && index < items.Count)
                        {
                            items[index] = replacement;
                            Bind(replacement, slotId);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Log("ApplyVisualReplacement failed for slot " + slotId + ": " + e);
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
                                BindingFlags.Instance | BindingFlags.NonPublic);
                        fi = _keyDictionaryField;
                    }
                }
                if (fi == null) return;

                var dict = fi.GetValue(item) as Dictionary<string, object>;
                if (dict == null) return;
                dict["name"] = newName;
            }
            catch (Exception e)
            {
                Plugin.Log("OverrideDisplayName failed: " + e);
            }
        }
    }
}
