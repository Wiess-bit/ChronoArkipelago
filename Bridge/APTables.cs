using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Archipelago.MultiClient.Net.Enums;
using Newtonsoft.Json.Linq;

namespace ChronoArkAP.Bridge
{
    internal static class APTables
    {
        internal static readonly HashSet<string> NonRandomizedKeys =
            new HashSet<string>(StringComparer.Ordinal) { "LucysNecklace" };

        private static bool _loaded;
        private static Dictionary<string, int> _locationIdByName;
        private static Dictionary<int, string> _itemKeyById;
        private static Dictionary<string, string> _characterData;
        private static HashSet<string> _apItemKeys;

        private static readonly object _tableLock = new object();

        private static readonly List<int> _poolSlotIds = new List<int>();
        private static readonly HashSet<int> _offeredThisRun = new HashSet<int>();

        private static volatile int _checkOrderSeed;
        private static int[] _shopCheckOrder;
        private static int _shopCheckOrderSeed;
        private static int _shopCheckOrderCount;

        private static readonly HashSet<string> _labSkillKeys = new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> _labSkillPublicKeys = new HashSet<string>(StringComparer.Ordinal);
        private static Dictionary<string, string> _labSkillNameToKey;

        private static volatile bool _shopChecksEnabled;
        internal static bool ShopChecksEnabled => _shopChecksEnabled;
        internal static void SetShopChecksEnabled(bool enabled) => _shopChecksEnabled = enabled;

        private static volatile int _shopCheckCount;
        internal static int ShopCheckCount => _shopCheckCount;

        public static void Load()
        {
            if (_loaded) return;
            _locationIdByName = new Dictionary<string, int>(StringComparer.Ordinal);
            _itemKeyById = new Dictionary<int, string>();
            _characterData = new Dictionary<string, string>(StringComparer.Ordinal);
            _apItemKeys = new HashSet<string>(StringComparer.Ordinal);
            _loaded = true;

            string json = ReadResource();
            if (json == null)
            {
                Plugin.Log("ap_tables.json resource not found; ID mapping disabled");
                return;
            }

            try
            {
                var root = JObject.Parse(json);

                if (root["locations"] is JObject loc)
                {
                    foreach (var prop in loc.Properties())
                        _locationIdByName[prop.Name] = prop.Value.Value<int>();
                }

                if (root["shops"] is JObject shops)
                {
                    int shopIndex = 1;
                    lock (_tableLock)
                    {
                        foreach (var prop in shops.Properties())
                        {
                            _locationIdByName[$"Shop Check {shopIndex}"] = prop.Value.Value<int>();
                            shopIndex++;
                        }
                    }
                    _shopCheckCount = shopIndex - 1;
                }

                if (root["victory"] is JObject victory)
                {
                    lock (_tableLock)
                    {
                        foreach (var prop in victory.Properties())
                            _locationIdByName[prop.Name] = prop.Value.Value<int>();
                    }
                }

                if (root["items"] is JObject items)
                {
                    foreach (var prop in items.Properties())
                        _itemKeyById[int.Parse(prop.Name)] = prop.Value.Value<string>();
                    foreach (var key in _itemKeyById.Values)
                    {
                        if (!NonRandomizedKeys.Contains(key)) _apItemKeys.Add(key);
                    }
                }

                if (root["character_data"] is JObject cd)
                {
                    foreach (var prop in cd.Properties())
                        _characterData[prop.Name] = prop.Value.Value<string>();
                }

                if (_labSkillNameToKey == null)
                    _labSkillNameToKey = new Dictionary<string, string>(StringComparer.Ordinal);
                if (root["lab_skills"] is JObject ls)
                {
                    foreach (var prop in ls.Properties())
                        _labSkillNameToKey[prop.Name] = prop.Value.Value<string>();
                }

                Plugin.Log($"ap tables loaded: {_locationIdByName.Count} locations, {_itemKeyById.Count} items, {_characterData.Count} investigators");
            }
            catch (Exception ex)
            {
                Plugin.Log($"failed to parse ap tables: {ex.Message}");
            }
        }

