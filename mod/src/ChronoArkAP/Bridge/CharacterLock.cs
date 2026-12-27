using System;
using System.Collections.Generic;
using System.Reflection;
using GameDataEditor;
using HarmonyLib;
using ChronoArkAP.AP;

namespace ChronoArkAP.Bridge
{
    internal static class CharacterLock
    {
        internal const string LucyKey = "LucyC";

        internal const string CharacterDataPrefix = "Character Data: ";

        private static readonly Dictionary<string, string> DisplayOverrides =
            new Dictionary<string, string>(StringComparer.Ordinal) { { "LucyC", "Lucy" } };

        internal static string DisplayName(string key)
        {
            string display;
            return DisplayOverrides.TryGetValue(key, out display) ? display : key;
        }

        private static readonly HashSet<string> CombatKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "AllyDoll", "Azar", "Control", "Hein", "Ilya", "Joey", "Leryn", "Lian",
            "LucyC", "Mement", "MissChain", "Momori", "Phoenix", "Priest", "Prime",
            "Queen", "ShadowPriest", "SilverStein", "Sizz", "TW_Blue", "TW_Red", "Trisha",
        };

        private static FieldInfo _keyField;
        private static PropertyInfo _keyProp;
        private static bool _keyFieldResolved;
        private static bool _modifiedDataEnforced;

        private static FieldInfo _charButtonLockField;   
        private static FieldInfo _charButtonCharDField;  

        internal static void Install(Harmony harmony)
        {
            PatchLockGetter(harmony);
            PatchOffGetter(harmony);
            PatchUnlockWindow(harmony);
            PatchUnlockStringGetter(harmony);
            PatchButtonTooltip(harmony);
            PatchIsUnlock(harmony);
            PatchGdeInit(harmony);
        }

        private static void PatchGdeInit(Harmony harmony)
        {
            int patched = 0;
            var initBool = AccessTools.Method(typeof(GDEDataManager), "Init", new[] { typeof(bool) });
            var initText = AccessTools.Method(typeof(GDEDataManager), "Init", new[] { typeof(UnityEngine.TextAsset), typeof(bool) });
            if (initBool != null)
            {
                harmony.Patch(initBool, postfix: new HarmonyMethod(typeof(CharacterLock), nameof(GdeInitPostfix)));
                patched++;
            }
            if (initText != null)
            {
                harmony.Patch(initText, postfix: new HarmonyMethod(typeof(CharacterLock), nameof(GdeInitPostfix)));
                patched++;
            }
            if (patched == 0)
                Plugin.Log("WARN: no GDEDataManager.Init overload found; Lock mirror relies on unlock events only");
            else
                Plugin.Log("CharacterLock: patched " + patched + " GDEDataManager.Init overload(s) (Lock mirror on schema load)");
        }

        private static void GdeInitPostfix()
        {
            try
            {
                EnforceModifiedDataLocks();
            }
            catch (Exception ex)
            {
                Plugin.Log("CharacterLock: GDE Init postfix error: " + ex);
            }
        }

        private static void PatchLockGetter(Harmony harmony)
        {
            ResolveKeyField();
            if (_keyField == null && _keyProp == null)
            {
                Plugin.Log("WARN: GDECharacterData._key field/Key property not found; Lock getter not patched, relying on ModifiedData enforcement only");
                return;
            }

            var getter = AccessTools.PropertyGetter(typeof(GDECharacterData), "Lock");
            if (getter == null)
            {
                Plugin.Log("WARN: GDECharacterData.Lock getter not found; Lock getter not patched");
                return;
            }

            harmony.Patch(getter, prefix: new HarmonyMethod(typeof(CharacterLock), nameof(LockPrefix)));
            Plugin.Log("patched GDECharacterData.Lock getter (combat characters locked until AP-unlocked, Lucy included)");
        }

        public static bool LockPrefix(GDECharacterData __instance, ref bool __result)
        {
            string key = KeyOf(__instance);

            __result = EffectiveLock(key);
            return false; 
        }

        private static bool EffectiveLock(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (CombatKeys.Contains(key)) return !SaveStore.IsApUnlockedCharacter(key);
            try
            {
                return GDEDataManager.GetBool(key, "Lock", false);
            }
            catch
            {
                return false;
            }
        }

        private static void PatchOffGetter(Harmony harmony)
        {
            ResolveKeyField();
            if (_keyField == null && _keyProp == null)
            {
                Plugin.Log("WARN: GDECharacterData._key field/Key property not found; Off getter not patched, Lucy stays hidden from the roster");
                return;
            }

            var getter = AccessTools.PropertyGetter(typeof(GDECharacterData), "Off");
            if (getter == null)
            {
                Plugin.Log("WARN: GDECharacterData.Off getter not found; Off getter not patched, Lucy stays hidden from the roster");
                return;
            }

            harmony.Patch(getter, prefix: new HarmonyMethod(typeof(CharacterLock), nameof(OffPrefix)));
            Plugin.Log("patched GDECharacterData.Off getter (Lucy visible in the investigator roster)");
        }

