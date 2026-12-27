using System;
using System.Collections.Generic;
using ChronoArkAP.AP;

namespace ChronoArkAP.Bridge
{
    internal static class ItemBridge
    {
        private static APConnection _connection;
        private static readonly Queue<int> _pendingChecks = new Queue<int>();
        private static readonly HashSet<int> _seenLocations = new HashSet<int>();
        private static readonly Queue<KeyValuePair<int, int>> _pendingItems = new Queue<KeyValuePair<int, int>>();
        private static readonly HashSet<int> _seenItems = new HashSet<int>();
        private static readonly List<KeyValuePair<string, int>> _deferredInventoryItems = new List<KeyValuePair<string, int>>();
        private static readonly List<KeyValuePair<string, int>> _deferredSaveItems = new List<KeyValuePair<string, int>>();
        private static readonly object _lock = new object();
        private static readonly HashSet<string> _suppressOwnSlotEcho = new HashSet<string>(StringComparer.Ordinal);
        private static string _startingInvestigatorFallback;

        public static void Bind(APConnection connection)
        {
            _connection = connection;
            connection.OnItems += HandleReceivedItems;
        }

        public static void EnqueueBossCheck(string locationName)
        {
            EnqueueByName(locationName, "boss");
        }

        public static void EnqueueLocationCheck(string locationName)
        {
            EnqueueByName(locationName, "location");
        }

        private static void EnqueueByName(string locationName, string kind)
        {
            int id;
            if (!APTables.TryGetLocationId(locationName, out id))
            {
                Plugin.Log("unknown " + kind + " location, skipping check: " + locationName);
                return;
            }

            bool added;
            lock (_lock)
            {
                added = _seenLocations.Add(id);
                if (added) _pendingChecks.Enqueue(id);
            }
            if (added)
            {
                Plugin.Log(string.Format("check enqueued: {0} (id {1}, kind {2})", locationName, id, kind));
                SaveStore.MarkDirty();
            }
            else
            {
                Plugin.Log("check deduped (already seen this identity): " + locationName + " (id " + id + ")");
            }
        }

        public static void EnqueueFriendshipCheck(int locationId)
        {
            bool added;
            lock (_lock)
            {
                added = _seenLocations.Add(locationId);
                if (added) _pendingChecks.Enqueue(locationId);
            }
            if (added)
            {
                Plugin.Log("friendship check enqueued: id " + locationId);
                SaveStore.MarkDirty();
            }
            else
            {
                Plugin.Log("friendship check deduped (already seen this identity): id " + locationId);
            }
        }

        private static void HandleReceivedItems(ReceivedItemsMessage msg)
        {
            if (msg == null || msg.Items == null)
            {
                Plugin.Log("item bridge: received-items event arrived with no item list");
                return;
            }
            int newly = 0, dupes = 0;
            int watermark = SaveStore.LastProcessedItemIndex;
            int maxStreamIndex = -1;
            lock (_lock)
            {
                for (int i = 0; i < msg.Items.Count; i++)
                {
                    int id = msg.Items[i];
                    int streamIndex = msg.Index + i;
                    if (streamIndex <= watermark) { dupes++; continue; }
                    if (_seenItems.Add(streamIndex))
                    {
                        int sender = (msg.Senders != null && i < msg.Senders.Count) ? msg.Senders[i] : -1;
                        _pendingItems.Enqueue(new KeyValuePair<int, int>(id, sender));
                        newly++;
                        if (streamIndex > maxStreamIndex) maxStreamIndex = streamIndex;
                    }
                    else dupes++;
                }
            }
            if (maxStreamIndex > watermark) SaveStore.AdvanceLastProcessedItemIndex(maxStreamIndex);
            Plugin.Log(string.Format("item bridge: batch of {0} -> {1} new, {2} duplicate(s) (watermark {3})",
                msg.Items.Count, newly, dupes, watermark));
            if (newly > 0) SaveStore.MarkDirty();
        }

