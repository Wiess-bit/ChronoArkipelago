using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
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

        private static List<int> _poolSlotIds = new List<int>();

        private static volatile int _checkOrderSeed;

        private static int[] _shopCheckOrder;
        private static int _shopCheckOrderSeed;
        private static int _shopCheckOrderCount;

        private static HashSet<string> _labSkillKeys = new HashSet<string>(StringComparer.Ordinal);

        private static HashSet<string> _labSkillPublicKeys = new HashSet<string>(StringComparer.Ordinal);

        private static Dictionary<string, string> _labSkillNameToKey;

        private static volatile bool _shopChecksEnabled;
        internal static bool ShopChecksEnabled { get { return _shopChecksEnabled; } }
        internal static void SetShopChecksEnabled(bool enabled)
        {
            _shopChecksEnabled = enabled;
        }

        private static volatile int _shopCheckCount;
        internal static int ShopCheckCount { get { return _shopCheckCount; } }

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
                Plugin.Log("ap_tables.json resource not found -- ID mapping disabled");
                return;
            }

            try
            {
                var root = JObject.Parse(json);

                var loc = root["locations"] as JObject;
                if (loc != null)
                {
                    foreach (var prop in loc.Properties())
                        _locationIdByName[prop.Name] = prop.Value.Value<int>();
                }

                var shops = root["shops"] as JObject;
                if (shops != null)
                {
                    int shopIndex = 1;
                    lock (_tableLock)
                    {
                        foreach (var prop in shops.Properties())
                        {
                            _locationIdByName["Shop Check " + shopIndex] = prop.Value.Value<int>();
                            shopIndex++;
                        }
                    }
                    _shopCheckCount = shopIndex - 1;
                }

                var items = root["items"] as JObject;
                if (items != null)
                {
                    foreach (var prop in items.Properties())
                        _itemKeyById[int.Parse(prop.Name)] = prop.Value.Value<string>();
                    foreach (var key in _itemKeyById.Values)
                        if (!NonRandomizedKeys.Contains(key)) _apItemKeys.Add(key);
                }

                var cd = root["character_data"] as JObject;
                if (cd != null)
                {
                    foreach (var prop in cd.Properties())
                        _characterData[prop.Name] = prop.Value.Value<string>();
                }

                if (_labSkillNameToKey == null)
                    _labSkillNameToKey = new Dictionary<string, string>(StringComparer.Ordinal);
                var ls = root["lab_skills"] as JObject;
                if (ls != null)
                {
                    foreach (var prop in ls.Properties())
                        _labSkillNameToKey[prop.Name] = prop.Value.Value<string>();
                }

                Plugin.Log(string.Format("ap tables loaded: {0} locations, {1} items, {2} investigators",
                    _locationIdByName.Count, _itemKeyById.Count, _characterData.Count));
            }
            catch (Exception ex)
            {
                Plugin.Log("failed to parse ap tables: " + ex.Message);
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
                    if (!ids.Contains(kv.Value)) ids.Add(kv.Value);
            }
        }

        public static int KnownLocationCount()
        {
            Load();
            lock (_tableLock)
            {
                return _locationIdByName != null ? _locationIdByName.Count : 0;
            }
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

        internal static void SetCheckShuffleSeed(string seed, string slotName)
        {
            int newSeed = 0;
            if (!string.IsNullOrEmpty(seed))
                newSeed = Fnv1a(seed + "_" + (slotName ?? ""));
            lock (_tableLock)
            {
                _checkOrderSeed = newSeed;
                _shopCheckOrder = null;       
                _shopCheckOrderSeed = 0;
            }
            Plugin.Log(newSeed != 0
                ? "check-order shuffle seed: " + newSeed.ToString("X8") + " (seed+" + (slotName ?? "?") + ")"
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
                    for (int i = 1; i <= count; i++)
                        list.Add(i);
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
                        _locationIdByName["Item Reward " + (i + 1)] = _poolSlotIds[i];
                }
                Plugin.Log("item pool slots registered: " + _poolSlotIds.Count +
                          (_checkOrderSeed != 0
                              ? " (shuffled, seed " + _checkOrderSeed.ToString("X8") + ")"
                              : " (sequential -- no shuffle seed)"));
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
                    foreach (var k in keys)
                        if (!string.IsNullOrEmpty(k)) _labSkillKeys.Add(k);
                if (publicKeys != null)
                    foreach (var k in publicKeys)
                        if (!string.IsNullOrEmpty(k)) _labSkillPublicKeys.Add(k);
                Plugin.Log("lab skill keys registered: " + _labSkillKeys.Count +
                          " (" + _labSkillPublicKeys.Count + " public)");
            }
        }

        public static bool IsLabSkillPublicKey(string key)
        {
            Load();
            if (key == null) return false;
            lock (_tableLock)
            {
                return _labSkillPublicKeys.Contains(key);
            }
        }

        public static bool IsLabSkillKey(string key)
        {
            Load();
            if (key == null) return false;
            lock (_tableLock)
            {
                return _labSkillKeys.Contains(key);
            }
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
            int[] snapshot;
            lock (_tableLock)
            {
                if (_poolSlotIds.Count == 0) return 0;
                snapshot = _poolSlotIds.ToArray();
            }
            foreach (int id in snapshot)
                if (!ItemBridge.IsLocationSeen(id))
                    return id;
            return 0;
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
            int[] snapshot;
            lock (_tableLock)
            {
                if (_poolSlotIds.Count == 0) return new List<int>();
                snapshot = _poolSlotIds.ToArray();
            }
            var result = new List<int>();
            foreach (int id in snapshot)
                if (!ItemBridge.IsLocationSeen(id))
                    result.Add(id);
            return result;
        }

        public static string NextUncheckedShopCheckName()
        {
            Load();
            int count;
            lock (_tableLock)
            {
                count = _shopCheckCount;
            }
            if (count <= 0) return null;
            int[] order = ShopCheckScanOrder(count);
            if (order == null)
            {
                order = new int[count];
                for (int i = 0; i < count; i++)
                    order[i] = i + 1;
            }
            for (int k = 0; k < order.Length; k++)
            {
                string name = "Shop Check " + order[k];
                int id;
                if (!TryGetLocationId(name, out id)) continue;
                if (!ItemBridge.IsLocationSeen(id)) return name;
            }
            return null;
        }

        public static List<string> UncheckedShopCheckNames()
        {
            Load();
            int count;
            lock (_tableLock)
            {
                count = _shopCheckCount;
            }
            var result = new List<string>();
            if (count <= 0) return result;
            int[] order = ShopCheckScanOrder(count);
            if (order == null)
            {
                order = new int[count];
                for (int i = 0; i < count; i++)
                    order[i] = i + 1;
            }
            for (int k = 0; k < order.Length; k++)
            {
                string name = "Shop Check " + order[k];
                int id;
                if (!TryGetLocationId(name, out id)) continue;
                if (!ItemBridge.IsLocationSeen(id)) result.Add(name);
            }
            return result;
        }

        public static void AddAPItemKeys(List<string> target)
        {
            Load();
            if (target == null || _apItemKeys == null) return;
            foreach (var key in _apItemKeys)
                if (!target.Contains(key)) target.Add(key);
        }
    }
}
