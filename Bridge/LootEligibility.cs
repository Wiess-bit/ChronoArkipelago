using System;
using System.Collections.Generic;
using HarmonyLib;
using ChronoArkAP.AP;

namespace ChronoArkAP.Bridge
{
    internal static class LootEligibility
    {
        private static readonly Random _rng = new Random();
        private static readonly HashSet<string> _notedKeys = new HashSet<string>(StringComparer.Ordinal);

        public static void Install(Harmony harmony)
        {
            PatchGetEquipRandom(harmony);
            PatchGetPassiveRandom(harmony);
        }

        internal static bool IsKeyEligible(string key) =>
            !string.IsNullOrEmpty(key)
            && SaveStore.HasUnlockedItem(key)
            && !StartStorage.IsClaimedThisRun(key)
            && !IsInPartyBag(key)
            && !IsEquipped(key);

        internal static bool IsInPartyBag(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            try
            {
                var inven = PartyInventory.InvenM;
                return inven != null && inven.FindItem(key) > 0;
            }
            catch
            {
                return false;
            }
        }

        internal static bool IsEquipped(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            try
            {
                var party = PlayData.TSavedata?.Party;
                if (party == null) return false;
                for (int i = 0; i < party.Count; i++)
                {
                    var charEquip = party[i]?.Equip;
                    if (charEquip == null) continue;
                    for (int j = 0; j < charEquip.Count; j++)
                    {
                        ItemBase equipped = charEquip[j];
                        if (equipped != null && string.Equals(equipped.itemkey, key, StringComparison.Ordinal))
                            return true;
                    }
                }
            }
            catch { }
            return false;
        }

        internal static bool HasBagRoom()
        {
            try
            {
                var slots = PartyInventory.InvenM?.InventoryItems;
                if (slots == null) return true;
                for (int i = 0; i < slots.Count; i++)
                {
                    if (slots[i] == null) return true;
                }
                return false;
            }
            catch
            {
                return true;
            }
        }

        private static void PatchGetEquipRandom(Harmony harmony)
        {
            var target = AccessTools.Method(typeof(PlayData), nameof(PlayData.GetEquipRandom),
                new[] { typeof(int), typeof(bool), typeof(List<string>) });
            if (target == null)
            {
                Plugin.Log("failed to patch PlayData.GetEquipRandom(int, bool, List<string>)");
                return;
            }
            harmony.Patch(target, postfix: new HarmonyMethod(typeof(LootEligibility), nameof(GetEquipRandomPostfix)));
            Plugin.Log("patched PlayData.GetEquipRandom (loot eligibility)");
        }

        private static void PatchGetPassiveRandom(Harmony harmony)
        {
            var target = AccessTools.Method(typeof(PlayData), nameof(PlayData.GetPassiveRandom),
                new[] { typeof(bool), typeof(List<string>), typeof(bool), typeof(bool) });
            if (target == null)
            {
                Plugin.Log("failed to patch PlayData.GetPassiveRandom(bool, List<string>, bool, bool)");
                return;
            }
            harmony.Patch(target, postfix: new HarmonyMethod(typeof(LootEligibility), nameof(GetPassiveRandomPostfix)));
            Plugin.Log("patched PlayData.GetPassiveRandom (loot eligibility)");
        }

        private static void GetEquipRandomPostfix(int Class, bool Duplicatepossible, List<string> Exept, ref string __result)
        {
            string rolled = __result;
            if (string.IsNullOrEmpty(rolled) || IsKeyEligible(rolled)) return;

            int classNum = ItemBase.GetItem(rolled)?.ItemClassNum ?? -1;

            var candidates = new List<ItemBase>();
            CollectEquipCandidates(classNum, Exept, candidates);
            if (candidates.Count == 0)
            {
                WarnOnce($"equip:{rolled}");
                return;
            }

            ItemBase pick = candidates[_rng.Next(candidates.Count)];
            string newKey = pick.itemkey;
            NoteSubstitution("equip", rolled, newKey);
            if (!Duplicatepossible && (classNum == 3 || classNum == 4))
                TryRegisterDedupe(classNum, newKey);

            __result = newKey;
        }

        private static void GetPassiveRandomPostfix(bool Duplicatepossible, List<string> Exept, bool combateffectonly, bool LockDrop, ref ItemBase __result)
        {
            ItemBase rolled = __result;
            if (rolled == null) return;
            string rolledKey = rolled.itemkey;
            if (IsKeyEligible(rolledKey)) return;

            var candidates = new List<ItemBase>();
            CollectPassiveCandidates(combateffectonly, Exept, candidates);
            if (candidates.Count == 0)
            {
                WarnOnce($"passive:{rolledKey}");
                return;
            }

            ItemBase pick = candidates[_rng.Next(candidates.Count)];
            NoteSubstitution("passive", rolledKey, pick.itemkey);
            __result = pick.Clone();
        }

        private static void CollectEquipCandidates(int classNum, List<string> Exept, List<ItemBase> target)
        {
            try
            {
                var all = PlayData.ALLITEMLIST;
                if (all == null) return;
                for (int i = 0; i < all.Count; i++)
                {
                    ItemBase item = all[i];
                    if (item == null) continue;
                    if (!item.GetisEquip || item.GetOff || item.GetLock || item.GetNoDrop) continue;
                    if (classNum >= 0 && item.ItemClassNum != classNum) continue;
                    if (!IsKeyEligible(item.itemkey)) continue;
                    if (Exept != null && Exept.Contains(item.itemkey)) continue;
                    target.Add(item);
                }
            }
            catch { }
        }

        private static void CollectPassiveCandidates(bool combateffectonly, List<string> Exept, List<ItemBase> target)
        {
            try
            {
                var all = PlayData.ALLITEMLIST;
                if (all == null) return;
                int stageNum = 0;
                try
                {
                    var save = PlayData.TSavedata;
                    if (save != null) stageNum = save.StageNum;
                }
                catch
                {
                    stageNum = 0;
                }
                for (int i = 0; i < all.Count; i++)
                {
                    if (!(all[i] is Item_Passive passive)) continue;
                    if (stageNum >= 5 && passive.MyData.LastAreaNoDrop) continue;
                    if (combateffectonly && (passive.MyData.LastAreaNoDrop || passive.MyData.Unchangeable || passive.MyData.LastBattleNoDrop)) continue;
                    if (!IsKeyEligible(passive.itemkey)) continue;
                    if (Exept != null && Exept.Contains(passive.itemkey)) continue;
                    target.Add(passive);
                }
            }
            catch { }
        }

        private static void TryRegisterDedupe(int classNum, string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            try
            {
                var save = PlayData.TSavedata;
                if (save == null) return;
                List<string> dedupe = classNum == 3 ? save.EquipList_Unique : classNum == 4 ? save.EquipList_Legendary : null;
                if (dedupe != null && !dedupe.Contains(key)) dedupe.Add(key);
            }
            catch { }
        }

        private static void WarnOnce(string tag)
        {
            if (_notedKeys.Add(tag))
                Plugin.Log($"loot eligibility: no eligible replacement for rolled key (kept vanilla): {tag}");
        }

        private static void NoteSubstitution(string kind, string from, string to)
        {
            if (_notedKeys.Add($"{kind}:{from}"))
                Plugin.Log($"loot eligibility: substituted {kind} roll '{from}' -> '{to}'");
        }
    }
}
