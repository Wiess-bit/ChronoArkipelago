using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
using ChronoArkAP.Bridge;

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
        private static int _lastProcessedItemIndex = -1;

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

        internal static bool IsLocationChecked(long locationId)
        {
            return ItemBridge.IsLocationSeen((int)locationId);
        }

        internal static int BumpMultiWorldSent()
        {
            int now;
            lock (_lock)
            {
                _multiWorldSent++;
                now = _multiWorldSent;
                if (_activePath != null) _dirty = true;
            }
            return now;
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
                    ? seedKey + "__" + serverKey + "__" + slotKey
                    : serverKey + "__" + slotKey;
                string path = Path.Combine(SaveDataDir, identityKey + ".json");

                lock (_lock)
                {
                    if (_activePath != null && !string.Equals(_activePath, path, StringComparison.Ordinal))
                    {
                        FlushLocked();
                        ItemBridge.ResetSeen();
                        StartStorage.ResetPool();
                        _apUnlockedCharacters.Clear();
                        _apUnlockedLabSkills.Clear();
                        Plugin.Log("save identity switched -> " + Path.GetFileName(path));
                    }
                    _activePath = path;
                    _identityKey = identityKey;
                    _dirty = false;
                }

                SaveRoute.SyncIdentity();
                QuarantineOtherIdentities(path);

                int checks = 0, items = 0;
                LoadFromDisk(path, out checks, out items);

                CharacterLock.StripNonApFromSavePool();
                GameHooks.StripNonApLabSkillsFromNowData();
                GameHooks.SeedMirrorSkinUnlock();

                Plugin.Log(string.Format("save system: server={0} slot={1} file={2} (loaded {3} checks, {4} items)",
                    serverKey, slotKey, path, checks, items));
            }
            catch (Exception ex)
            {
                Plugin.Log("save system: OnConnected failed (progress will not persist): " + ex.Message);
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
                if (_activePath == null || !_dirty) return;
                long now = DateTime.UtcNow.Ticks;
                if (now - _lastFlushTicks < (long)(FlushIntervalSeconds * TimeSpan.TicksPerSecond)) return;
                FlushLocked();
            }
        }

        internal static void Flush()
        {
            lock (_lock) FlushLocked();
        }

        private static string HiddenDir
        {
            get { return Path.Combine(SaveDataDir, "_hidden"); }
        }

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
                Plugin.Log("save system: quarantine failed (old saves stay visible): " + ex.Message);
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
                if (restored > 0) Plugin.Log("save system: restored " + restored + " hidden save(s)");
                if (Directory.GetFiles(HiddenDir).Length == 0 &&
                    Directory.GetDirectories(HiddenDir).Length == 0)
                    Directory.Delete(HiddenDir);
            }
            catch (Exception ex)
            {
                Plugin.Log("save system: restore failed (old saves stay hidden): " + ex.Message);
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
                string candidate = Path.Combine(dir, name + "_restored" + (i == 1 ? "" : i.ToString(CultureInfo.InvariantCulture)) + ext);
                if (!File.Exists(candidate)) return candidate;
            }
            return path; 
        }

        private static string SaveDataDir
        {
            get
            {
                return Path.Combine(Application.persistentDataPath, "Mod", "ChronoArkAP", "SaveData");
            }
        }

        private static void FlushLocked()
        {
            string path = _activePath;
            if (path == null || !_dirty) return;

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

                var root = new JObject
                {
                    ["saved_utc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                    ["checked_locations"] = new JArray(locs.ToArray()),
                    ["received_items"] = new JArray(items.ToArray()),
                    ["storage_items"] = new JArray(storage.ToArray()),
                    ["run_picks"] = new JArray(runPicks.ToArray()),
                    ["unlocked_characters"] = new JArray(chars.ToArray()),
                    ["unlocked_lab_skills"] = new JArray(labSkills.ToArray()),
                    ["multiworld_items_sent"] = _multiWorldSent,
                    ["last_processed_item_index"] = _lastProcessedItemIndex,
                };

                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, root.ToString(Newtonsoft.Json.Formatting.None));
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);

                _dirty = false;
                _lastFlushTicks = DateTime.UtcNow.Ticks;
                Plugin.Log(string.Format("save written: {0} ({1} checks, {2} items)",
                    Path.GetFileName(path), locs.Count, items.Count));
            }
            catch (Exception ex)
            {
                Plugin.Log("save system: flush failed: " + ex.Message);
            }
        }

        private static void LoadFromDisk(string path, out int checks, out int items)
        {
            checks = 0;
            items = 0;
            lock (_lock)
            {
                _multiWorldSent = 0;
                _lastProcessedItemIndex = -1;
            }
            try
            {
                if (!File.Exists(path)) return;
                var root = JObject.Parse(File.ReadAllText(path));

                int mwSent;
                if (TryToInt(root["multiworld_items_sent"], out mwSent))
                {
                    lock (_lock) _multiWorldSent = mwSent < 0 ? 0 : mwSent;
                }

                if (root["last_processed_item_index"] != null)
                {
                    int wm;
                    if (TryToInt(root["last_processed_item_index"], out wm) && wm >= 0)
                        AdvanceLastProcessedItemIndex(wm);
                }

                var locArr = root["checked_locations"] as JArray;
                if (locArr != null && locArr.Count > 0)
                {
                    var locs = new List<int>(locArr.Count);
                    foreach (var t in locArr)
                    {
                        int id;
                        if (t.Type == JTokenType.Integer && TryToInt(t, out id)) locs.Add(id);
                    }
                    ItemBridge.SeenLocations(locs);
                    checks = locs.Count;
                }

                var itemArr = root["received_items"] as JArray;
                if (itemArr != null && itemArr.Count > 0)
                {
                    var its = new List<int>(itemArr.Count);
                    foreach (var t in itemArr)
                    {
                        int id;
                        if (t.Type == JTokenType.Integer && TryToInt(t, out id)) its.Add(id);
                    }
                    ItemBridge.SeenItems(its);
                    items = its.Count;
                }

                var storageArr = root["storage_items"] as JArray;
                if (storageArr != null && storageArr.Count > 0)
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

                    var picksArr = root["run_picks"] as JArray;
                    if (picksArr != null && picksArr.Count > 0)
                    {
                        var picks = new List<int>(picksArr.Count);
                        foreach (var t in picksArr)
                        {
                            int id;
                            if (t.Type == JTokenType.Integer && TryToInt(t, out id)) picks.Add(id);
                        }
                        StartStorage.RestoreRunPicks(picks);
                        Plugin.Log("save system: restored " + picks.Count + " run pick(s) from save file");
                    }
                }

                var charArr = root["unlocked_characters"] as JArray;
                int charCount = 0;
                if (charArr != null && charArr.Count > 0)
                {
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
                    Plugin.Log("save system: restored " + charCount + " AP-unlocked character(s)");
                }

                var labArr = root["unlocked_lab_skills"] as JArray;
                if (labArr != null && labArr.Count > 0)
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
                    Plugin.Log("save system: restored " + labCount + " AP-unlocked lab skill(s)");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log("save system: load failed for " + path + " (starting fresh): " + ex.Message);
                try { File.Delete(path); } catch {  }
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
                s = s.Substring(0, Math.Min(s.Length, MaxLen)) + "_" + ShortHash(raw);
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
