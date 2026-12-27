using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace ChronoArkAP.Bridge
{
    internal static class FriendshipTracker
    {
        private struct Goal
        {
            public string Name;   
            public int Target;    
            public int LocationId;
        }

        private static readonly object _configLock = new object();

        private static volatile bool _enabled;

        private static List<Goal> _goals = new List<Goal>();
        private static Dictionary<string, int> _levels = new Dictionary<string, int>(StringComparer.Ordinal);
        private static HashSet<string> _completedKeys = new HashSet<string>(StringComparer.Ordinal);
        private static int _completedCount; 

        private static double _nextPollAt;
        private const double PollIntervalSeconds = 1.0;

        public static bool Enabled { get { return _enabled; } }
        public static int TotalCount { get { lock (_configLock) return _goals.Count; } }
        public static int CompletedCount { get { lock (_configLock) return _completedCount; } }

        public static int GetLevel(string name)
        {
            lock (_configLock)
            {
                int lv;
                return _levels.TryGetValue(name, out lv) ? lv : -1;
            }
        }

        public static bool IsCompleted(string name)
        {
            lock (_configLock)
            {
                int total = 0, done = 0;
                foreach (var goal in _goals)
                {
                    if (goal.Name != name) continue;
                    total++;
                    if (_completedKeys.Contains(NameTierKey(goal.Name, goal.Target))) done++;
                }
                return total > 0 && done == total;
            }
        }
        private static string NameTierKey(string name, int tier)
        {
            return name + "#" + tier;
        }

        public static string[] GetNameSnapshot()
        {
            lock (_configLock)
            {
                var names = new List<string>();
                foreach (var goal in _goals)
                {
                    if (!names.Contains(goal.Name)) names.Add(goal.Name);
                }
                names.Sort(StringComparer.Ordinal);
                return names.ToArray();
            }
        }

        public static void ConfigureFromSlotData(JToken slotData)
        {
            try
            {
                var data = slotData as JObject;
                if (data == null && slotData != null && slotData.Type == JTokenType.String)
                    data = JObject.Parse(slotData.Value<string>());

                var tiers = data != null ? data["friendship_locations"] as JObject : null;
                if (tiers == null)
                {
                    Disable();
                    Plugin.Log("friendship tracking not configured (no friendship_locations in slot_data)");
                    return;
                }

                var goals = new List<Goal>();
                var levels = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var tierProp in tiers.Properties())
                {
                    int tier;
                    if (!int.TryParse(tierProp.Name, out tier) || tier < 1)
                    {
                        Plugin.Log("friendship_locations has non-tier key " + tierProp.Name + "; skipped");
                        continue;
                    }
                    var map = tierProp.Value as JObject;
                    if (map == null) continue;
                    foreach (var nameProp in map.Properties())
                    {
                        goals.Add(new Goal
                        {
                            Name = nameProp.Name,
                            Target = tier,
                            LocationId = nameProp.Value.Value<int>(),
                        });
                        if (!levels.ContainsKey(nameProp.Name)) levels[nameProp.Name] = -1;
                    }
                }
                goals.Sort(delegate(Goal a, Goal b)
                {
                    int byName = string.CompareOrdinal(a.Name, b.Name);
                    return byName != 0 ? byName : a.Target.CompareTo(b.Target);
                });

                if (goals.Count == 0)
                {
                    Disable();
                    Plugin.Log("friendship_locations map is empty; tracking disabled");
                    return;
                }

                lock (_configLock)
                {
                    _goals = goals;
                    _levels = levels;
                    _completedKeys = new HashSet<string>(StringComparer.Ordinal);
                    _completedCount = 0;
                }
                _nextPollAt = 0; 
                _enabled = true;

                Plugin.Log(string.Format("friendship tracking active: {0} tier goals over {1} investigators",
                    goals.Count, levels.Count));
            }
            catch (Exception ex)
            {
                Disable();
                Plugin.Log("failed to parse slot_data for friendship tracking: " + ex.Message);
            }
        }

        private static void Disable()
        {
            _enabled = false;
            lock (_configLock)
            {
                _goals = new List<Goal>();
                _levels = new Dictionary<string, int>(StringComparer.Ordinal);
                _completedKeys = new HashSet<string>(StringComparer.Ordinal);
                _completedCount = 0;
            }
        }

        public static void Pump()
        {
            if (!_enabled) return;

            double now = Time.unscaledTime;
            if (now < _nextPollAt) return;
            _nextPollAt = now + PollIntervalSeconds;

            Goal[] goals;
            lock (_configLock) goals = _goals.ToArray();
            if (goals.Length == 0) return;

            var nowData = SaveManager.NowData;
            if (nowData == null) return; 

            int newlyCompleted = 0;
            string firstNew = null;

            for (int i = 0; i < goals.Length; i++)
            {
                Goal goal = goals[i];
                string doneKey = NameTierKey(goal.Name, goal.Target);
                lock (_configLock)
                {
                    if (_completedKeys.Contains(doneKey)) continue;
                }
                try
                {
                    var charData = nowData.statistics.GetCharData(goal.Name);
                    int lv = charData != null ? charData.FriendshipLV : 0;

                    lock (_configLock) _levels[goal.Name] = lv;

                    if (lv >= goal.Target)
                    {
                        lock (_configLock)
                        {
                            _completedKeys.Add(doneKey);
                            _completedCount++;
                        }
                        ItemBridge.EnqueueFriendshipCheck(goal.LocationId);
                        newlyCompleted++;
                        if (firstNew == null) firstNew = goal.Name;
                        Plugin.Log("friendship tier reached: " + goal.Name + " lv " + lv +
                                   " >= tier " + goal.Target + " -> check id " + goal.LocationId);
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log("friendship poll failed for " + goal.Name + ": " + ex.Message);
                }
            }

            if (newlyCompleted > 0)
            {
                ToastOverlay.Show("Friendship check sent for " + firstNew +
                    (newlyCompleted > 1 ? " (+" + (newlyCompleted - 1) + " more)" : "") +
                    " -- " + CompletedCount + "/" + TotalCount, true);
            }
        }
    }
}
