using System;
using System.Collections.Generic;
using ChronoArkAP.AP;
using HarmonyLib;
using Newtonsoft.Json.Linq;

namespace ChronoArkAP.Bridge
{
    internal static class WorldFlagManager
    {
        private const string StageFourBossKey = "Stage_Stage4";

        public static bool SuppressUnlockPopups;

        public static string ApGoalToken;
        public static string ApTargetBossToken;

        private static readonly Dictionary<string, string> _bossQueueTokens =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "Queue_S4_King", "forgotten_king" },
                { "LastBoss_MasterBattle_1", "program_master" },
                { "LastBoss_MasterBattle_2_StoryOnly", "program_master" },
                { "LBossFirst_Queue", "azar" },
                { "LBossFirst_OnlyDefeatQueue", "azar" },
            };

        internal static string BossTokenForQueueKey(string queueKey)
        {
            if (string.IsNullOrEmpty(queueKey)) return null;
            return _bossQueueTokens.TryGetValue(queueKey.Trim(), out string token) ? token : null;
        }

        internal static string BossDisplayNameForToken(string token)
        {
            if (string.IsNullOrEmpty(token)) return null;
            switch (token.Trim().ToLowerInvariant())
            {
                case "forgotten_king": return "Forgotten King";
                case "program_master": return "Program Master";
                case "azar": return "Azar";
                default: return token;
            }
        }

        private const int SaveDebounceMs = 500;

        private static bool _freePlayModeApplied;
        private static bool _monkQuestFlagsDone;
        private static int _lastSaveTickCount = -1000;
        private static string _lastSavedFlagSignature;
        private static bool _savePending;
        private static int _pendingSaveTickCount = -1000;

        // prevent recursion
        [ThreadStatic]
        private static bool _savingInProgress;

        internal static void Install(Harmony harmony)
        {
            try
            {
                var type = typeof(UnlockWindow);
                int patched = 0;
                var m5 = AccessTools.Method(type, "Unlock",
                    new[] { typeof(string), typeof(List<string>), typeof(string), typeof(bool), typeof(bool) });
                if (m5 != null)
                {
                    harmony.Patch(m5, prefix: new HarmonyMethod(typeof(WorldFlagManager), nameof(SuppressUnlockPopup)));
                    patched++;
                }
                var m3 = AccessTools.Method(type, "Unlock",
                    new[] { typeof(string), typeof(List<string>), typeof(string) });
                if (m3 != null)
                {
                    harmony.Patch(m3, prefix: new HarmonyMethod(typeof(WorldFlagManager), nameof(SuppressUnlockPopup)));
                    patched++;
                }

                Plugin.Log($"WorldFlagManager: patched UnlockWindow.Unlock ({patched} overload(s); popups suppressed during save load and new save)");
            }
            catch (Exception ex)
            {
                Plugin.Log($"WorldFlagManager.Install failed: {ex.Message}");
            }
        }

        public static bool SuppressUnlockPopup() => !SuppressUnlockPopups;

        internal static void ConfigureFromSlotData(JToken slotData)
        {
            try
            {
                if (slotData == null) return;

                ApGoalToken = NormalizeToken(TokenText(slotData, "goal"));
                ApTargetBossToken = NormalizeToken(TokenText(slotData, "target_boss"));

                int total = ParseIntOrZero(TokenText(slotData, "shade_sliver_total"));
                int required = ParseIntOrZero(TokenText(slotData, "shade_sliver_required"));
                if (required < 1) required = 1;
                SaveStore.ConfigureShadeSliverGoal(total, required);

                int bossKills = ParseIntOrZero(TokenText(slotData, "boss_kills_required"));
                if (bossKills < 1) bossKills = 1;
                if (bossKills > 50) bossKills = 50;
                SaveStore.ConfigureBossKillGoal(bossKills);

                Plugin.Log($"WorldFlagManager: goal={ApGoalToken ?? "-"} target_boss={ApTargetBossToken ?? "-"} shade_sliver_total={total} shade_sliver_required={required} boss_kills_required={bossKills}");
            }
            catch (Exception ex)
            {
                Plugin.Log($"WorldFlagManager.ConfigureFromSlotData failed: {ex.Message}");
            }
        }

        internal static void SyncNowData()
        {
            var data = SaveManager.NowData;
            if (data == null) return;

            GameHooks.MarkAllTutorialsDone();
            data.IntrolEnd = true;
            EnsureBossKillSeeded();
            EnsureStoryNoticeFlags();
            EnsureMonkQuestCleared();

            if (ApConnected())
            {
                RaiseMainStoryProgress(9);
                EnsureNormalEndingClear();
                EnsureMasterMapIn();
                EnsureStageFourBossUnlock();
                EnsureFreePlayMode();
            }
            else
            {
                RaiseMainStoryProgress(3);
                _freePlayModeApplied = false;
            }

            SaveNowDataIfFlagsChanged();
        }

        private static bool ApConnected()
        {
            var conn = APConnection.Current;
            return conn != null && conn.IsConnected;
        }

        internal static void SaveNowDataDebounced() => RequestSave();

        internal static void PumpPendingSave()
        {
            if (!_savePending) return;
            int now = Environment.TickCount;
            if (now - _pendingSaveTickCount < SaveDebounceMs) return;
            _savePending = false;
            _pendingSaveTickCount = -1000;
            SaveNowDataToDisk();
        }

        private static void RequestSave()
        {
            int now = Environment.TickCount;
            if (now - _lastSaveTickCount >= SaveDebounceMs)
            {
                _lastSaveTickCount = now;
                _savePending = false;
                _pendingSaveTickCount = -1000;
                SaveNowDataToDisk();
                return;
            }

            _savePending = true;
            _pendingSaveTickCount = now;
        }

        private static bool SaveNowDataToDisk()
        {
            if (_savingInProgress) return true;
            _savingInProgress = true;
            try
            {
                if (SaveManager.savemanager == null) return false;
                SaveManager.savemanager.Save();
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log($"WorldFlagManager forced save failed: {ex.Message}");
                return false;
            }
            finally
            {
                _savingInProgress = false;
            }
        }

        private static void SaveNowDataIfFlagsChanged()
        {
            var signature = BuildFlagSignature();
            if (string.Equals(signature, _lastSavedFlagSignature, StringComparison.Ordinal))
                return;

            if (SaveNowDataToDisk())
            {
                _lastSavedFlagSignature = signature;
            }
            else
            {
                _savePending = true;
                _pendingSaveTickCount = Environment.TickCount;
            }
        }

        private static string BuildFlagSignature()
        {
            var nowData = SaveManager.NowData;
            var story = nowData?.storydata;
            var stats = nowData?.statistics;

            var parts = new List<string>
            {
                $"progress={CurrentProgress()}",
                $"holder={(story == null ? "null" : story.GetType().FullName)}",
                $"clear={(stats == null ? "?" : (stats.NormalEndingClear ? "1" : "0"))}",
                $"mapin={(story == null ? "?" : (story.MasterMapIn ? "1" : "0"))}",
                $"monk={(story == null ? "?" : (story.MonkQuestClear ? "1" : "0"))}",
                $"monkOn={(story == null ? "?" : (story.MonkQuestOn ? "1" : "0"))}",
                $"notice={(story == null ? "?" : (story.IsStoryModeobjNotice ? "1" : "0"))}",
                $"book={(nowData == null ? "?" : (nowData.TalkMarkStoryBookFlag ? "1" : "0"))}",
                $"mode={ReadFreePlayMode()}",
            };

            if (nowData != null)
            {
                var bossList = nowData.unlockList.UnlockBoss;
                parts.Add($"boss={(bossList == null ? "?" : (bossList.Contains(StageFourBossKey) ? "1" : "0"))}");
            }

            return string.Join("|", parts.ToArray());
        }

        private static int CurrentProgress() => SaveManager.NowData?.storydata?.MainStoryProgress ?? -1;

        private static void EnsureStageFourBossUnlock()
        {
            var list = SaveManager.NowData?.unlockList.UnlockBoss;
            if (list == null || list.Contains(StageFourBossKey)) return;
            list.Add(StageFourBossKey);
            Plugin.Log($"WorldFlagManager: seeded unlockList.UnlockBoss with {StageFourBossKey}");
        }

        private static string TokenText(JToken slotData, string key)
        {
            try
            {
                var token = slotData[key];
                if (token == null || token.Type == JTokenType.Null) return null;
                return token.ToString();
            }
            catch
            {
                return null;
            }
        }

        private static int ParseIntOrZero(string raw) =>
            raw != null && int.TryParse(raw.Trim(), out int result) && result >= 0 ? result : 0;

        private static string NormalizeToken(string raw)
        {
            if (raw == null) return null;
            string trimmed = raw.Trim();
            if (trimmed.Length == 0) return null;
            if (trimmed.Length >= 2 && trimmed.StartsWith("\"", StringComparison.Ordinal) &&
                trimmed.EndsWith("\"", StringComparison.Ordinal))
            {
                trimmed = trimmed.Substring(1, trimmed.Length - 2);
            }
            return trimmed.ToLowerInvariant();
        }

        private static void EnsureFreePlayMode()
        {
            var store = PlayData.TSavedata;
            if (store == null) return;

            var current = store.NowPlayMode;
            if (current == EPlayMode.FreeMode)
            {
                _freePlayModeApplied = true;
                return;
            }

            store.NowPlayMode = EPlayMode.FreeMode;
            _freePlayModeApplied = true;
            Plugin.Log($"WorldFlagManager: forced PlayData.TSavedata.NowPlayMode = FreeMode (was {current})");
        }

        private static string ReadFreePlayMode()
        {
            if (!_freePlayModeApplied) return "-";
            var store = PlayData.TSavedata;
            return store != null ? store.NowPlayMode.ToString() : "-";
        }

        private static void RaiseMainStoryProgress(int floor)
        {
            var story = SaveManager.NowData?.storydata;
            if (story == null || story.MainStoryProgress >= floor) return;

            story.MainStoryProgress = floor;
            Plugin.Log($"WorldFlagManager: raised MainStoryProgress to {floor} on NewSaveData.storydata");
        }

        private static void EnsureNormalEndingClear()
        {
            var stats = SaveManager.NowData?.statistics;
            if (stats == null || stats.NormalEndingClear) return;

            stats.NormalEndingClear = true;
            Plugin.Log("WorldFlagManager: seeded statistics.NormalEndingClear = true");
        }

        private static void EnsureMasterMapIn()
        {
            var story = SaveManager.NowData?.storydata;
            if (story == null)
            {
                Plugin.Log("failed to seed MasterMapIn: storydata member not found on NowData");
                return;
            }
            if (story.MasterMapIn) return;

            story.MasterMapIn = true;
            Plugin.Log("WorldFlagManager: seeded storydata.MasterMapIn = true");
        }

        private static void EnsureMonkQuestCleared()
        {
            var story = SaveManager.NowData?.storydata;
            if (story == null || _monkQuestFlagsDone) return;

            _monkQuestFlagsDone = true;
            if (story.MonkQuestClear)
            {
                story.MonkQuestClear = false;
                Plugin.Log("WorldFlagManager: reset storydata.MonkQuestClear = false (Ark hub Monk gate matches a cleared save)");
            }
            if (story.MonkQuestOn)
            {
                story.MonkQuestOn = false;
                Plugin.Log("WorldFlagManager: reset storydata.MonkQuestOn = false (Ark hub Monk gate matches a cleared save)");
            }
        }

        private static void EnsureBossKillSeeded()
        {
            var list = SaveManager.NowData?.statistics?.BossKills;
            if (list == null)
            {
                Plugin.Log("BossKills resolved to a non IList value");
                return;
            }
            if (list.Count > 0) return;

            list.Add(new BossKill { KillNum = 1 });
            Plugin.Log("WorldFlagManager: seeded statistics.BossKills with one placeholder entry (ChallengeUnlock BossKills[0] guard)");
        }

        private static void EnsureStoryNoticeFlags()
        {
            var nowData = SaveManager.NowData;
            if (nowData == null) return;

            if (!nowData.TalkMarkStoryBookFlag)
            {
                nowData.TalkMarkStoryBookFlag = true;
                Plugin.Log("WorldFlagManager: seeded NowData.TalkMarkStoryBookFlag = true");
            }

            var story = nowData.storydata;
            if (story == null)
            {
                Plugin.Log("storydata holder unavailable; story notice flags left as-is");
                return;
            }
            EnsureStoryFlagTrue(story);
        }

        private static void EnsureStoryFlagTrue(StoryData story)
        {
            if (story == null || story.IsStoryModeobjNotice) return;

            story.IsStoryModeobjNotice = true;
            Plugin.Log("WorldFlagManager: seeded storydata.IsStoryModeobjNotice = true");
        }
    }
}