        public static bool OffPrefix(GDECharacterData __instance, ref bool __result)
        {
            string key = KeyOf(__instance);

            if (key == LucyKey)
            {
                __result = false;
                return false; 
            }
            return true; 
        }

        private static void PatchUnlockStringGetter(Harmony harmony)
        {
            ResolveKeyField();
            if (_keyField == null && _keyProp == null)
            {
                Plugin.Log("WARN: GDECharacterData._key field/Key property not found; UnlockString getter not patched");
                return;
            }

            var getter = AccessTools.PropertyGetter(typeof(GDECharacterData), "UnlockString");
            if (getter == null)
            {
                Plugin.Log("WARN: GDECharacterData.UnlockString getter not found; unlock-condition text stays visible");
                return;
            }

            harmony.Patch(getter, prefix: new HarmonyMethod(typeof(CharacterLock), nameof(UnlockStringPrefix)));
            Plugin.Log("patched GDECharacterData.UnlockString getter (combat unlock-condition text removed)");
        }

        public static bool UnlockStringPrefix(GDECharacterData __instance, ref string __result)
        {
            string key = KeyOf(__instance);

            if (key != null && CombatKeys.Contains(key))
            {
                __result = CharacterDataPrefix + DisplayName(key);
                return false; 
            }
            return true; 
        }

