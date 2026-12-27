using System;
using System.IO;
using HarmonyLib;

namespace ChronoArkAP.Bridge
{
    internal static class GameStartGate
    {
        internal static void Install(Harmony harmony)
        {
            var type = AccessTools.TypeByName("MainSceneScript");
            if (type == null)
            {
                Plugin.Log("WARN: type MainSceneScript not found; Start Game gate disabled");
                return;
            }

            var target = AccessTools.Method(type, "GameStart", Type.EmptyTypes);
            if (target == null)
            {
                Plugin.Log("WARN: MainSceneScript.GameStart() not found; Start Game gate disabled");
                return;
            }

            harmony.Patch(target, prefix: new HarmonyMethod(typeof(GameStartGate), nameof(StartGamePrefix)));
            Plugin.Log("patched MainSceneScript.GameStart (Start Game gate)");
        }

        internal static bool StartGamePrefix(MainSceneScript __instance)
        {
            try
            {
                var conn = Plugin.Instance != null ? Plugin.Instance.Connection : null;
                if (conn == null || !conn.IsConnected)
                {
                    ToastOverlay.Show("Connect to an Archipelago server before starting a game", false);
                    Plugin.Log("Start Game blocked: not connected to an AP server");
                    return false;
                }

                var sm = SaveManager.savemanager;
                if (sm == null)
                {
                    Plugin.Log("Start Game: SaveManager not initialized; falling back to vanilla");
                    return true;
                }

                string saveFile;
                int slotIndex;
                if (TryFindNewestSlotSave(SaveRoute.RoutedBase, out saveFile, out slotIndex))
                {
                    try
                    {
                        LoadSlotSave(__instance, sm, saveFile, slotIndex);
                        Plugin.Log("Start Game: loaded save " + Path.GetFileName(saveFile) + " for the current identity");
                        return false;
                    }
                    catch (Exception ex)
                    {
                        Plugin.Log("Start Game: loading " + saveFile + " failed, starting a new save instead: " + ex.Message);
                    }
                }

                StartNewSave(__instance, sm);
                Plugin.Log("Start Game: no existing save for this identity; started a new run");
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Log("Start Game gate failed; falling back to vanilla behavior: " + ex);
                return true;
            }
        }

        private static bool TryFindNewestSlotSave(string dir, out string saveFile, out int slotIndex)
        {
            saveFile = null;
            slotIndex = -1;
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;

            DateTime bestTime = DateTime.MinValue;
            foreach (var file in Directory.GetFiles(dir, "Save?.sav"))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (name.Length != 6 || !name.StartsWith("Save", StringComparison.Ordinal)) continue;
                char c = name[4];
                if (c < '1' || c > '3') continue;

                DateTime t = File.GetLastWriteTimeUtc(file);
                if (t > bestTime)
                {
                    bestTime = t;
                    saveFile = file;
                    slotIndex = c - '1'; 
                }
            }
            return saveFile != null;
        }

        private static void LoadSlotSave(MainSceneScript main, SaveManager sm, string saveFile, int slotIndex)
        {
            string slotName = "Save" + (slotIndex + 1);

            sm.SetDataPath_Steam_XML(saveFile);
            sm.SetDataPath_Steam_XML_BackUp(Path.Combine(SaveRoute.RoutedBase, slotName + "BackUp", slotName + "BackUp"));
            sm.TempSave = new TempSaveData();
            SaveManager.DeleteOneSave();

            if (SaveManager.NowSaveSlot == null) SaveManager.NowSaveSlot = new SaveSlotData();
            SaveManager.NowSaveSlot.SaveSlotNum = slotIndex;
            sm.SaveSlotSave(SaveManager.NowSaveSlot);

            SaveManager.NowData = sm.XMLDeserialize(saveFile);
            CharacterLock.StripNonApFromSavePool();
            GameHooks.StripNonApLabSkillsFromNowData();
            GameHooks.ApplyUnlockedLabSkillsToNowData();
            GameHooks.MarkAllTutorialsDone();
            SaveManager.NowSaveSlot.SaveOptionData();
            main.StartFunc();
        }

        private static void StartNewSave(MainSceneScript main, SaveManager sm)
        {
            int slotIndex = SaveManager.NowSaveSlot != null ? SaveManager.NowSaveSlot.SaveSlotNum : 0;
            if (slotIndex < 0 || slotIndex > 2) slotIndex = 0;
            string slotName = "Save" + (slotIndex + 1);

            sm.SetDataPath_Steam_XML(Path.Combine(SaveRoute.RoutedBase, slotName + ".sav"));
            sm.SetDataPath_Steam_XML_BackUp(Path.Combine(SaveRoute.RoutedBase, slotName + "BackUp", slotName + "BackUp"));
            sm.TempSave = new TempSaveData();
            SaveManager.DeleteOneSave();

            if (SaveManager.NowSaveSlot == null) SaveManager.NowSaveSlot = new SaveSlotData();
            SaveManager.NowSaveSlot.SaveSlotNum = slotIndex;
            sm.SaveSlotSave(SaveManager.NowSaveSlot);

            SaveManager.NowData = new NewSaveData();
            SaveManager.NowData.SaveInit();
            CharacterLock.StripNonApFromSavePool();
            GameHooks.ApplyUnlockedLabSkillsToNowData();
            GameHooks.MarkAllTutorialsDone();
            MarkForgottenKingDefeated();
            MarkProgramMasterDefeated();
            SkipIntroForNewSave();
            SaveManager.NowSaveSlot.SaveOptionData();
            main.StartFunc();
        }

        private static void MarkForgottenKingDefeated()
        {
            var data = SaveManager.NowData;
            if (data == null) return;

            if (data.statistics != null)
            {
                GameHooks.InSaveMigration = true; 
                try
                {
                    data.statistics.BossKIllAdd("Queue_S4_King");
                }
                finally
                {
                    GameHooks.InSaveMigration = false;
                }
            }
        }

        private static void MarkProgramMasterDefeated()
        {
            var data = SaveManager.NowData;
            if (data == null || data.statistics == null) return;

            GameHooks.InSaveMigration = true; 
            try
            {
                data.statistics.BossKIllAdd("LastBoss_MasterBattle_1");
                data.statistics.BossKIllAdd("LastBoss_MasterBattle_2_StoryOnly");
            }
            finally
            {
                GameHooks.InSaveMigration = false;
            }
        }

        private static void SkipIntroForNewSave()
        {
            var data = SaveManager.NowData;
            if (data != null)
            {
                data.IntrolEnd = true;
            }
        }
    }
}