        private static string ReadResource()
        {
            var asm = Assembly.GetExecutingAssembly();
            foreach (var name in asm.GetManifestResourceNames())
            {
                if (!name.EndsWith("ap_tables.json", StringComparison.OrdinalIgnoreCase)) continue;
                using (var stream = asm.GetManifestResourceStream(name))
                using (var reader = new StreamReader(stream))
                {
                    return reader.ReadToEnd();
                }
            }
            return null;
        }

        public static bool TryGetLocationId(string locationName, out int id)
        {
            Load();
            lock (_tableLock)
            {
                if (locationName != null && _locationIdByName != null &&
                    _locationIdByName.TryGetValue(locationName, out id))
                    return true;
            }
            id = 0;
            return false;
        }

        public static void AddAllLocationIds(List<int> ids)
        {
            Load();
            if (ids == null) return;
            lock (_tableLock)
            {
                if (_locationIdByName == null) return;
                foreach (var kv in _locationIdByName)
                {
                    if (!ids.Contains(kv.Value)) ids.Add(kv.Value);
                }
            }
        }

        public static int KnownLocationCount()
        {
            Load();
            lock (_tableLock) return _locationIdByName?.Count ?? 0;
        }

        public static bool TryGetItemKey(int id, out string key)
        {
            Load();
            if (_itemKeyById != null && _itemKeyById.TryGetValue(id, out key))
                return true;
            key = null;
            return false;
        }

        public static bool TryCharacterDataGameKey(string itemName, out string gameKey)
        {
            Load();
            if (_characterData != null && itemName != null && _characterData.TryGetValue(itemName, out gameKey))
                return true;
            gameKey = null;
            return false;
        }

        public static bool IsAPItemKey(string key)
        {
            Load();
            return _apItemKeys != null && key != null && _apItemKeys.Contains(key);
        }

        internal static bool IsRecordEligibleKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            return key.StartsWith("Record_", StringComparison.Ordinal) ||
                   key.StartsWith("VoiceRecording_", StringComparison.Ordinal);
        }

