using System;
using System.Collections.Generic;
using ChronoArkAP.AP;
using ChronoArkAP.Bridge;
using GameDataEditor;
using UnityEngine;

namespace ChronoArkAP.UI
{
    internal enum DrawerStorageCategory
    {
        None,
        Relics,
        Equipment,
        Consumables,
        SkillBooks
    }

    internal sealed class APDrawerStorageTab : IDrawerTab
    {
        private static readonly Dictionary<string, DrawerStorageCategory> _categoryCache =
            new Dictionary<string, DrawerStorageCategory>(StringComparer.Ordinal);

        private readonly DrawerStorageCategory _category;
        private readonly APDrawerGrid _grid = new APDrawerGrid();
        private GameObject _root;

        internal APDrawerStorageTab(DrawerStorageCategory category) => _category = category;

        public string Title
        {
            get
            {
                switch (_category)
                {
                    case DrawerStorageCategory.Equipment:
                        return "Equipment";
                    case DrawerStorageCategory.Consumables:
                        return "Consumables";
                    case DrawerStorageCategory.SkillBooks:
                        return "Skill Books";
                    default:
                        return "Relics";
                }
            }
        }

        public void EnsureRoot(Transform parent)
        {
            if (_root != null) return;

            var go = new GameObject($"DrawerTab_{_category}", typeof(RectTransform));
            _root = go;
            var rect = go.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            UIBuilder.Stretch(rect);
            _grid.Build(_root.transform);
            _grid.OnSlotClicked = ClaimEntry;
            _grid.IsSlotDimmed = IsDimmed;
        }

        public void SetActive(bool active)
        {
            if (_root != null) _root.SetActive(active);
            if (active) Invalidate();
        }

        public void Invalidate()
        {
            if (_root == null) return;

            string banner = LockBanner();
            _grid.SetBanner(banner);
            if (!string.IsNullOrEmpty(banner))
            {
                _grid.SetEntries(new List<StartStorage.PoolEntry>());
                return;
            }

            _grid.SetEntries(ClassifyEntries(StartStorage.SnapshotPoolEntries()));
        }

        private void ClaimEntry(StartStorage.PoolEntry entry) => APDrawerUI.RequestClaim(entry);

        private bool IsDimmed(StartStorage.PoolEntry entry) =>
            entry.ClaimedThisRun ||
            LootEligibility.IsEquipped(entry.Key) ||
            LootEligibility.IsInPartyBag(entry.Key);

        private string LockBanner()
        {
            if (_category == DrawerStorageCategory.Consumables && SaveStore.UnlockConsumablesTier == 0)
                return "LOCKED - buy \"Unlock Consumables\" (8 Lucy Dolls) in the Shop tab to receive these.";

            if (_category == DrawerStorageCategory.SkillBooks && SaveStore.UnlockSkillBooksTier == 0)
                return "LOCKED - buy \"Unlock Skill Books\" (15 Lucy Dolls) in the Shop tab to receive these.";

            return string.Empty;
        }

        private List<StartStorage.PoolEntry> ClassifyEntries(List<StartStorage.PoolEntry> entries)
        {
            var result = new List<StartStorage.PoolEntry>();
            if (entries == null) return result;

            for (int i = 0; i < entries.Count; i++)
            {
                if (Classify(entries[i].Key) == _category)
                    result.Add(entries[i]);
            }

            return result;
        }

        private static DrawerStorageCategory Classify(string key)
        {
            if (string.IsNullOrEmpty(key)) return DrawerStorageCategory.None;
            if (_categoryCache.TryGetValue(key, out var cached)) return cached;

            var result = ClassifyUncached(key);
            _categoryCache[key] = result;
            return result;
        }

        private static DrawerStorageCategory ClassifyUncached(string key)
        {
            try
            {
                if (!GDEDataManager.Get(key, out Dictionary<string, object> data) || data == null)
                    return DrawerStorageCategory.None;

                if (!data.TryGetValue("_gdeSchema", out object schemaObj))
                    return DrawerStorageCategory.None;

                string schema = Convert.ToString(schemaObj);
                if (string.Equals(schema, "Item_Passive", StringComparison.Ordinal))
                    return DrawerStorageCategory.Relics;

                if (string.Equals(schema, "Item_Equip", StringComparison.Ordinal))
                    return DrawerStorageCategory.Equipment;

                if (string.Equals(schema, "Item_Consume", StringComparison.Ordinal))
                {
                    if (data.TryGetValue("FieldUse", out object fieldUseObj))
                    {
                        string fieldUse = Convert.ToString(fieldUseObj);
                        if (!string.IsNullOrEmpty(fieldUse) && fieldUse.StartsWith("SkillBook", StringComparison.Ordinal))
                            return DrawerStorageCategory.SkillBooks;
                    }

                    return DrawerStorageCategory.Consumables;
                }

                if (string.Equals(schema, "Item_Active", StringComparison.Ordinal) ||
                    string.Equals(schema, "Item_Scroll", StringComparison.Ordinal) ||
                    string.Equals(schema, "Item_Potions", StringComparison.Ordinal))
                {
                    return DrawerStorageCategory.Consumables;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log($"drawer storage classify failed for {key}: {ex.Message}");
            }

            return DrawerStorageCategory.None;
        }
    }
}
