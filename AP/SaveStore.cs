using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using ChronoArkAP.Bridge;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace ChronoArkAP.AP
{
    internal static class SaveStore
    {
        private static readonly object _lock = new object();

        private static string _activePath;
        private static string _identityKey;
        private static bool _dirty;
        private static long _lastFlushTicks;
        private static int _multiWorldSent;
        private static int _friendshipGiftsGranted;
        private static int _lastProcessedItemIndex = -1;
        private static int _dropsSinceLastAPCheck;
        private static int _lucyDolls;
        private static int _shadeSliverCount;
        private static int _shadeSliverTotal;
        private static int _shadeSliverRequired;
        private static int _bossKillsRequired = 1;
        private static readonly Dictionary<string, int> _bossKillCounts =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private static int _batchDepth;
        private static readonly List<string> _pendingTraps = new List<string>();
        private static bool _flushInProgress;
        private static int _bankGold;
        private static int _bankSoulstones;
        private static int _bankKeys;

        internal const string UpgradeUnlockConsumables = "UnlockConsumables";
        internal const string UpgradeUnlockSkillBooks = "UnlockSkillBooks";
        internal const string UpgradeSoulStones = "StartingSoulStonesTier";
        internal const string UpgradeGold = "StartingGoldTier";
        internal const string UpgradeStoragePicks = "ExtraStartingStoragePickTier";

        internal static readonly string[] UpgradeKeys =
        {
            UpgradeUnlockConsumables,
            UpgradeUnlockSkillBooks,
            UpgradeSoulStones,
            UpgradeGold,
            UpgradeStoragePicks,
        };

        private static int _unlockConsumables;
        private static int _unlockSkillBooks;
        private static int _soulStonesTier;
        private static int _goldTier;
        private static int _storagePickTier;

        private static readonly Dictionary<string, int[]> _upgradeCosts =
            new Dictionary<string, int[]>(StringComparer.Ordinal)
            {
                [UpgradeUnlockConsumables] = new[] { 8 },
                [UpgradeUnlockSkillBooks] = new[] { 15 },
                [UpgradeSoulStones] = new[] { 5, 8, 12, 16, 20 },
                [UpgradeGold] = new[] { 5, 8, 12, 16, 20 },
                [UpgradeStoragePicks] = new[] { 10, 15, 20 },
            };

        private static readonly HashSet<string> _apUnlockedCharacters =
            new HashSet<string>(StringComparer.Ordinal);

        private static readonly HashSet<string> _apUnlockedLabSkills =
            new HashSet<string>(StringComparer.Ordinal);

        internal static int MultiWorldItemsSent
        {
            get { lock (_lock) return _multiWorldSent; }
        }

        internal static int LastProcessedItemIndex
        {
            get { lock (_lock) return _lastProcessedItemIndex; }
        }

        internal static void AdvanceLastProcessedItemIndex(int streamIndex)
        {
            lock (_lock)
            {
                if (streamIndex > _lastProcessedItemIndex)
                {
                    _lastProcessedItemIndex = streamIndex;
                    if (_activePath != null) _dirty = true;
                }
            }
        }

        internal static void ResetLastProcessedItemIndex()
        {
            lock (_lock)
            {
                _lastProcessedItemIndex = -1;
                if (_activePath != null) _dirty = true;
            }
        }

        internal static bool IsLocationChecked(long locationId) => ItemBridge.IsLocationSeen((int)locationId);

        internal static int LucyDolls
        {
            get { lock (_lock) return _lucyDolls; }
        }

        internal static void AddLucyDolls(int amount)
        {
            lock (_lock)
            {
                _lucyDolls = Math.Max(0, _lucyDolls + amount);
                if (_activePath != null) _dirty = true;
            }
        }

        internal static bool TrySpendLucyDolls(int cost)
        {
            lock (_lock)
            {
                if (cost < 0 || _lucyDolls < cost) return false;
                _lucyDolls -= cost;
                if (_activePath != null) _dirty = true;
                return true;
            }
        }

        internal static event Action OnBankChanged;

        internal static void AddBankChangedListener(Action listener)
        {
            if (listener != null) OnBankChanged += listener;
        }

        internal static void RemoveBankChangedListener(Action listener)
        {
            if (listener != null) OnBankChanged -= listener;
        }

        internal static int BankGold
        {
            get { lock (_lock) return _bankGold; }
        }

        internal static int BankSoulstones
        {
            get { lock (_lock) return _bankSoulstones; }
        }

        internal static int BankKeys
        {
            get { lock (_lock) return _bankKeys; }
        }

        internal static void DepositGold(int amount) => DepositBank(amount, 0, 0);
        internal static void DepositSoulstones(int amount) => DepositBank(0, amount, 0);
        internal static void DepositKeys(int amount) => DepositBank(0, 0, amount);
        internal static bool TryWithdrawGold(int amount) => WithdrawBank(amount, 0, 0);
        internal static bool TryWithdrawSoulstones(int amount) => WithdrawBank(0, amount, 0);
        internal static bool TryWithdrawKey() => WithdrawBank(0, 0, 1);

        internal static void ResetBank()
        {
            bool fired = false;
            lock (_lock)
            {
                if (_bankGold == 0 && _bankSoulstones == 0 && _bankKeys == 0) return;
                _bankGold = 0;
                _bankSoulstones = 0;
                _bankKeys = 0;
                if (_activePath != null)
                {
                    _dirty = true;
                    fired = true;
                }
            }
            if (fired) RaiseBankChanged();
        }

        private static void DepositBank(int gold, int soulstones, int keys)
        {
            bool fired = false;
            lock (_lock)
            {
                if (gold != 0) _bankGold = ClampBank(_bankGold + gold);
                if (soulstones != 0) _bankSoulstones = ClampBank(_bankSoulstones + soulstones);
                if (keys != 0) _bankKeys = ClampBank(_bankKeys + keys);
                if (_activePath != null)
                {
                    _dirty = true;
                    fired = true;
                }
            }
            if (fired) RaiseBankChanged();
        }

        private static bool WithdrawBank(int gold, int soulstones, int keys)
        {
            bool fired = false;
            lock (_lock)
            {
                if (gold > 0 && _bankGold < gold) return false;
                if (soulstones > 0 && _bankSoulstones < soulstones) return false;
                if (keys > 0 && _bankKeys < keys) return false;
                if (gold > 0) _bankGold -= gold;
                if (soulstones > 0) _bankSoulstones -= soulstones;
                if (keys > 0) _bankKeys -= keys;
                if (_activePath != null)
                {
                    _dirty = true;
                    fired = true;
                }
            }
            if (fired) RaiseBankChanged();
            return true;
        }

        private static int ClampBank(int value) => value < 0 ? 0 : value;

        private static void RaiseBankChanged()
        {
            var handler = OnBankChanged;
            if (handler == null) return;
            try { handler(); }
            catch (Exception ex) { Plugin.Log($"bank changed callback failed: {ex.Message}"); }
        }

        internal static int ShadeSliverCount
        {
            get { lock (_lock) return _shadeSliverCount; }
        }

        internal static int ShadeSliverTotal
        {
            get { lock (_lock) return _shadeSliverTotal; }
        }

        internal static int ShadeSliverRequired
        {
            get { lock (_lock) return _shadeSliverRequired; }
        }

        internal static void ConfigureShadeSliverGoal(int total, int required)
        {
            if (total < 0) total = 0;
            if (required < 0) required = 0;
            lock (_lock)
            {
                _shadeSliverTotal = total;
                _shadeSliverRequired = required;
                if (_activePath != null) _dirty = true;
            }
        }

        internal static int AddShadeSliver()
        {
            lock (_lock)
            {
                _shadeSliverCount++;
                if (_activePath != null) _dirty = true;
                return _shadeSliverCount;
            }
        }

        internal static int BossKillsRequired
        {
            get { lock (_lock) return _bossKillsRequired; }
        }

        internal static void ConfigureBossKillGoal(int required)
        {
            if (required < 1) required = 1;
            if (required > 50) required = 50;
            lock (_lock)
            {
                _bossKillsRequired = required;
                if (_activePath != null) _dirty = true;
            }
        }

        internal static int NoteBossKill(string key)
        {
            if (string.IsNullOrEmpty(key)) return 0;
            lock (_lock)
            {
                _bossKillCounts.TryGetValue(key, out int count);
                count++;
                _bossKillCounts[key] = count;
                if (_activePath != null) _dirty = true;
                return count;
            }
        }

        internal static int GetBossKillCount(string key)
        {
            if (string.IsNullOrEmpty(key)) return 0;
            lock (_lock) return _bossKillCounts.TryGetValue(key, out int count) ? count : 0;
        }

        internal static Dictionary<string, int> SnapshotBossKillCounts()
        {
            lock (_lock) return new Dictionary<string, int>(_bossKillCounts, StringComparer.Ordinal);
        }

        internal static int UnlockConsumablesTier
        {
            get { lock (_lock) return _unlockConsumables; }
        }

        internal static int UnlockSkillBooksTier
        {
            get { lock (_lock) return _unlockSkillBooks; }
        }

        internal static int SoulStonesTier
        {
            get { lock (_lock) return _soulStonesTier; }
        }

        internal static int GoldTier
        {
            get { lock (_lock) return _goldTier; }
        }

        internal static int StoragePickTier
        {
            get { lock (_lock) return _storagePickTier; }
        }

        internal static int GetUpgradeMax(string key)
        {
            if (key == null || !_upgradeCosts.TryGetValue(key, out var costs)) return 0;
            return costs.Length;
        }

        internal static int GetUpgradeTier(string key)
        {
            if (key == null) return 0;
            lock (_lock)
            {
                if (key == UpgradeUnlockConsumables) return _unlockConsumables;
                if (key == UpgradeUnlockSkillBooks) return _unlockSkillBooks;
                if (key == UpgradeSoulStones) return _soulStonesTier;
                if (key == UpgradeGold) return _goldTier;
                if (key == UpgradeStoragePicks) return _storagePickTier;
            }
            return 0;
        }

        internal static int GetNextUpgradeCost(string key)
        {
            if (key == null || !_upgradeCosts.TryGetValue(key, out var costs)) return -1;
            int tier = GetUpgradeTier(key);
            return tier < costs.Length ? costs[tier] : -1;
        }

        internal static bool TryBuyUpgrade(string key)
        {
            if (key == null || !_upgradeCosts.TryGetValue(key, out var costs)) return false;
            lock (_lock)
            {
                int tier;
                if (key == UpgradeUnlockConsumables) tier = _unlockConsumables;
                else if (key == UpgradeUnlockSkillBooks) tier = _unlockSkillBooks;
                else if (key == UpgradeSoulStones) tier = _soulStonesTier;
                else if (key == UpgradeGold) tier = _goldTier;
                else if (key == UpgradeStoragePicks) tier = _storagePickTier;
                else return false;

                if (tier >= costs.Length) return false;
                int cost = costs[tier];
                if (_lucyDolls < cost) return false;
                _lucyDolls -= cost;

                if (key == UpgradeUnlockConsumables) _unlockConsumables = tier + 1;
                else if (key == UpgradeUnlockSkillBooks) _unlockSkillBooks = tier + 1;
                else if (key == UpgradeSoulStones) _soulStonesTier = tier + 1;
                else if (key == UpgradeGold) _goldTier = tier + 1;
                else _storagePickTier = tier + 1;

                if (_activePath != null) _dirty = true;
                return true;
            }
        }

        internal static int StartingSoulStonesBonus
        {
            get { lock (_lock) return _soulStonesTier * 3; }
        }

        internal static int StartingGoldBonus
        {
            get { lock (_lock) return _goldTier * 150; }
        }

        internal static int ExtraStartingStoragePicks
        {
            get { lock (_lock) return _storagePickTier; }
        }

        internal static int LucyDollsSpentOnUpgrades()
        {
            lock (_lock)
            {
                int total = 0;
                foreach (string key in UpgradeKeys)
                {
                    if (!_upgradeCosts.TryGetValue(key, out var costs)) continue;
                    int tier = Math.Min(GetUpgradeTier(key), costs.Length);
                    for (int i = 0; i < tier; i++) total += costs[i];
                }
                return total;
            }
        }

        private static void LoadUpgradeTier(JObject root, string key)
        {
            if (!_upgradeCosts.TryGetValue(key, out var costs)) return;
            if (!TryToInt(root[key], out int val)) return;
            val = Math.Max(0, Math.Min(val, costs.Length));
            lock (_lock)
            {
                if (key == UpgradeUnlockConsumables) _unlockConsumables = val;
                else if (key == UpgradeUnlockSkillBooks) _unlockSkillBooks = val;
                else if (key == UpgradeSoulStones) _soulStonesTier = val;
                else if (key == UpgradeGold) _goldTier = val;
                else if (key == UpgradeStoragePicks) _storagePickTier = val;
            }
        }

        internal static void BeginBatch()
        {
            lock (_lock) _batchDepth++;
        }

        internal static void EndBatch()
        {
            lock (_lock)
            {
                if (_batchDepth > 0) _batchDepth--;
                if (_batchDepth == 0 && _activePath != null && _dirty) _lastFlushTicks = 0;
            }
        }

        internal static int BumpMultiWorldSent()
        {
            lock (_lock)
            {
                _multiWorldSent++;
                if (_activePath != null) _dirty = true;
                return _multiWorldSent;
            }
        }

        internal static int BumpFriendshipGiftsGranted()
        {
            lock (_lock)
            {
                _friendshipGiftsGranted++;
                if (_activePath != null) _dirty = true;
                return _friendshipGiftsGranted;
            }
        }

        internal static int GetDropsSinceLastAPCheck()
        {
            lock (_lock) return _dropsSinceLastAPCheck;
        }

        internal static int IncrementDropsSinceLastAPCheck()
        {
            lock (_lock)
            {
                _dropsSinceLastAPCheck++;
                if (_activePath != null) _dirty = true;
                return _dropsSinceLastAPCheck;
            }
        }

        internal static void ResetDropsSinceLastAPCheck()
        {
            lock (_lock)
            {
                _dropsSinceLastAPCheck = 0;
                if (_activePath != null) _dirty = true;
            }
        }

        internal static bool IsFlushInProgress
        {
            get { lock (_lock) return _flushInProgress; }
        }

        internal static int PendingTrapCount
        {
            get { lock (_lock) return _pendingTraps.Count; }
        }

        internal static List<string> SnapshotPendingTraps()
        {
            lock (_lock) return new List<string>(_pendingTraps);
        }

        internal static void EnqueueTrap(string trapName)
        {
            if (string.IsNullOrEmpty(trapName)) return;
            bool added;
            lock (_lock)
            {
                added = !_pendingTraps.Contains(trapName);
                if (added)
                {
                    _pendingTraps.Add(trapName);
                    if (_activePath != null) _dirty = true;
                }
            }
            if (added) SaveImmediate();
        }

        internal static bool RemovePendingTrapAt(int index)
        {
            lock (_lock)
            {
                if (index < 0 || index >= _pendingTraps.Count) return false;
                _pendingTraps.RemoveAt(index);
                if (_activePath != null) _dirty = true;
            }
            SaveImmediate();
            return true;
        }

        internal static bool ConsumePendingTrap(string trapName)
        {
            if (string.IsNullOrEmpty(trapName)) return false;
            lock (_lock)
            {
                int index = _pendingTraps.IndexOf(trapName);
                if (index < 0) return false;
                _pendingTraps.RemoveAt(index);
                if (_activePath != null) _dirty = true;
            }
            SaveImmediate();
            return true;
        }

        internal static void ClearPendingTraps()
        {
            bool cleared;
            lock (_lock)
            {
                cleared = _pendingTraps.Count > 0;
                _pendingTraps.Clear();
                if (cleared && _activePath != null) _dirty = true;
            }
            if (cleared) SaveImmediate();
        }

        private static void SaveImmediate()
        {
            MarkDirty();
            Flush();
        }

        internal static bool RecordApUnlockedCharacter(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            bool added;
            lock (_lock)
            {
                added = _apUnlockedCharacters.Add(key);
                if (added && _activePath != null) _dirty = true;
            }
            if (added)
            {
                CharacterLock.NoteApUnlockChanged();
                GameHooks.MarkRosterDirty();
            }
            return added;
        }

        internal static bool IsApUnlockedCharacter(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            lock (_lock) return _apUnlockedCharacters.Contains(key);
        }

        internal static List<string> SnapshotApUnlockedCharacters()
        {
            lock (_lock) return new List<string>(_apUnlockedCharacters);
        }

        internal static bool HasUnlockedItem(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            return !APTables.IsAPItemKey(key) || StartStorage.Contains(key);
        }

        internal static bool RecordApUnlockedLabSkill(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            bool added;
            lock (_lock)
            {
                added = _apUnlockedLabSkills.Add(key);
                if (added && _activePath != null) _dirty = true;
            }
            if (added) GameHooks.ApplyUnlockedLabSkillsToNowData();
            return added;
        }

        internal static bool IsApUnlockedLabSkill(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            lock (_lock) return _apUnlockedLabSkills.Contains(key);
        }

        internal static List<string> SnapshotApUnlockedLabSkills()
        {
            lock (_lock) return new List<string>(_apUnlockedLabSkills);
        }

        internal static string CurrentIdentityKey
        {
            get { lock (_lock) return _identityKey; }
        }

        private const double FlushIntervalSeconds = 5.0;

        internal static void OnConnected(string url, string slotName, string seed)
        {
            try
            {
                string serverKey = SanitizePart(StripScheme(url), "server");
                string slotKey = SanitizePart(slotName, "slot");
                string seedKey = string.IsNullOrWhiteSpace(seed) ? null : SanitizePart(seed.Trim(), "seed");
                string identityKey = seedKey != null
                    ? $"{seedKey}__{serverKey}__{slotKey}"
                    : $"{serverKey}__{slotKey}";
                string path = Path.Combine(SaveDataDir, $"{identityKey}.json");

                lock (_lock)
                {
                    if (_activePath != null && !string.Equals(_activePath, path, StringComparison.Ordinal))
                    {
                        FlushLocked();
                        ItemBridge.ResetSeen();
                        StartStorage.ResetPool();
                        _apUnlockedCharacters.Clear();
                        _apUnlockedLabSkills.Clear();
                        Plugin.Log($"save identity switched -> {Path.GetFileName(path)}");
                    }
                    _activePath = path;
                    _identityKey = identityKey;
                    _dirty = false;
                }

                SaveRoute.SyncIdentity();
                QuarantineOtherIdentities(path);

                LoadFromDisk(path, out int checks, out int items);

                CharacterLock.StripNonApFromSavePool();
                GameHooks.StripNonApLabSkillsFromNowData();
                GameHooks.SeedMirrorSkinUnlock();
                WorldFlagManager.SyncNowData();

                Plugin.Log($"save system: server={serverKey} slot={slotKey} file={path} (loaded {checks} checks, {items} items)");
            }
            catch (Exception ex)
            {
                Plugin.Log($"save system: OnConnected failed: {ex.Message}");
            }
        }

        internal static void MarkDirty()
        {
            lock (_lock)
            {
                if (_activePath != null) _dirty = true;
            }
        }

        internal static void Pump()
        {
            lock (_lock)
            {
                if (_activePath == null || !_dirty || _batchDepth > 0) return;
                long now = DateTime.UtcNow.Ticks;
                if (now - _lastFlushTicks < (long)(FlushIntervalSeconds * TimeSpan.TicksPerSecond)) return;
                FlushLocked();
            }
        }

        internal static void Flush()
        {
            lock (_lock) FlushLocked();
        }

        internal static void FlushIfDirty()
        {
            lock (_lock)
            {
                if (_activePath != null && _dirty) FlushLocked();
            }
        }

        private static string HiddenDir => Path.Combine(SaveDataDir, "_hidden");

        private static void QuarantineOtherIdentities(string activePath)
        {
            try
            {
                if (!Directory.Exists(SaveDataDir)) return;
                string activeName = Path.GetFileName(activePath);

                bool moved = false;
                foreach (string file in Directory.GetFiles(SaveDataDir, "*.json"))
                {
                    if (string.Equals(Path.GetFileName(file), activeName, StringComparison.Ordinal)) continue;
                    Directory.CreateDirectory(HiddenDir);
                    string dest = UniquePath(Path.Combine(HiddenDir, Path.GetFileName(file)));
                    File.Move(file, dest);
                    moved = true;
                }
                if (moved) Plugin.Log("save system: other-identity saves hidden in _hidden");
            }
            catch (Exception ex)
            {
                Plugin.Log($"save system: quarantine failed: {ex.Message}");
            }
        }

        internal static void RestoreHidden()
        {
            try
            {
                if (!Directory.Exists(HiddenDir)) return;
                Directory.CreateDirectory(SaveDataDir);

                int restored = 0;
                foreach (string file in Directory.GetFiles(HiddenDir, "*.json"))
                {
                    string dest = UniquePath(Path.Combine(SaveDataDir, Path.GetFileName(file)));
                    File.Move(file, dest);
                    restored++;
                }
                if (restored > 0) Plugin.Log($"save system: restored {restored} hidden save(s)");
                if (Directory.GetFiles(HiddenDir).Length == 0 &&
                    Directory.GetDirectories(HiddenDir).Length == 0)
                    Directory.Delete(HiddenDir);
            }
            catch (Exception ex)
            {
                Plugin.Log($"save system: restore failed: {ex.Message}");
            }
        }

        private static string UniquePath(string path)
        {
            if (!File.Exists(path)) return path;
            string dir = Path.GetDirectoryName(path);
            string name = Path.GetFileNameWithoutExtension(path);
            string ext = Path.GetExtension(path);
            for (int i = 1; i < 1000; i++)
            {
                string suffix = i == 1 ? "" : i.ToString(CultureInfo.InvariantCulture);
                string candidate = Path.Combine(dir, $"{name}_restored{suffix}{ext}");
                if (!File.Exists(candidate)) return candidate;
            }
            return path;
        }

        private static string SaveDataDir =>
            Path.Combine(Application.persistentDataPath, "Mod", "ChronoArkAP", "SaveData");

        private static JObject BuildBossKillCountsJson()
        {
            lock (_lock)
            {
                var obj = new JObject();
                foreach (var pair in _bossKillCounts)
                    obj[pair.Key] = pair.Value;
                return obj;
            }
        }

        private static void FlushLocked()
        {
            string path = _activePath;
            if (path == null || !_dirty) return;

            _flushInProgress = true;
            try
            {
                var locs = ItemBridge.SnapshotSeenLocations();
                locs.Sort();
                var items = ItemBridge.SnapshotSeenItems();
                items.Sort();

                var storage = StartStorage.SnapshotPool();
                storage.Sort();

                var runPicks = StartStorage.SnapshotRunPicks();

                var chars = SnapshotApUnlockedCharacters();
                chars.Sort();

                var labSkills = SnapshotApUnlockedLabSkills();
                labSkills.Sort();

                var pendingTraps = SnapshotPendingTraps();

                var root = new JObject
                {
                    ["saved_utc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                    ["checked_locations"] = new JArray(locs.ToArray()),
                    ["received_items"] = new JArray(items.ToArray()),
                    ["storage_items"] = new JArray(storage.ToArray()),
                    ["run_picks"] = new JArray(runPicks.ToArray()),
                    ["unlocked_characters"] = new JArray(chars.ToArray()),
                    ["unlocked_lab_skills"] = new JArray(labSkills.ToArray()),
                    ["pending_traps"] = new JArray(pendingTraps.ToArray()),
                    ["multiworld_items_sent"] = _multiWorldSent,
                    ["friendship_gifts_granted"] = _friendshipGiftsGranted,
                    ["last_processed_item_index"] = _lastProcessedItemIndex,
                    ["drops_since_last_ap_check"] = _dropsSinceLastAPCheck,
                    ["lucy_dolls"] = _lucyDolls,
                    ["bank_gold"] = _bankGold,
                    ["bank_soulstones"] = _bankSoulstones,
                    ["bank_keys"] = _bankKeys,
                    ["shade_sliver_count"] = _shadeSliverCount,
                    ["shade_sliver_total"] = _shadeSliverTotal,
                    ["shade_sliver_required"] = _shadeSliverRequired,
                    ["boss_kills_required"] = _bossKillsRequired,
                    ["boss_kill_counts"] = BuildBossKillCountsJson(),
                    [UpgradeUnlockConsumables] = _unlockConsumables,
                    [UpgradeUnlockSkillBooks] = _unlockSkillBooks,
                    [UpgradeSoulStones] = _soulStonesTier,
                    [UpgradeGold] = _goldTier,
                    [UpgradeStoragePicks] = _storagePickTier,
                };

                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, root.ToString(Newtonsoft.Json.Formatting.None));
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);

                _dirty = false;
                _lastFlushTicks = DateTime.UtcNow.Ticks;
                Plugin.Log($"save written: {Path.GetFileName(path)} ({locs.Count} checks, {items.Count} items)");
            }
            catch (Exception ex)
            {
                Plugin.Log($"save system: flush failed: {ex.Message}");
            }
            finally
            {
                _flushInProgress = false;
            }
        }

        private static void LoadFromDisk(string path, out int checks, out int items)
        {
            checks = 0;
            items = 0;
            lock (_lock)
            {
                _multiWorldSent = 0;
                _friendshipGiftsGranted = 0;
                _lastProcessedItemIndex = -1;
                _lucyDolls = 0;
                _bankGold = 0;
                _bankSoulstones = 0;
                _bankKeys = 0;
                _shadeSliverCount = 0;
                _shadeSliverTotal = 0;
                _shadeSliverRequired = 0;
                _bossKillsRequired = 1;
                _bossKillCounts.Clear();
                _unlockConsumables = 0;
                _unlockSkillBooks = 0;
                _soulStonesTier = 0;
                _goldTier = 0;
                _storagePickTier = 0;
                _pendingTraps.Clear();
            }
            try
            {
                if (!File.Exists(path)) return;
                var root = JObject.Parse(File.ReadAllText(path));

                if (TryToInt(root["multiworld_items_sent"], out int mwSent))
                    lock (_lock) _multiWorldSent = Math.Max(0, mwSent);

                if (TryToInt(root["friendship_gifts_granted"], out int fgg))
                    lock (_lock) _friendshipGiftsGranted = Math.Max(0, fgg);

                if (TryToInt(root["drops_since_last_ap_check"], out int dsac))
                    lock (_lock) _dropsSinceLastAPCheck = Math.Max(0, dsac);

                if (TryToInt(root["lucy_dolls"], out int ld))
                    lock (_lock) _lucyDolls = Math.Max(0, ld);

                if (TryToInt(root["bank_gold"], out int bg))
                    lock (_lock) _bankGold = Math.Max(0, bg);

                if (TryToInt(root["bank_soulstones"], out int bss))
                    lock (_lock) _bankSoulstones = Math.Max(0, bss);

                if (TryToInt(root["bank_keys"], out int bk))
                    lock (_lock) _bankKeys = Math.Max(0, bk);

                if (TryToInt(root["shade_sliver_count"], out int ssc))
                    lock (_lock) _shadeSliverCount = Math.Max(0, ssc);

                if (TryToInt(root["shade_sliver_total"], out int sst))
                    lock (_lock) _shadeSliverTotal = Math.Max(0, sst);

                if (TryToInt(root["shade_sliver_required"], out int ssr))
                    lock (_lock) _shadeSliverRequired = Math.Max(0, ssr);

                if (TryToInt(root["boss_kills_required"], out int bkr))
                    lock (_lock) _bossKillsRequired = Math.Max(1, Math.Min(50, bkr));

                if (root["boss_kill_counts"] is JObject bkcObj)
                {
                    lock (_lock)
                    {
                        foreach (var prop in bkcObj.Properties())
                        {
                            if (TryToInt(prop.Value, out int val) && val > 0)
                                _bossKillCounts[prop.Name] = val;
                        }
                    }
                }

                LoadUpgradeTier(root, UpgradeUnlockConsumables);
                LoadUpgradeTier(root, UpgradeUnlockSkillBooks);
                LoadUpgradeTier(root, UpgradeSoulStones);
                LoadUpgradeTier(root, UpgradeGold);
                LoadUpgradeTier(root, UpgradeStoragePicks);

                if (root["last_processed_item_index"] != null &&
                    TryToInt(root["last_processed_item_index"], out int wm) && wm >= 0)
                {
                    AdvanceLastProcessedItemIndex(wm);
                }

                if (root["checked_locations"] is JArray locArr && locArr.Count > 0)
                {
                    var locs = new List<int>(locArr.Count);
                    foreach (var t in locArr)
                    {
                        if (t.Type == JTokenType.Integer && TryToInt(t, out int id)) locs.Add(id);
                    }
                    ItemBridge.SeenLocations(locs);
                    checks = locs.Count;
                }

                if (root["received_items"] is JArray itemArr && itemArr.Count > 0)
                {
                    var its = new List<int>(itemArr.Count);
                    foreach (var t in itemArr)
                    {
                        if (t.Type == JTokenType.Integer && TryToInt(t, out int id)) its.Add(id);
                    }
                    ItemBridge.SeenItems(its);
                    items = its.Count;
                }

                if (root["storage_items"] is JArray storageArr && storageArr.Count > 0)
                {
                    var keys = new List<string>(storageArr.Count);
                    foreach (var t in storageArr)
                    {
                        if (t.Type == JTokenType.String)
                        {
                            string s = t.Value<string>();
                            if (!string.IsNullOrEmpty(s)) keys.Add(s);
                        }
                    }
                    StartStorage.LoadPool(keys);

                    if (root["run_picks"] is JArray picksArr && picksArr.Count > 0)
                    {
                        var picks = new List<int>(picksArr.Count);
                        foreach (var t in picksArr)
                        {
                            if (t.Type == JTokenType.Integer && TryToInt(t, out int id)) picks.Add(id);
                        }
                        StartStorage.RestoreRunPicks(picks);
                        Plugin.Log($"save system: restored {picks.Count} run pick(s) from save file");
                    }
                }

                if (root["unlocked_characters"] is JArray charArr && charArr.Count > 0)
                {
                    int charCount;
                    lock (_lock)
                    {
                        foreach (var t in charArr)
                        {
                            if (t.Type == JTokenType.String)
                            {
                                string s = t.Value<string>();
                                if (!string.IsNullOrEmpty(s)) _apUnlockedCharacters.Add(s);
                            }
                        }
                        charCount = _apUnlockedCharacters.Count;
                    }
                    CharacterLock.NoteApUnlockChanged();
                    Plugin.Log($"save system: restored {charCount} AP-unlocked character(s)");
                }

                if (root["unlocked_lab_skills"] is JArray labArr && labArr.Count > 0)
                {
                    int labCount;
                    lock (_lock)
                    {
                        foreach (var t in labArr)
                        {
                            if (t.Type == JTokenType.String)
                            {
                                string s = t.Value<string>();
                                if (!string.IsNullOrEmpty(s)) _apUnlockedLabSkills.Add(s);
                            }
                        }
                        labCount = _apUnlockedLabSkills.Count;
                    }
                    Plugin.Log($"save system: restored {labCount} AP-unlocked lab skill(s)");
                }

                if (root["pending_traps"] is JArray trapArr && trapArr.Count > 0)
                {
                    lock (_lock)
                    {
                        foreach (var t in trapArr)
                        {
                            if (t.Type == JTokenType.String)
                            {
                                string s = t.Value<string>();
                                if (!string.IsNullOrEmpty(s) && !_pendingTraps.Contains(s)) _pendingTraps.Add(s);
                            }
                        }
                    }
                    Plugin.Log($"save system: restored {PendingTrapCount} pending trap(s)");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log($"save system: load failed for {path}: {ex.Message}");
                try { File.Delete(path); } catch { }
            }
        }

        private static bool TryToInt(JToken t, out int value)
        {
            try { value = t.Value<int>(); return true; }
            catch { value = 0; return false; }
        }

        private static string StripScheme(string url)
        {
            if (string.IsNullOrEmpty(url)) return "";
            string s = url;
            if (s.StartsWith("ws://", StringComparison.OrdinalIgnoreCase)) s = s.Substring(5);
            if (s.StartsWith("wss://", StringComparison.OrdinalIgnoreCase)) s = s.Substring(6);
            return s.TrimEnd('/');
        }

        private static string SanitizePart(string raw, string fallback)
        {
            if (string.IsNullOrEmpty(raw)) return fallback;

            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(raw.Length);
            foreach (char c in raw)
                sb.Append((Array.IndexOf(invalid, c) >= 0 || char.IsControl(c)) ? '_' : c);

            string s = sb.ToString().Trim();
            if (s.Length == 0) return fallback;

            const int MaxLen = 64;
            if (s.Length > MaxLen || !string.Equals(s, raw, StringComparison.Ordinal))
                s = $"{s.Substring(0, Math.Min(s.Length, MaxLen))}_{ShortHash(raw)}";
            return s;
        }

        private static string ShortHash(string s)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(s));
                var sb = new StringBuilder(8);
                for (int i = 0; i < 4; i++) sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }
    }
}