        internal static void SeenLocations(IEnumerable<int> ids)
        {
            if (ids == null) return;
            lock (_lock)
                foreach (int id in ids) _seenLocations.Add(id);
        }

        internal static void SeenItems(IEnumerable<int> ids)
        {
            if (ids == null) return;
            lock (_lock)
                foreach (int id in ids) _seenItems.Add(id);
        }

        internal static List<int> SnapshotSeenLocations()
        {
            lock (_lock) return new List<int>(_seenLocations);
        }

        internal static bool IsLocationSeen(int id)
        {
            lock (_lock) return _seenLocations.Contains(id);
        }

        internal static List<int> SnapshotSeenItems()
        {
            lock (_lock) return new List<int>(_seenItems);
        }

        internal static void ResetSeen()
        {
            lock (_lock)
            {
                _seenLocations.Clear();
                _seenItems.Clear();
                _pendingChecks.Clear();
                _pendingItems.Clear();
                _deferredInventoryItems.Clear();
                _deferredSaveItems.Clear();
                _suppressOwnSlotEcho.Clear();
                _startingInvestigatorFallback = null;
            }
        }

        internal static void SuppressOwnSlotEcho(string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            lock (_lock) _suppressOwnSlotEcho.Add(key);
        }

        internal static bool ConsumeOwnSlotEcho(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            lock (_lock) return _suppressOwnSlotEcho.Remove(key);
        }

        public static void Pump()
        {
            List<int> checks = null;
            List<KeyValuePair<int, int>> items = null;

            lock (_lock)
            {
                if (_pendingChecks.Count > 0)
                {
                    checks = new List<int>(_pendingChecks);
                    _pendingChecks.Clear();
                }
                if (_pendingItems.Count > 0)
                {
                    items = new List<KeyValuePair<int, int>>(_pendingItems);
                    _pendingItems.Clear();
                }
            }

            if (checks != null && _connection != null)
                _connection.SendLocationChecks(checks);

            if (items != null)
            {
                var idTexts = new List<string>(items.Count);
                foreach (var entry in items)
                    idTexts.Add(entry.Key + "/sender " + entry.Value);
                Plugin.Log("pump: applying " + items.Count + " received item id(s): " +
                          string.Join(", ", idTexts.ToArray()));
                var names = new List<string>(items.Count);
                foreach (var entry in items)
                {
                    string label = ApplyReceivedItem(entry.Key, entry.Value);
                    if (label != null) names.Add(label);
                }
                if (names.Count > 0) AnnounceReceivedItems(names);
            }

            FlushDeferredItems();
            EnsureStartingInvestigatorFallback();
        }

        internal static void ArmStartingInvestigatorFallback(string displayName)
        {
            lock (_lock) _startingInvestigatorFallback = string.IsNullOrEmpty(displayName) ? null : displayName.Trim();
            if (_startingInvestigatorFallback != null)
                Plugin.Log("starting-investigator fallback armed: '" + _startingInvestigatorFallback + "'");
        }

        private static void EnsureStartingInvestigatorFallback()
        {
            string display;
            lock (_lock)
            {
                display = _startingInvestigatorFallback;
                _startingInvestigatorFallback = null;
            }
            if (string.IsNullOrEmpty(display)) return;

            int unlocked = SaveStore.SnapshotApUnlockedCharacters().Count;
            if (unlocked > 0)
            {
                Plugin.Log("starting-investigator fallback not needed: " + unlocked + " AP-unlocked character(s) already present");
                return;
            }

            string itemName = "Character Data: " + display;
            string gameKey;
            if (!APTables.TryCharacterDataGameKey(itemName, out gameKey))
            {
                Plugin.Log("starting-investigator fallback: no game key for '" + itemName + "'; cannot unlock");
                return;
            }

            Plugin.Log("starting-investigator fallback: 0 AP-unlocked characters, force-unlocking " + display + " (" + gameKey + ")");
            if (UnlockInvestigator(gameKey)) return;
            DeferSaveItem(itemName, -1);
        }