        internal static bool IsAPPlaceholderKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            return key.StartsWith("AP_Item_", StringComparison.Ordinal) ||
                   key.StartsWith("AP_Prog_", StringComparison.Ordinal);
        }

        internal static string ResolvePlaceholderKey(ItemBase original, bool isProgression)
        {
            string prefix = isProgression ? "AP_Prog_" : "AP_Item_";
            if (original is Item_Equip) return prefix + "Equip";
            if (original is Item_Passive) return prefix + "Passive";
            if (original is Item_Scroll) return prefix + "Scroll";
            if (original is Item_Misc) return prefix + "Misc";
            return prefix + "Consume";
        }

        // shared AP Check presentation: one flags->hex map + one tooltip footer line
        internal static string ItemFlagsColorHex(int flags)
        {
            var f = (ItemFlags)flags;
            if ((f & ItemFlags.Advancement) != 0) return "#AF99EF";
            if ((f & ItemFlags.NeverExclude) != 0) return "#00FFFF";
            if ((f & ItemFlags.Trap) != 0) return "#FF4444";
            return "#FFFFFF";
        }

        internal static string ScoutRewardLine(string ownerName, string rewardName, int flags) =>
            "For: " + ownerName + "\nReward: <" + "color=" + ItemFlagsColorHex(flags) + ">" +
            rewardName + "</" + "color>";

        internal static void SetCheckShuffleSeed(string seed, string slotName)
        {
            int newSeed = !string.IsNullOrEmpty(seed) ? Fnv1a($"{seed}_{slotName ?? ""}") : 0;
            lock (_tableLock)
            {
                _checkOrderSeed = newSeed;
                _shopCheckOrder = null;
                _shopCheckOrderSeed = 0;
            }
            Plugin.Log(newSeed != 0
                ? $"check-order shuffle seed: {newSeed:X8} (seed+{slotName ?? "?"})"
                : "check-order shuffle disabled (no room seed) -- sequential order");
        }

        private static int Fnv1a(string s)
        {
            unchecked
            {
                uint hash = 2166136261u;
                for (int i = 0; i < s.Length; i++)
                {
                    hash ^= s[i];
                    hash *= 16777619u;
                }
                return (int)(hash & 0x7FFFFFFFu);
            }
        }

        private static void ShuffleCheckOrder(List<int> list)
        {
            int seed = _checkOrderSeed;
            if (seed == 0 || list.Count < 2) return;
            var rng = new Random(seed);
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                int tmp = list[i];
                list[i] = list[j];
                list[j] = tmp;
            }
        }

        private static int[] ShopCheckScanOrder(int count)
        {
            if (count <= 0) return null;
            int seed = _checkOrderSeed;
            lock (_tableLock)
            {
                if (seed != 0 && (_shopCheckOrder == null ||
                                  _shopCheckOrderSeed != seed ||
                                  _shopCheckOrderCount != count))
                {
                    var list = new List<int>(count);
                    for (int i = 1; i <= count; i++) list.Add(i);
                    ShuffleCheckOrder(list);
                    _shopCheckOrder = list.ToArray();
                    _shopCheckOrderSeed = seed;
                    _shopCheckOrderCount = count;
                }
                if (_shopCheckOrder != null &&
                    _shopCheckOrderSeed == seed &&
                    _shopCheckOrderCount == count)
                    return (int[])_shopCheckOrder.Clone();
                return null;
            }
        }

        public static void SetPoolSlotIds(List<int> ids)
        {
            Load();
            lock (_tableLock)
            {
                _poolSlotIds.Clear();
                if (ids != null)
                {
                    for (int i = 0; i < ids.Count; i++)
                        _poolSlotIds.Add(ids[i]);
                }
                ShuffleCheckOrder(_poolSlotIds);
                if (_locationIdByName != null)
                {
                    for (int i = 0; i < _poolSlotIds.Count; i++)
                        _locationIdByName[$"Item Reward {i + 1}"] = _poolSlotIds[i];
                }
                string orderDesc = _checkOrderSeed != 0
                    ? $" (shuffled, seed {_checkOrderSeed:X8})"
                    : " (sequential -- no shuffle seed)";
                Plugin.Log($"item pool slots registered: {_poolSlotIds.Count}{orderDesc}");
            }
        }

        public static void SetLabSkillKeys(List<string> keys, List<string> publicKeys)
        {
            Load();
            lock (_tableLock)
            {
                _labSkillKeys.Clear();
                _labSkillPublicKeys.Clear();
                if (keys != null)
                {
                    foreach (var k in keys)
                        if (!string.IsNullOrEmpty(k)) _labSkillKeys.Add(k);
                }
                if (publicKeys != null)
                {
                    foreach (var k in publicKeys)
                        if (!string.IsNullOrEmpty(k)) _labSkillPublicKeys.Add(k);
                }
                Plugin.Log($"lab skill keys registered: {_labSkillKeys.Count} ({_labSkillPublicKeys.Count} public)");
            }
        }

        public static bool IsLabSkillPublicKey(string key)
        {
            Load();
            if (key == null) return false;
            lock (_tableLock) return _labSkillPublicKeys.Contains(key);
        }

        public static bool IsLabSkillKey(string key)
        {
            Load();
            if (key == null) return false;
            lock (_tableLock) return _labSkillKeys.Contains(key);
        }

        public static bool TryGetLabSkillKey(string apItemName, out string skillKey)
        {
            Load();
            skillKey = null;
            if (apItemName == null) return false;
            lock (_tableLock)
            {
                return _labSkillNameToKey != null && _labSkillNameToKey.TryGetValue(apItemName, out skillKey);
            }
        }

        public static int NextUncheckedPoolSlotId()
        {
            Load();
            List<int> candidates = CollectUncheckedCandidates();
            if (candidates.Count == 0) return 0;
            return candidates[UnityEngine.Random.Range(0, candidates.Count)];
        }

        internal static void MarkPoolSlotOffered(int slotId)
        {
            Load();
            if (slotId <= 0) return;
            lock (_tableLock) _offeredThisRun.Add(slotId);
        }

        internal static void ResetOfferedPoolSlots()
        {
            lock (_tableLock) _offeredThisRun.Clear();
        }

        private static List<int> CollectUncheckedCandidates()
        {
            Load();
            int[] snapshot;
            List<int> offeredSnapshot;
            lock (_tableLock)
            {
                if (_poolSlotIds.Count == 0) return new List<int>();
                snapshot = _poolSlotIds.ToArray();
                offeredSnapshot = new List<int>(_offeredThisRun);
            }
            var result = new List<int>();
            foreach (int id in snapshot)
            {
                if (!ItemBridge.IsLocationSeen(id) && !offeredSnapshot.Contains(id))
                    result.Add(id);
            }
            if (result.Count == 0)
            {
                foreach (int id in snapshot)
                {
                    if (!ItemBridge.IsLocationSeen(id))
                        result.Add(id);
                }
            }
            return result;
        }

        internal static bool ShouldSpawnAPCheck()
        {
            if (NextUncheckedPoolSlotId() <= 0) return false;
            int count = AP.SaveStore.IncrementDropsSinceLastAPCheck();
            if (count >= 30 || UnityEngine.Random.value < 0.10f)
            {
                AP.SaveStore.ResetDropsSinceLastAPCheck();
                return true;
            }
            return false;
        }

        public static int PoolSlotNumber(int id)
        {
            Load();
            lock (_tableLock)
            {
                int idx = _poolSlotIds.IndexOf(id);
                return idx >= 0 ? idx + 1 : 0;
            }
        }

        public static List<int> UncheckedPoolSlotIds()
        {
            Load();
            List<int> result = CollectUncheckedCandidates();
            for (int i = result.Count - 1; i > 0; i--)
            {
                int j = UnityEngine.Random.Range(0, i + 1);
                int tmp = result[i];
                result[i] = result[j];
                result[j] = tmp;
            }
            return result;
        }

        public static string NextUncheckedShopCheckName()
        {
            Load();
            int count;
            lock (_tableLock) count = _shopCheckCount;
            if (count <= 0) return null;

            int[] order = ShopCheckScanOrder(count);
            if (order == null)
            {
                order = new int[count];
                for (int i = 0; i < count; i++) order[i] = i + 1;
            }
            for (int k = 0; k < order.Length; k++)
            {
                string name = $"Shop Check {order[k]}";
                if (TryGetLocationId(name, out int id) && !ItemBridge.IsLocationSeen(id))
                    return name;
            }
            return null;
        }

        public static List<string> UncheckedShopCheckNames()
        {
            Load();
            int count;
            lock (_tableLock) count = _shopCheckCount;
            var result = new List<string>();
            if (count <= 0) return result;

            int[] order = ShopCheckScanOrder(count);
            if (order == null)
            {
                order = new int[count];
                for (int i = 0; i < count; i++) order[i] = i + 1;
            }
            for (int k = 0; k < order.Length; k++)
            {
                string name = $"Shop Check {order[k]}";
                if (TryGetLocationId(name, out int id) && !ItemBridge.IsLocationSeen(id))
                    result.Add(name);
            }
            return result;
        }

        public static void AddAPItemKeys(List<string> target)
        {
            Load();
            if (target == null || _apItemKeys == null) return;
            foreach (var key in _apItemKeys)
            {
                if (!target.Contains(key)) target.Add(key);
            }
        }
    }
}