        private static void PatchButtonTooltip(Harmony harmony)
        {
            var type = AccessTools.TypeByName("CharacterButton");
            if (type == null)
            {
                Plugin.Log("WARN: type CharacterButton not found; locked-character hover tooltip not suppressed");
                return;
            }

            ResolveKeyField();
            _charButtonLockField = type.GetField("Lock");
            _charButtonCharDField = type.GetField("CharD", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

            var m = AccessTools.Method(type, "OnPointerEnter");
            if (m == null)
            {
                Plugin.Log("WARN: CharacterButton.OnPointerEnter not found; locked-character hover tooltip not suppressed");
                return;
            }

            harmony.Patch(m, prefix: new HarmonyMethod(typeof(CharacterLock), nameof(ButtonEnterPrefix)));
            Plugin.Log("patched CharacterButton.OnPointerEnter (locked-combat hover tooltip suppressed)");
        }

        public static bool ButtonEnterPrefix(object __instance)
        {
            try
            {
                if (__instance != null && _charButtonLockField != null && (bool)_charButtonLockField.GetValue(__instance))
                {
                    object charD = null;
                    if (_charButtonCharDField != null) charD = _charButtonCharDField.GetValue(__instance);
                    if (charD != null)
                    {
                        var key = KeyOf(charD);
                        if (key != null && CombatKeys.Contains(key)) return false; 
                    }
                }
            }
            catch
            {
            }
            return true;
        }

        private static void PatchIsUnlock(Harmony harmony)
        {
            var type = GameHooks.FindGlobalType("SaveManager");
            if (type == null)
            {
                Plugin.Log("WARN: type SaveManager not found; SaveManager.IsUnlock not patched");
                return;
            }
            var m = AccessTools.Method(type, "IsUnlock", new[] { typeof(string), typeof(List<string>) });
            if (m == null)
            {
                Plugin.Log("WARN: SaveManager.IsUnlock(string, List<string>) not found; IsUnlock postfix not patched");
                return;
            }
            harmony.Patch(m, postfix: new HarmonyMethod(typeof(CharacterLock), nameof(IsUnlockPostfix)));
            Plugin.Log("patched SaveManager.IsUnlock(string, List<string>) (combat-key checks forced to AP unlock state)");
        }

        public static void IsUnlockPostfix(string Key, List<string> UnlockPool, ref bool __result)
        {
            try
            {
                if (string.IsNullOrEmpty(Key) || !CombatKeys.Contains(Key)) return;
                var now = SaveManager.NowData;
                if (now != null && UnlockPool != null && ReferenceEquals(UnlockPool, now.unlockList.UnlockCharacter))
                    __result = SaveStore.IsApUnlockedCharacter(Key);
            }
            catch
            {
            }
        }

        private static void ResolveKeyField()
        {
            if (_keyFieldResolved) return;
            _keyFieldResolved = true;
            for (var t = typeof(GDECharacterData); t != null; t = t.BaseType)
            {
                if (_keyField == null)
                    _keyField = t.GetField("_key", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (_keyProp == null)
                    _keyProp = t.GetProperty("Key", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (_keyField != null || _keyProp != null) return;
            }
        }

        private static string KeyOf(object data)
        {
            if (data == null) return null;
            try
            {
                if (_keyField != null)
                {
                    var k = _keyField.GetValue(data) as string;
                    if (!string.IsNullOrEmpty(k)) return k;
                }
                if (_keyProp != null)
                {
                    var k = _keyProp.GetValue(data, null) as string;
                    if (!string.IsNullOrEmpty(k)) return k;
                }
            }
            catch
            {
            }
            return null;
        }

        private static void PatchUnlockWindow(Harmony harmony)
        {
            var type = AccessTools.TypeByName("UnlockWindow");
            if (type == null)
            {
                Plugin.Log("WARN: type UnlockWindow not found; gameplay-side character unlocks will not be suppressed");
                return;
            }

            int patched = 0;
            var m5 = AccessTools.Method(type, "Unlock",
                new[] { typeof(string), typeof(List<string>), typeof(string), typeof(bool), typeof(bool) });
            if (m5 != null)
            {
                harmony.Patch(m5, prefix: new HarmonyMethod(typeof(CharacterLock), nameof(UnlockSuppress5)));
                patched++;
            }
            var m3 = AccessTools.Method(type, "Unlock",
                new[] { typeof(string), typeof(List<string>), typeof(string) });
            if (m3 != null)
            {
                harmony.Patch(m3, prefix: new HarmonyMethod(typeof(CharacterLock), nameof(UnlockSuppress3)));
                patched++;
            }

            if (patched == 0)
            {
                Plugin.Log("WARN: UnlockWindow.Unlock overloads not found; gameplay-side character unlocks will not be suppressed");
                return;
            }
            Plugin.Log("patched UnlockWindow.Unlock (" + patched + " overload(s); character-pool adds suppressed, AP is the sole unlock source)");
        }

        public static bool UnlockSuppress5(string UnlockWindowKey, List<string> UnlockPool, string UnlockItemKey, bool igdifficulty, bool character)
        {
            return !IsCharacterPool(UnlockPool);
        }

        public static bool UnlockSuppress3(string UnlockWindowKey, List<string> UnlockPool, string UnlockItemKey)
        {
            return !IsCharacterPool(UnlockPool);
        }

        private static bool IsCharacterPool(List<string> pool)
        {
            if (pool == null) return false;
            try
            {
                var now = SaveManager.NowData;
                return now != null && ReferenceEquals(pool, now.unlockList.UnlockCharacter);
            }
            catch
            {
                return false;
            }
        }

        internal static void EnforceModifiedDataLocks()
        {
            if (_modifiedDataEnforced) return;
            try
            {
                List<string> keys;
                if (!GDEDataManager.GetAllDataKeysBySchema("Character", out keys)) return;
                if (keys == null || keys.Count == 0) return;

                foreach (var key in keys)
                {
                    GDEDataManager.SetBool(key, "Lock", EffectiveLock(key));
                }
                _modifiedDataEnforced = true;
                Plugin.Log("CharacterLock: mirrored Lock flags into GDE ModifiedData for " + keys.Count + " character row(s); combat characters locked until AP-unlocked");
            }
            catch (Exception ex)
            {
                Plugin.Log("CharacterLock: lock mirror error: " + ex);
            }
        }

        internal static void NoteApUnlockChanged()
        {
            _modifiedDataEnforced = false;
            _lastNowData = null;
            EnforceModifiedDataLocks();
            ReinjectUnlockList();
        }

        private static object _lastNowData;

        private static void ReinjectUnlockList()
        {
            try
            {
                var now = SaveManager.NowData;
                if (now == null || ReferenceEquals(now, _lastNowData)) return;
                _lastNowData = now;

                var pool = now.unlockList.UnlockCharacter;
                if (pool == null) return;

                var chars = SaveStore.SnapshotApUnlockedCharacters();
                if (chars.Count == 0) return;

                int added = 0;
                foreach (var key in chars)
                {
                    if (!string.IsNullOrEmpty(key) && !pool.Contains(key))
                    {
                        pool.Add(key);
                        added++;
                    }
                }
                if (added > 0)
                    Plugin.Log("CharacterLock: re-injected " + added + " AP-unlocked character(s) into the save's unlock pool");
            }
            catch (Exception ex)
            {
                Plugin.Log("CharacterLock: unlock-pool re-injection failed: " + ex);
            }
        }

        internal static void StripNonApFromSavePool()
        {
            try
            {
                var now = SaveManager.NowData;
                if (now == null) return;
                var pool = now.unlockList.UnlockCharacter;
                if (pool == null) return;

                int removed = 0;
                var snapshot = new List<string>(pool);
                foreach (var key in snapshot)
                {
                    if (CombatKeys.Contains(key) && !SaveStore.IsApUnlockedCharacter(key) && pool.Contains(key))
                    {
                        pool.Remove(key);
                        removed++;
                    }
                }
                if (removed > 0)
                {
                    NoteApUnlockChanged();
                    if (SaveManager.savemanager != null) SaveManager.savemanager.Save();
                    Plugin.Log("CharacterLock: stripped " + removed + " non-AP character(s) from the save unlock pool (identity switch)");
                }
                ReinjectUnlockList();
            }
            catch (Exception ex)
            {
                Plugin.Log("CharacterLock: identity-switch pool strip failed: " + ex);
            }
        }

        internal static string PickSafetyNetCharacter()
        {
            try
            {
                if (SaveStore.IsApUnlockedCharacter(LucyKey)) return LucyKey;
                var chars = SaveStore.SnapshotApUnlockedCharacters();
                chars.Sort();
                foreach (var key in chars)
                {
                    if (!string.IsNullOrEmpty(key) && CombatKeys.Contains(key)) return key;
                }
            }
            catch
            {
            }
            return LucyKey;
        }
    }
}