        private static string ApplyReceivedItem(int itemId, int sender)
        {
            string suffix = SenderSuffix(sender);
            string key;
            if (!APTables.TryGetItemKey(itemId, out key))
            {
                Plugin.Log("received item id " + itemId + " is not in the chrono_ark tables; dropping");
                return null;
            }

            if (ConsumeOwnSlotEcho(key))
            {
                StartStorage.RegisterPoolItem(key);
                Plugin.Log("own-slot echo suppressed (item was injected locally): " + key);
                return null;
            }

            string characterGameKey;
            if (APTables.TryCharacterDataGameKey(key, out characterGameKey))
            {
                if (UnlockInvestigator(characterGameKey))
                    return key + suffix;
                DeferSaveItem(key, sender);
                return null;
            }

            if (IsFriendshipItemKey(key))
            {
                if (SaveManager.NowData != null)
                {
                    try
                    {
                        SaveManager.FriendShipItemAdd(key, 1);
                        Plugin.Log("friendship item granted via AP: " + key + suffix);
                        return key + " (friendship)" + suffix;
                    }
                    catch (Exception ex)
                    {
                        Plugin.Log("failed to grant friendship item " + key + ": " + ex.Message);
                        return key + " (friendship, FAILED)";
                    }
                }
                DeferSaveItem(key, sender);
                return null;
            }

            string labSkillKey;
            if (APTables.TryGetLabSkillKey(key, out labSkillKey))
            {
                if (SaveManager.NowData != null)
                {
                    bool fresh = SaveStore.RecordApUnlockedLabSkill(labSkillKey);
                    Plugin.Log((fresh ? "lab skill granted via AP" : "lab skill already AP-recorded")
                        + ": " + key + " -> " + labSkillKey + suffix);
                    return key + " (lab skill)" + suffix;
                }
                DeferSaveItem(key, sender);
                return null;
            }

            StartStorage.RegisterPoolItem(key);
            return key + suffix + " (drawer)";
        }

        private static string SenderSuffix(int sender)
        {
            if (sender < 0) return " [from slot ?]";
            string name = APConnection.GetSlotName(sender);
            return string.IsNullOrEmpty(name) ? " [from slot " + sender + "]" : " [from " + name + "]";
        }

        internal static bool TryGrantInventoryItem(string key)
        {
            try
            {
                var inven = PartyInventory.InvenM;
                if (inven == null) return false;
                ReplacementPatches.InOwnGrant = true;
                try { inven.AddNewItem(key); }
                finally { ReplacementPatches.InOwnGrant = false; }
                Plugin.Log("pool item granted to party inventory via AP: " + key);
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log("failed to grant pool item " + key + " to inventory: " + ex.Message);
                return false;
            }
        }

        internal static void DeferInventoryItem(string key, int sender)
        {
            lock (_lock)
            {
                _deferredInventoryItems.Add(new KeyValuePair<string, int>(key, sender));
            }
            Plugin.Log("pool item deferred (no party inventory yet): " + key);
        }

        private static void DeferSaveItem(string key, int sender)
        {
            lock (_lock)
            {
                _deferredSaveItems.Add(new KeyValuePair<string, int>(key, sender));
            }
            Plugin.Log("save-scoped item deferred (no save data yet): " + key);
        }

