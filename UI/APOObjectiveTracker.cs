using System;
using System.Reflection;
using ChronoArkAP.AP;
using ChronoArkAP.Bridge;
using HarmonyLib;

namespace ChronoArkAP.UI
{
    internal static class APOObjectiveTracker
    {
        private const BindingFlags StaticFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        private const BindingFlags InstanceFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        private static Type _goalType;
        private static FieldInfo _goalTextStaticField;
        private static FieldInfo _fieldSystemInstanceField;
        private static FieldInfo _goalDescField;
        private static PropertyInfo _descTextProp;
        private static object _descOwner;
        private static object _descTarget;
        private static string _lastAppliedText;
        private static string _cachedGoalToken;
        private static string _cachedBossToken;
        private static int _cachedCount = -1;
        private static int _cachedRequired = -1;
        private static bool _errored;

        internal static void Install(Harmony harmony)
        {
            try
            {
                _goalType = FindGoalType();
                if (_goalType == null)
                {
                    Plugin.Log("failed to find static Goal type (GoalText + Update); goal tracker disabled");
                    return;
                }
                _goalTextStaticField = _goalType.GetField("GoalText", StaticFlags);
                var update = _goalType.GetMethod("Update", StaticFlags, null, Type.EmptyTypes, null);
                if (update == null)
                {
                    Plugin.Log("failed to find Goal.Update(); goal tracker disabled");
                    return;
                }

                _fieldSystemInstanceField = typeof(FieldSystem).GetField(nameof(FieldSystem.instance), StaticFlags);
                _goalDescField = typeof(FieldSystem).GetField(nameof(FieldSystem.GoalDesc), InstanceFlags);

                harmony.Patch(update, postfix: new HarmonyMethod(typeof(APOObjectiveTracker), nameof(GoalUpdatePostfix)));
                string staticStatus = _goalTextStaticField != null ? "ok" : "MISSING";
                string descStatus = _goalDescField != null ? "ok" : "MISSING";
                Plugin.Log($"APOObjectiveTracker: patched Goal.Update (static {staticStatus}, desc {descStatus})");
            }
            catch (Exception ex)
            {
                Plugin.Log($"APOObjectiveTracker.Install failed: {ex.Message}");
            }
        }

        public static void GoalUpdatePostfix()
        {
            if (_errored) return;
            try
            {
                var conn = APConnection.Current;
                if (conn == null || !conn.IsConnected) return;
                string text = RefreshText();
                if (text == null) return;
                ApplyText(text);
            }
            catch (Exception ex)
            {
                _errored = true;
                Plugin.Log($"APOObjectiveTracker postfix failed: {ex.Message}");
            }
        }

        private static string RefreshText()
        {
            string goal = WorldFlagManager.ApGoalToken;
            string boss = WorldFlagManager.ApTargetBossToken;
            int count = SaveStore.ShadeSliverCount;
            int required = SaveStore.ShadeSliverRequired;
            if (!ReferenceEquals(goal, _cachedGoalToken) ||
                !ReferenceEquals(boss, _cachedBossToken) ||
                count != _cachedCount || required != _cachedRequired)
            {
                _cachedGoalToken = goal;
                _cachedBossToken = boss;
                _cachedCount = count;
                _cachedRequired = required;
                _lastAppliedText = BuildText(goal, boss, count, required);
            }
            return _lastAppliedText;
        }

        private static string BuildText(string goal, string boss, int count, int required)
        {
            if (string.Equals(goal, "1", StringComparison.Ordinal))
            {
                if (required > 0 && count >= required) return "AP Goal: Shade Slivers Complete!";
                return $"AP Goal: Shade Slivers ({count} / {required})";
            }
            string name = WorldFlagManager.BossDisplayNameForToken(boss);
            return name == null ? "AP Goal: Defeat Boss" : $"AP Goal: Defeat {name}";
        }

        private static void ApplyText(string text)
        {
            if (_goalTextStaticField != null)
            {
                var currentStatic = _goalTextStaticField.GetValue(null) as string;
                if (!string.Equals(currentStatic, text, StringComparison.Ordinal))
                    _goalTextStaticField.SetValue(null, text);
            }
            ApplyGoalDescText(text);
        }

        private static void ApplyGoalDescText(string text)
        {
            if (_goalDescField == null || _fieldSystemInstanceField == null) return;
            var owner = _fieldSystemInstanceField.GetValue(null);
            if (owner == null) return;
            if (!ReferenceEquals(owner, _descOwner))
            {
                _descOwner = owner;
                _descTarget = null;
                _descTextProp = null;
            }
            var desc = _goalDescField.GetValue(owner);
            if (desc == null) return;
            if (!ReferenceEquals(desc, _descTarget))
            {
                _descTarget = desc;
                _descTextProp = desc.GetType().GetProperty("text");
            }
            if (_descTextProp == null) return;
            var current = _descTextProp.GetValue(desc, null) as string;
            if (!string.Equals(current, text, StringComparison.Ordinal))
                _descTextProp.SetValue(desc, text, null);
        }

        private static Type FindGoalType()
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try
                {
                    types = asm.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    types = ex.Types;
                }
                catch
                {
                    continue;
                }
                if (types == null) continue;
                foreach (var t in types)
                {
                    if (t == null || t.Name != "Goal") continue;
                    var field = t.GetField("GoalText", StaticFlags);
                    if (field == null || field.FieldType != typeof(string)) continue;
                    var method = t.GetMethod("Update", StaticFlags, null, Type.EmptyTypes, null);
                    if (method == null || !method.IsStatic) continue;
                    return t;
                }
            }
            return null;
        }
    }
}
