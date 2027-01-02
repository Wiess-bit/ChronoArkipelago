using System;
using System.Collections.Generic;
using System.Text;
using ChronoArkAP.AP;
using ChronoArkAP.Traps;
using GameDataEditor;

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
        private static readonly List<string> _startingInvestigatorFallbacks = new List<string>();
        private const string ShadeSliverKeyName = "Shade Sliver";
        private const string ShadeSliverVictoryName = "Shade Slivers Collected";

        private static volatile bool _goalAchieved;
        private static volatile bool _goalSentThisSession;

        public static void Bind(APConnection connection)
        {
            _connection = connection;
            _goalAchieved = false;
            _goalSentThisSession = false;
            connection.OnItems += HandleReceivedItems;
        }

        public static void EnqueueBossCheck(string locationName) => EnqueueByName(locationName, "boss");

        public static void EnqueueLocationCheck(string locationName) => EnqueueByName(locationName, "location");

        private static void EnqueueByName(string locationName, string kind, bool forceResend = false)
        {
            if (!APTables.TryGetLocationId(locationName, out int id))
            {
                Plugin.Log($"unknown {kind} location, skipping check: {locationName}");
                return;
            }

            bool victory = string.Equals(kind, "victory", StringComparison.Ordinal);
            if (victory) MarkGoalAchieved();

            if (RecordCheck(id))
                Plugin.Log($"check enqueued: {locationName} (id {id}, kind {kind})");
            else if (victory && forceResend)
            {
                // victory ids persist in the saved seen-checks across reconnects, but the server may
                // never have received them (offline kill, seed reset); resend and let the server dedupe
                lock (_lock) _pendingChecks.Enqueue(id);
                Plugin.Log($"victory check resent from saved checks: {locationName} (id {id})");
            }
            else
                Plugin.Log($"check deduped (already seen this identity): {locationName} (id {id})");
        }

        private static void MarkGoalAchieved()
        {
            _goalAchieved = true;
            _goalSentThisSession = false;
        }

        private static void FlushGoalStatus()
        {
            var conn = _connection;
            if (conn == null || !_goalAchieved || _goalSentThisSession || !conn.IsConnected) return;
            _goalSentThisSession = true;
            conn.SendGoalAchieved();
        }

        public static void EnqueueFriendshipCheck(int locationId)
        {
            if (RecordCheck(locationId))
                Plugin.Log($"friendship check enqueued: id {locationId}");
            else
                Plugin.Log($"friendship check deduped (already seen this identity): id {locationId}");
        }

        private static bool RecordCheck(int id)
        {
            bool added;
            lock (_lock)
            {
                added = _seenLocations.Add(id);
                if (added) _pendingChecks.Enqueue(id);
            }
            if (added) SaveStore.AddLucyDolls(1);
            return added;
        }

        private static void HandleReceivedItems(ReceivedItemsMessage msg)
        {
            if (msg?.Items == null)
            {
                Plugin.Log("item bridge: received-items event arrived with no item list");
                return;
            }
            int newly = 0, dupes = 0;
            int watermark = SaveStore.LastProcessedItemIndex;
            // Fresh stream at index 0 against a stale watermark indicates a server generation reset.
            if (msg.Index == 0 && msg.Items.Count > 0 && msg.Items.Count < watermark + 1)
            {
                SaveStore.ResetLastProcessedItemIndex();
                PurgeSeenItemsBelow(msg.Items.Count);
                Plugin.Log($"item bridge: server generation reset; watermark cleared");
                watermark = -1;
            }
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
            Plugin.Log($"item bridge: batch of {msg.Items.Count} -> {newly} new, {dupes} duplicate(s) (watermark {watermark})");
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

        internal static void PurgeSeenItemsBelow(int count)
        {
            lock (_lock)
            {
                for (int i = 0; i < count; i++) _seenItems.Remove(i);
            }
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
                _startingInvestigatorFallbacks.Clear();
                _goalAchieved = false;
                _goalSentThisSession = false;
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

            if (checks != null)
            {
                var conn = _connection;
                bool sent = conn != null && conn.IsConnected && conn.SendLocationChecks(checks);
                if (!sent)
                {
                    lock (_lock) foreach (int id in checks) _pendingChecks.Enqueue(id);
                    Plugin.Log($"pump: {checks.Count} location check(s) not sent (disconnected); re-queued");
                }
            }

            FlushGoalStatus();

            if (items != null)
            {
                var idTexts = new List<string>(items.Count);
                foreach (var entry in items)
                    idTexts.Add($"{entry.Key}/sender {entry.Value}");
                Plugin.Log($"pump: applying {items.Count} received item id(s): {string.Join(", ", idTexts.ToArray())}");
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

        internal static void ArmStartingInvestigatorFallbacks(IEnumerable<string> displayNames)
        {
            lock (_lock)
            {
                _startingInvestigatorFallbacks.Clear();
                if (displayNames != null)
                {
                    foreach (string name in displayNames)
                    {
                        if (string.IsNullOrEmpty(name)) continue;
                        string trimmed = name.Trim();
                        if (trimmed.Length == 0) continue;
                        _startingInvestigatorFallbacks.Add(trimmed);
                    }
                }
            }
            if (_startingInvestigatorFallbacks.Count > 0)
                Plugin.Log($"starting-investigator fallback armed: {_startingInvestigatorFallbacks.Count} entr(ies)");
        }

        private static void EnsureStartingInvestigatorFallback()
        {
            List<string> names;
            lock (_lock)
            {
                if (_startingInvestigatorFallbacks.Count == 0) return;
                names = new List<string>(_startingInvestigatorFallbacks);
                _startingInvestigatorFallbacks.Clear();
            }

            int unlocked = SaveStore.SnapshotApUnlockedCharacters().Count;
            if (unlocked > 0)
            {
                Plugin.Log($"starting-investigator fallback not needed: {unlocked} AP-unlocked character(s) already present");
                return;
            }

            foreach (string display in names)
            {
                string itemName = $"Character Data: {display}";
                if (!APTables.TryCharacterDataGameKey(itemName, out string gameKey))
                {
                    Plugin.Log($"starting-investigator fallback: no game key for '{itemName}'; cannot unlock");
                    continue;
                }

                Plugin.Log($"starting-investigator fallback: 0 AP-unlocked characters, force-unlocking {display} ({gameKey})");
                if (UnlockInvestigator(gameKey)) continue;
                DeferSaveItem(itemName, -1);
            }
        }

        private static string ApplyReceivedItem(int itemId, int sender)
        {
            string suffix = SenderSuffix(sender);

            if (TrapHandler.IsTrapItemId(itemId, out string trapName))
            {
                bool fired = TrapHandler.TryHandleTrap(itemId, trapName);
                Plugin.Log($"trap item received silently: {trapName} ({itemId}) sender {sender} {(fired ? "fired" : "queued")}");
                return null;
            }

            if (FillerHandler.TryHandleFiller(itemId, suffix, out string fillerSummary))
            {
                Plugin.Log($"filler item received: id {itemId} handled");
                return fillerSummary;
            }

            if (!APTables.TryGetItemKey(itemId, out string key))
            {
                Plugin.Log($"received item id {itemId} is not in the chrono_ark tables; dropping");
                return null;
            }

            if (ConsumeOwnSlotEcho(key))
            {
                StartStorage.RegisterPoolItem(key);
                Plugin.Log($"own-slot echo suppressed (item was injected locally): {key}");
                return null;
            }

            if (APTables.TryCharacterDataGameKey(key, out string characterGameKey))
            {
                if (UnlockInvestigator(characterGameKey))
                    return key + suffix;
                DeferSaveItem(key, sender);
                return null;
            }

            if (IsFriendshipItemKey(key))
            {
                if (TryGrantFriendshipGift(key, out string summary))
                {
                    Plugin.Log($"friendship item granted via AP: {summary}{suffix}");
                    return summary + suffix;
                }
                DeferSaveItem(key, sender);
                return null;
            }

            if (APTables.TryGetLabSkillKey(key, out string labSkillKey))
            {
                if (SaveManager.NowData != null)
                {
                    bool fresh = SaveStore.RecordApUnlockedLabSkill(labSkillKey);
                    string verb = fresh ? "lab skill granted via AP" : "lab skill already AP-recorded";
                    Plugin.Log($"{verb}: {key} -> {labSkillKey}{suffix}");
                    return $"{key} (lab skill){suffix}";
                }
                DeferSaveItem(key, sender);
                return null;
            }

            if (string.Equals(key, ShadeSliverKeyName, StringComparison.Ordinal))
                return ApplyShadeSliver(suffix);

            if (FillerHandler.IsFillerName(key))
                return ApplyFillerByName(key, sender);

            StartStorage.RegisterPoolItem(key);
            if (PlayData.TSavedata != null && PartyInventory.InvenM != null && TryGrantInventoryItem(key))
                return $"{key}{suffix} (granted)";
            return $"{key}{suffix} (drawer)";
        }

        private static string ApplyShadeSliver(string suffix)
        {
            int count = SaveStore.AddShadeSliver();
            int required = SaveStore.ShadeSliverRequired;
            int total = SaveStore.ShadeSliverTotal;
            int goal = required > 0 ? required : total;
            ToastOverlay.Show(goal > 0
                ? $"Shade Sliver found! ({count} / {goal})"
                : "Shade Sliver found!", true);
            Plugin.Log($"shade sliver received via AP: count={count}, required={required}, total={total}{suffix}");
            EvaluateShadeSliverVictory();
            return goal > 0
                ? $"{ShadeSliverKeyName} ({count} / {goal}){suffix}"
                : $"{ShadeSliverKeyName}{suffix}";
        }

        private static string ApplyFillerByName(string key, int sender)
        {
            string suffix = SenderSuffix(sender);
            if (FillerHandler.TryHandleFillerByName(key, suffix, out string summary))
                return summary;
            DeferSaveItem(key, sender);
            return null;
        }

        internal static void EvaluateShadeSliverVictory(bool forceResend = false)
        {
            int required = SaveStore.ShadeSliverRequired;
            if (required <= 0 || SaveStore.ShadeSliverCount < required) return;
            Plugin.Log($"shade sliver goal reached ({SaveStore.ShadeSliverCount} / {required}); requesting victory check");
            EnqueueByName(ShadeSliverVictoryName, "victory", forceResend);
        }

        // runs on connect once slot_data and the save are loaded; re-checks the active goal against
        // restored SaveStore counters so offline kills / sliver completions resend on reconnect
        internal static void ReevaluateGoalOnConnect()
        {
            string goal = WorldFlagManager.ApGoalToken;
            if (string.Equals(goal, "1", StringComparison.Ordinal))
                EvaluateShadeSliverVictory(forceResend: true);
            else if (string.Equals(goal, "0", StringComparison.Ordinal))
                EvaluateBossKillVictory(WorldFlagManager.ApTargetBossToken, forceResend: true);
        }

        private static readonly Dictionary<string, string> _bossVictoryNames =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "forgotten_king", "Forgotten King Defeated" },
                { "program_master", "Program Master Defeated" },
                { "azar", "Azar Defeated" },
            };

        internal static void NoteTargetBossKill(string queueKey)
        {
            try
            {
                if (string.IsNullOrEmpty(queueKey)) return;
                string token = WorldFlagManager.BossTokenForQueueKey(queueKey);
                if (string.IsNullOrEmpty(token)) return;
                if (!string.Equals(token, WorldFlagManager.ApTargetBossToken, StringComparison.Ordinal)) return;

                int count = SaveStore.NoteBossKill(token);
                int required = SaveStore.BossKillsRequired;
                string label = WorldFlagManager.BossDisplayNameForToken(token);
                Plugin.Log($"target boss kill recorded: {token} ({count} / {required})");
                ToastOverlay.Show($"{label} defeated! ({count} / {required})", true);
                EvaluateBossKillVictory(token);
            }
            catch (Exception ex)
            {
                Plugin.Log($"NoteTargetBossKill failed: {ex.Message}");
            }
        }

        internal static void EvaluateBossKillVictory(string token, bool forceResend = false)
        {
            try
            {
                if (string.IsNullOrEmpty(token)) return;
                if (!string.Equals(WorldFlagManager.ApGoalToken, "0", StringComparison.Ordinal)) return;
                if (!_bossVictoryNames.TryGetValue(token, out string victoryName)) return;
                int required = SaveStore.BossKillsRequired;
                int count = SaveStore.GetBossKillCount(token);
                if (count < required) return;
                Plugin.Log($"boss kill goal reached ({count} / {required}); requesting victory check");
                EnqueueByName(victoryName, "victory", forceResend);
            }
            catch (Exception ex)
            {
                Plugin.Log($"EvaluateBossKillVictory failed: {ex.Message}");
            }
        }

        private static string SenderSuffix(int sender)
        {
            if (sender < 0) return " [from slot ?]";
            string name = APConnection.GetSlotName(sender);
            return string.IsNullOrEmpty(name) ? $" [from slot {sender}]" : $" [from {name}]";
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
                Plugin.Log($"pool item granted to party inventory via AP: {key}");
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log($"failed to grant pool item {key} to inventory: {ex.Message}");
                return false;
            }
        }

        internal static void DeferInventoryItem(string key, int sender)
        {
            lock (_lock)
            {
                _deferredInventoryItems.Add(new KeyValuePair<string, int>(key, sender));
            }
            Plugin.Log($"pool item deferred (no party inventory yet): {key}");
        }

        private static void DeferSaveItem(string key, int sender)
        {
            lock (_lock)
            {
                _deferredSaveItems.Add(new KeyValuePair<string, int>(key, sender));
            }
            Plugin.Log($"save-scoped item deferred (no save data yet): {key}");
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
                    if (FillerHandler.TryHandleFillerByName(key, SenderSuffix(entry.Value), out string fillerSummary))
                    {
                        Plugin.Log($"deferred filler granted via AP: {key}");
                        label = fillerSummary;
                    }
                    else if (APTables.TryCharacterDataGameKey(key, out string characterGameKey))
                        label = UnlockInvestigator(characterGameKey) ? key + SenderSuffix(entry.Value) : null;
                    else if (APTables.TryGetLabSkillKey(key, out string labSkillKey))
                    {
                        SaveStore.RecordApUnlockedLabSkill(labSkillKey);
                        Plugin.Log($"deferred lab skill granted via AP: {key} -> {labSkillKey}");
                        label = $"{key} (lab skill){SenderSuffix(entry.Value)}";
                    }
                    else if (TryGrantFriendshipGift(key, out string summary))
                    {
                        Plugin.Log($"deferred friendship item granted via AP: {summary}");
                        label = summary + SenderSuffix(entry.Value);
                    }
                    else
                        label = null;

                    if (label != null) granted.Add(label);
                }
                if (granted.Count > 0) AnnounceReceivedItems(granted);
            }
        }

        internal static bool IsFriendshipItemKey(string key)
        {
            try
            {
                if (!GDEDataManager.Get(key, out Dictionary<string, object> data) || data == null) return false;
                if (!data.TryGetValue("_gdeSchema", out object v)) return false;
                return string.Equals(Convert.ToString(v), GDESchemaKeys.Item_Friendship, StringComparison.Ordinal);
            }
            catch (Exception ex)
            {
                Plugin.Log($"schema lookup failed for {key}: {ex.Message}");
                return false;
            }
        }

        internal static bool TryGrantFriendshipGift(string giftKey, out string summary)
        {
            summary = null;
            if (string.IsNullOrEmpty(giftKey) || SaveManager.NowData == null) return false;

            try
            {
                var allKeys = new List<string>();
                GDEDataManager.GetAllDataKeysBySchema("Character", out allKeys);
                var tier1 = new List<string>();
                var tier2 = new List<string>();
                var tier3Unlocked = new List<string>();
                var tier3Any = new List<string>();
                if (allKeys != null)
                {
                    allKeys.Sort(StringComparer.Ordinal);
                    foreach (string key in allKeys)
                    {
                        if (string.IsNullOrEmpty(key)) continue;
                        if (string.Equals(key, "Phoenix", StringComparison.Ordinal)) continue;
                        var sc = SaveManager.NowData.statistics.GetCharData(key);
                        int lv = sc?.FriendshipLV ?? 0;
                        bool unlocked = SaveManager.NowData.unlockList.UnlockCharacter != null
                            && SaveManager.NowData.unlockList.UnlockCharacter.Contains(key);
                        if (lv < 3)
                        {
                            if (unlocked) tier3Unlocked.Add(key);
                            tier3Any.Add(key);
                        }
                        if (GoodGiftContains(key, giftKey))
                        {
                            if (unlocked && lv < 3) tier1.Add(key);
                            if (lv < 3) tier2.Add(key);
                        }
                    }
                }

                List<string> pool = tier1.Count > 0 ? tier1
                    : (tier2.Count > 0 ? tier2
                    : (tier3Unlocked.Count > 0 ? tier3Unlocked : tier3Any));
                if (pool.Count == 0)
                {
                    Plugin.Log($"friendship gift has no eligible recipient (all at max?): {giftKey}");
                    return false;
                }

                int grantIndex = SaveStore.BumpFriendshipGiftsGranted();
                string seed = APConnection.Current?.Seed ?? "";
                string slot = APConnection.Current?.AuthenticatedSlotName ?? "";
                string seedText = $"{seed}_{slot}_{giftKey}_{grantIndex}";
                var rnd = new Random(Fnv1a(seedText));
                string chosen = pool[rnd.Next(pool.Count)];
                var scChosen = SaveManager.NowData.statistics.GetCharData(chosen);
                if (scChosen == null)
                {
                    Plugin.Log($"friendship gift failed: GetCharData returned null for {chosen}");
                    return false;
                }

                bool good = GoodGiftContains(chosen, giftKey);
                if (good)
                {
                    scChosen.FriendshipAmount = 0;
                    scChosen.FriendshipLV = Math.Min(3, scChosen.FriendshipLV + 1);
                }
                else
                {
                    scChosen.FriendshipAmount++;
                    int[] upgrade = PlayData.FriendShipUpgradeNum;
                    if (upgrade != null && scChosen.FriendshipLV >= 0 && scChosen.FriendshipLV < upgrade.Length
                        && scChosen.FriendshipAmount >= upgrade[scChosen.FriendshipLV])
                    {
                        scChosen.FriendshipAmount = 0;
                        scChosen.FriendshipLV = Math.Min(3, scChosen.FriendshipLV + 1);
                    }
                }

                if (scChosen.GetGiftItems == null) scChosen.GetGiftItems = new List<string>();
                if (!scChosen.GetGiftItems.Contains(giftKey)) scChosen.GetGiftItems.Add(giftKey);

                if (string.Equals(chosen, "TW_Blue", StringComparison.Ordinal)
                    || string.Equals(chosen, "TW_Red", StringComparison.Ordinal))
                {
                    string other = string.Equals(chosen, "TW_Blue", StringComparison.Ordinal) ? "TW_Red" : "TW_Blue";
                    var otherSc = SaveManager.NowData.statistics.GetCharData(other);
                    if (otherSc != null)
                    {
                        otherSc.FriendshipLV = scChosen.FriendshipLV;
                        otherSc.FriendshipAmount = scChosen.FriendshipAmount;
                        if (otherSc.GetGiftItems == null) otherSc.GetGiftItems = new List<string>();
                        if (!otherSc.GetGiftItems.Contains(giftKey)) otherSc.GetGiftItems.Add(giftKey);
                    }
                }

                SaveDebounced();

                summary = $"{giftKey} -> {CharacterLock.DisplayName(chosen)} (Friendship Lv.{scChosen.FriendshipLV})";
                Plugin.Log($"friendship gift applied: {summary} (grant #{grantIndex}, pool {pool.Count}{(good ? ", good gift" : ", neutral")})");
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log($"failed to grant friendship gift {giftKey}: {ex}");
                return false;
            }
        }

        private static bool GoodGiftContains(string charKey, string giftKey)
        {
            try
            {
                var character = new GDECharacterData(charKey);
                var good = character.GoodGift;
                if (good == null) return false;
                foreach (var entry in good)
                {
                    if (entry != null && string.Equals(entry.Key, giftKey, StringComparison.Ordinal))
                        return true;
                }
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Log($"GoodGift lookup failed for {charKey}: {ex.Message}");
                return false;
            }
        }

        private static int Fnv1a(string text)
        {
            uint hash = 2166136261;
            if (!string.IsNullOrEmpty(text))
            {
                foreach (char c in text)
                {
                    hash ^= (uint)c;
                    hash *= 16777619;
                }
            }
            return (int)(hash & 0x7FFFFFFF);
        }

        private static void AnnounceReceivedItems(List<string> names)
        {
            if (names == null || names.Count == 0) return;

            const int maxNames = 6;
            var sb = new StringBuilder();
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

        internal static bool UnlockInvestigator(string key)
        {
            if (SaveManager.NowData == null || string.IsNullOrEmpty(key)) return false;

            try
            {
                string[] parts = key.IndexOf(',') >= 0 ? key.Split(',') : new[] { key };
                var list = SaveManager.NowData.unlockList.UnlockCharacter;
                bool anyAdded = false;
                foreach (string part in parts)
                {
                    if (string.IsNullOrEmpty(part)) continue;
                    if (list != null && !list.Contains(part))
                    {
                        list.Add(part);
                        anyAdded = true;
                        Plugin.Log($"investigator unlocked via AP: {part}");
                    }
                    else
                    {
                        Plugin.Log($"investigator already unlocked: {part}");
                    }
                    SaveStore.RecordApUnlockedCharacter(part);
                }
                if (anyAdded) SaveDebounced();
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log($"failed to unlock investigator {key}: {ex.Message}");
                return false;
            }
        }

        private static int _lastSaveTickCount = -1000;

        private static void SaveDebounced()
        {
            int now = Environment.TickCount;
            if (now - _lastSaveTickCount < 500) return;
            _lastSaveTickCount = now;
            try
            {
                SaveManager.savemanager?.Save();
            }
            catch (Exception)
            {
            }
        }
    }
}
