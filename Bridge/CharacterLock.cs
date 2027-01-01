using System;
using System.Collections.Generic;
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

        internal static string DisplayName(string key) =>
            DisplayOverrides.TryGetValue(key, out string display) ? display : key;

        private static readonly HashSet<string> CombatKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "AllyDoll", "Azar", "Control", "Hein", "Ilya", "Joey", "Leryn", "Lian",
            "LucyC", "Mement", "MissChain", "Momori", "Phoenix", "Priest", "Prime",
            "Queen", "ShadowPriest", "SilverStein", "Sizz", "TW_Blue", "TW_Red", "Trisha",
        };

        private static AccessTools.FieldRef<CharacterButton, GDECharacterData> _charDRef;

        internal static void Install(Harmony harmony)
        {
            PatchLockGetter(harmony);
            PatchOffGetter(harmony);
            PatchUnlockWindow(harmony);
            PatchUnlockStringGetter(harmony);
            PatchButtonTooltip(harmony);
            PatchIsUnlock(harmony);
        }

        // only consumer of Lock
        private static void PatchLockGetter(Harmony harmony)
        {
            var getter = AccessTools.PropertyGetter(typeof(GDECharacterData), nameof(GDECharacterData.Lock));
            if (getter == null)
            {
                Plugin.Log("failed to patch GDECharacterData.Lock getter");
                return;
            }

            harmony.Patch(getter, prefix: new HarmonyMethod(typeof(CharacterLock), nameof(LockPrefix)));
            Plugin.Log("patched GDECharacterData.Lock getter (combat characters locked until AP-unlocked, Lucy included)");
        }

        public static bool LockPrefix(GDECharacterData __instance, ref bool __result)
        {
            __result = EffectiveLock(__instance.Key);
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
            var getter = AccessTools.PropertyGetter(typeof(GDECharacterData), nameof(GDECharacterData.Off));
            if (getter == null)
            {
                Plugin.Log("failed to patch GDECharacterData.Off getter");
                return;
            }

            harmony.Patch(getter, prefix: new HarmonyMethod(typeof(CharacterLock), nameof(OffPrefix)));
            Plugin.Log("patched GDECharacterData.Off getter (Lucy visible in the investigator roster)");
        }

        public static bool OffPrefix(GDECharacterData __instance, ref bool __result)
        {
            if (__instance.Key == LucyKey)
            {
                __result = false;
                return false;
            }
            return true;
        }

        private static void PatchUnlockStringGetter(Harmony harmony)
        {
            var getter = AccessTools.PropertyGetter(typeof(GDECharacterData), nameof(GDECharacterData.UnlockString));
            if (getter == null)
            {
                Plugin.Log("failed to patch GDECharacterData.UnlockString getter");
                return;
            }

            harmony.Patch(getter, prefix: new HarmonyMethod(typeof(CharacterLock), nameof(UnlockStringPrefix)));
            Plugin.Log("patched GDECharacterData.UnlockString getter (combat unlock-condition text removed)");
        }

        public static bool UnlockStringPrefix(GDECharacterData __instance, ref string __result)
        {
            string key = __instance.Key;
            if (key != null && CombatKeys.Contains(key))
            {
                __result = CharacterDataPrefix + DisplayName(key);
                return false;
            }
            return true;
        }

        private static void PatchButtonTooltip(Harmony harmony)
        {
            _charDRef = AccessTools.FieldRefAccess<CharacterButton, GDECharacterData>("CharD"); // private in game assembly

            var m = AccessTools.Method(typeof(CharacterButton), nameof(CharacterButton.OnPointerEnter));
            if (m == null)
            {
                Plugin.Log("failed to patch CharacterButton.OnPointerEnter");
                return;
            }

            harmony.Patch(m, prefix: new HarmonyMethod(typeof(CharacterLock), nameof(ButtonEnterPrefix)));
            Plugin.Log("patched CharacterButton.OnPointerEnter (locked-combat hover tooltip suppressed)");
        }

        public static bool ButtonEnterPrefix(object __instance)
        {
            try
            {
                if (__instance is CharacterButton button && button.Lock)
                {
                    var charD = _charDRef(button);
                    if (charD?.Key != null && CombatKeys.Contains(charD.Key))
                        return false;
                }
            }
            catch { }
            return true;
        }

        private static void PatchIsUnlock(Harmony harmony)
        {
            var m = AccessTools.Method(typeof(SaveManager), nameof(SaveManager.IsUnlock), new[] { typeof(string), typeof(List<string>) });
            if (m == null)
            {
                Plugin.Log("failed to patch SaveManager.IsUnlock(string, List<string>)");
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
            catch { }
        }

        private static void PatchUnlockWindow(Harmony harmony)
        {
            int patched = 0;
            var m5 = AccessTools.Method(typeof(UnlockWindow), nameof(UnlockWindow.Unlock),
                new[] { typeof(string), typeof(List<string>), typeof(string), typeof(bool), typeof(bool) });
            if (m5 != null)
            {
                harmony.Patch(m5, prefix: new HarmonyMethod(typeof(CharacterLock), nameof(UnlockSuppress5)));
                patched++;
            }
            var m3 = AccessTools.Method(typeof(UnlockWindow), nameof(UnlockWindow.Unlock),
                new[] { typeof(string), typeof(List<string>), typeof(string) });
            if (m3 != null)
            {
                harmony.Patch(m3, prefix: new HarmonyMethod(typeof(CharacterLock), nameof(UnlockSuppress3)));
                patched++;
            }

            if (patched == 0)
            {
                Plugin.Log("failed to patch UnlockWindow.Unlock overloads");
                return;
            }
            Plugin.Log($"patched UnlockWindow.Unlock ({patched} overload(s); character-pool adds suppressed, AP is the sole unlock source)");
        }

        public static bool UnlockSuppress5(string UnlockWindowKey, List<string> UnlockPool, string UnlockItemKey, bool igdifficulty, bool character) =>
            !IsCharacterPool(UnlockPool);

        public static bool UnlockSuppress3(string UnlockWindowKey, List<string> UnlockPool, string UnlockItemKey) =>
            !IsCharacterPool(UnlockPool);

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

        internal static void NoteApUnlockChanged()
        {
            _lastNowData = null;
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
                    Plugin.Log($"CharacterLock: re-injected {added} AP-unlocked character(s) into the save's unlock pool");
            }
            catch (Exception ex)
            {
                Plugin.Log($"CharacterLock: unlock-pool re-injection failed: {ex}");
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
                    SaveManager.savemanager?.Save();
                    Plugin.Log($"CharacterLock: stripped {removed} non-AP character(s) from the save unlock pool (identity switch)");
                }
                ReinjectUnlockList();
            }
            catch (Exception ex)
            {
                Plugin.Log($"CharacterLock: identity-switch pool strip failed: {ex}");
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
            catch { }
            return LucyKey;
        }
    }
}
