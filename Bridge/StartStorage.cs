using System;
using System.Collections.Generic;
using ChronoArkAP.AP;

namespace ChronoArkAP.Bridge
{
    internal static class StartStorage
    {
        internal const int DefaultMaxPicksPerRun = 5;

        private static int _baseMaxPicks = DefaultMaxPicksPerRun;
        private static int _bonusMaxPicks;

        private static readonly object _lock = new object();
        private static readonly List<string> _pool = new List<string>();
        private static readonly HashSet<int> _claimedIndices = new HashSet<int>();
        private static readonly HashSet<string> _claimedKeys = new HashSet<string>(StringComparer.Ordinal);
        private static int _picksThisRun;
        private static int _maxPicks = DefaultMaxPicksPerRun;
        private static bool _drawerOpenRequested;
        private static volatile int _version;

        internal static int PicksCap
        {
            get { lock (_lock) return _maxPicks; }
        }

        internal static int Version => _version;

        public static void ConfigurePicksCap(int cap)
        {
            if (cap <= 0) return;
            lock (_lock)
            {
                _baseMaxPicks = cap;
                RecomputeCapLocked();
            }
        }

        internal static void SetPicksBonus(int bonus)
        {
            if (bonus < 0) bonus = 0;
            lock (_lock)
            {
                if (_bonusMaxPicks == bonus) return;
                _bonusMaxPicks = bonus;
                RecomputeCapLocked();
            }
        }

        private static void RecomputeCapLocked()
        {
            int cap = Math.Max(1, _baseMaxPicks + _bonusMaxPicks);
            if (_maxPicks == cap) return;
            _maxPicks = cap;
            _version++;
        }

        private static void ApplyStartingBonuses()
        {
            try { SaveStore.BeginBatch(); } catch { }
            try { StartingBonuses.ApplyRunStartBonuses(); }
            catch (Exception ex) { Plugin.Log($"starting bonuses failed: {ex.Message}"); }
            try { SaveStore.EndBatch(); } catch { }
        }

        public static void RegisterPoolItem(string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            lock (_lock)
            {
                _pool.Add(key);
                _version++;
                Plugin.Log($"start storage: pool item registered ({_pool.Count} total)");
            }
            SaveStore.MarkDirty();
        }

        public static void RunStarted()
        {
            try
            {
                if (PlayData.TSavedata == null || PlayData.TSavedata.StageNum != 0) return;
            }
            catch
            {
                return;
            }

            int bonus = 0;
            try { bonus = SaveStore.ExtraStartingStoragePicks; } catch { }

            lock (_lock)
            {
                _claimedIndices.Clear();
                _claimedKeys.Clear();
                _picksThisRun = 0;
                _drawerOpenRequested = true;
                _version++;
            }
            SetPicksBonus(bonus);
            ApplyStartingBonuses();
            try { SaveStore.MarkDirty(); } catch { }
            Plugin.Log($"start storage: new run detected (stage 0); claim tracker reset to 0 / {PicksCap}");
        }

        internal static bool ConsumeDrawerOpenRequest()
        {
            lock (_lock)
            {
                if (!_drawerOpenRequested) return false;
                _drawerOpenRequested = false;
                return true;
            }
        }

        internal static bool ClaimByIndex(int index)
        {
            string claimedKey;
            int picks;
            int max;
            lock (_lock)
            {
                if (index < 0 || index >= _pool.Count) return false;
                if (_claimedIndices.Contains(index)) return false;
                if (_picksThisRun >= _maxPicks) return false;
                ClaimIndexLocked(index);
                claimedKey = _pool[index];
                picks = _picksThisRun;
                max = _maxPicks;
            }
            Plugin.Log($"start storage: claimed pool entry #{index + 1} ({claimedKey}); picks this run: {picks} / {max}");
            return true;
        }

        private static void ClaimIndexLocked(int index)
        {
            _claimedIndices.Add(index);
            string key = _pool[index];
            _claimedKeys.Add(key);
            _picksThisRun++;
            _version++;

            ItemBase item = null;
            try { item = ItemBase.GetItem(key); } catch { }
            NoteClaimedInSaveData(item);

            if (!ItemBridge.TryGrantInventoryItem(key))
                ItemBridge.DeferInventoryItem(key, -1);
        }

        internal static int RemainingClaims()
        {
            lock (_lock) return Math.Max(0, _maxPicks - _picksThisRun);
        }

        internal static bool IsClaimedThisRun(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            lock (_lock) return _claimedKeys.Contains(key);
        }

        internal static bool Contains(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            lock (_lock) return _pool.Contains(key);
        }

        internal struct PoolEntry
        {
            public int Index;
            public string Key;
            public bool ClaimedThisRun;
        }

        internal static List<PoolEntry> SnapshotPoolEntries()
        {
            lock (_lock)
            {
                var entries = new List<PoolEntry>(_pool.Count);
                for (int i = 0; i < _pool.Count; i++)
                    entries.Add(new PoolEntry { Index = i, Key = _pool[i], ClaimedThisRun = _claimedIndices.Contains(i) });
                return entries;
            }
        }

        private static void NoteClaimedInSaveData(ItemBase item)
        {
            if (item == null) return;
            try
            {
                var save = PlayData.TSavedata;
                if (save == null) return;
                string key = item.itemkey;
                if (string.IsNullOrEmpty(key)) return;

                if (item is Item_Equip equip)
                {
                    if (equip.ItemClassNum == 3 && save.EquipList_Unique != null && !save.EquipList_Unique.Contains(key))
                        save.EquipList_Unique.Add(key);
                    else if (equip.ItemClassNum == 4 && save.EquipList_Legendary != null && !save.EquipList_Legendary.Contains(key))
                        save.EquipList_Legendary.Add(key);
                    return;
                }
                if (item is Item_Passive && save.PassiveList != null && !save.PassiveList.Contains(key))
                    save.PassiveList.Add(key);
            }
            catch (Exception ex)
            {
                Plugin.Log($"start storage: failed to mirror claimed pick into save dedupe lists: {ex.Message}");
            }
        }

        public static void LoadPool(List<string> keys)
        {
            if (keys == null) return;
            int count;
            lock (_lock)
            {
                _pool.Clear();
                foreach (string key in keys)
                {
                    if (!string.IsNullOrEmpty(key)) _pool.Add(key);
                }
                _version++;
                count = _pool.Count;
            }
            if (count > 0)
                Plugin.Log($"start storage: loaded {count} pool item(s) from save file");
        }

        public static void ResetPool()
        {
            lock (_lock)
            {
                _pool.Clear();
                _claimedIndices.Clear();
                _claimedKeys.Clear();
                _picksThisRun = 0;
                _drawerOpenRequested = false;
                _version++;
            }
        }

        public static List<string> SnapshotPool()
        {
            lock (_lock) return new List<string>(_pool);
        }

        public static List<int> SnapshotRunPicks()
        {
            lock (_lock)
            {
                var picks = new List<int>(_claimedIndices);
                picks.Sort();
                return picks;
            }
        }

        public static void RestoreRunPicks(IEnumerable<int> indices)
        {
            if (indices == null) return;
            lock (_lock)
            {
                _claimedIndices.Clear();
                _claimedKeys.Clear();
                foreach (int i in indices)
                {
                    if (i < 0 || i >= _pool.Count) continue;
                    _claimedIndices.Add(i);
                    _claimedKeys.Add(_pool[i]);
                }
                _picksThisRun = Math.Min(_maxPicks, _claimedIndices.Count);
                _drawerOpenRequested = false;
                _version++;
            }
        }
    }
}