        private static void FlushDeferredItems()
        {
            List<KeyValuePair<string, int>> inventoryBatch = null;
            List<KeyValuePair<string, int>> saveBatch = null;

            lock (_lock)
            {
                if (_deferredInventoryItems.Count > 0 && PartyInventory.InvenM != null)
                {
                    inventoryBatch = new List<KeyValuePair<string, int>>(_deferredInventoryItems);
                    _deferredInventoryItems.Clear();
                }
                if (_deferredSaveItems.Count > 0 && SaveManager.NowData != null)
                {
                    saveBatch = new List<KeyValuePair<string, int>>(_deferredSaveItems);
                    _deferredSaveItems.Clear();
                }
            }

            if (inventoryBatch != null)
            {
                var granted = new List<string>(inventoryBatch.Count);
                foreach (var entry in inventoryBatch)
                {
                    if (TryGrantInventoryItem(entry.Key))
                        granted.Add(entry.Key + SenderSuffix(entry.Value));
                    else
                        DeferInventoryItem(entry.Key, entry.Value);
                }
                if (granted.Count > 0) AnnounceReceivedItems(granted);
            }

            if (saveBatch != null)
            {
                var granted = new List<string>(saveBatch.Count);
                foreach (var entry in saveBatch)
                {
                    string key = entry.Key;
                    string label;
                    string characterGameKey;
                    string labSkillKey;
                    if (APTables.TryCharacterDataGameKey(key, out characterGameKey))
                        label = UnlockInvestigator(characterGameKey) ? key + SenderSuffix(entry.Value) : null;
                    else if (APTables.TryGetLabSkillKey(key, out labSkillKey))
                    {
                        SaveStore.RecordApUnlockedLabSkill(labSkillKey);
                        Plugin.Log("deferred lab skill granted via AP: " + key + " -> " + labSkillKey);
                        label = key + " (lab skill)" + SenderSuffix(entry.Value);
                    }
                    else if (SaveManager.NowData != null)
                    {
                        try
                        {
                            SaveManager.FriendShipItemAdd(key, 1);
                            Plugin.Log("deferred friendship item granted via AP: " + key);
                            label = key + " (friendship)" + SenderSuffix(entry.Value);
                        }
                        catch (Exception ex)
                        {
                            Plugin.Log("failed to grant deferred friendship item " + key + ": " + ex.Message);
                            label = null;
                        }
                    }
                    else label = null;
                    if (label != null) granted.Add(label);
                }
                if (granted.Count > 0) AnnounceReceivedItems(granted);
            }
        }

        private static bool IsFriendshipItemKey(string key)
        {
            try
            {
                Dictionary<string, object> data;
                if (!GameDataEditor.GDEDataManager.Get(key, out data) || data == null) return false;
                object v;
                if (!data.TryGetValue("_gdeSchema", out v)) return false;
                return string.Equals(Convert.ToString(v), GameDataEditor.GDESchemaKeys.Item_Friendship, StringComparison.Ordinal);
            }
            catch (Exception ex)
            {
                Plugin.Log("schema lookup failed for " + key + ": " + ex.Message);
                return false;
            }
        }

        private static void AnnounceReceivedItems(List<string> names)
        {
            if (names == null || names.Count == 0) return;

            const int maxNames = 6;
            var sb = new System.Text.StringBuilder();
            sb.Append("Archipelago sent ").Append(names.Count)
              .Append(names.Count == 1 ? " item to " : " items to ")
              .Append(_connection != null ? _connection.AuthenticatedSlotName : "you").Append(": ");
            for (int i = 0; i < names.Count && i < maxNames; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(names[i]);
            }
            if (names.Count > maxNames)
                sb.Append(" (+").Append(names.Count - maxNames).Append(" more)");

            ToastOverlay.Show(sb.ToString(), true);
        }

        private static bool UnlockInvestigator(string key)
        {
            if (SaveManager.NowData == null) return false;

            try
            {
                var list = SaveManager.NowData.unlockList.UnlockCharacter;
                if (list != null && !list.Contains(key))
                {
                    list.Add(key);
                    if (SaveManager.savemanager != null) SaveManager.savemanager.Save();
                    Plugin.Log("investigator unlocked via AP: " + key);
                }
                else
                {
                    Plugin.Log("investigator already unlocked: " + key);
                }
                SaveStore.RecordApUnlockedCharacter(key);
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log("failed to unlock investigator " + key + ": " + ex.Message);
                return false;
            }
        }
    }
}
