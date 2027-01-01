using System;
using System.IO;
using HarmonyLib;

namespace ChronoArkAP.Bridge
{
    internal static class GameStartGate
    {
        internal static void Install(Harmony harmony)
        {
            var target = AccessTools.Method(typeof(MainSceneScript), nameof(MainSceneScript.GameStart), Type.EmptyTypes);
            if (target == null)
            {
                Plugin.Log("failed to patch MainSceneScript.GameStart()");
                return;
            }

            harmony.Patch(target, prefix: new HarmonyMethod(typeof(GameStartGate), nameof(StartGamePrefix)));
            Plugin.Log("patched MainSceneScript.GameStart (Start Game gate)");
        }

        internal static bool StartGamePrefix(MainSceneScript __instance)
        {
            try
            {
                var conn = Plugin.Instance?.Connection;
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

                if (TryFindNewestSlotSave(SaveRoute.RoutedBase, out string saveFile, out int slotIndex))
                {
                    try
                    {
                        LoadSlotSave(__instance, sm, saveFile, slotIndex);
                        Plugin.Log($"Start Game: loaded save {Path.GetFileName(saveFile)} for the current identity");
                        return false;
                    }
                    catch (Exception ex)
                    {
                        Plugin.Log($"Start Game: loading {saveFile} failed, starting a new save instead: {ex.Message}");
                    }
                }

                StartNewSave(__instance, sm);
                Plugin.Log("Start Game: no existing save for this identity; started a new run");
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Log($"Start Game gate failed; falling back to vanilla behavior: {ex}");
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
                if (name.Length != 5 || !name.StartsWith("Save", StringComparison.Ordinal)) continue;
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
            string slotName = $"Save{slotIndex + 1}";

            WorldFlagManager.SuppressUnlockPopups = true;
            try
            {
                sm.SetDataPath_Steam_XML(saveFile);
                sm.SetDataPath_Steam_XML_BackUp(Path.Combine(SaveRoute.RoutedBase, $"{slotName}BackUp", $"{slotName}BackUp"));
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
                WorldFlagManager.SyncNowData();
                SaveManager.NowSaveSlot.SaveOptionData();
                main.StartFunc();
            }
            finally
            {
                WorldFlagManager.SuppressUnlockPopups = false;
            }
        }

        private static void StartNewSave(MainSceneScript main, SaveManager sm)
        {
            int slotIndex = SaveManager.NowSaveSlot?.SaveSlotNum ?? 0;
            if (slotIndex < 0 || slotIndex > 2) slotIndex = 0;
            string slotName = $"Save{slotIndex + 1}";

            sm.SetDataPath_Steam_XML(Path.Combine(SaveRoute.RoutedBase, $"{slotName}.sav"));
            sm.SetDataPath_Steam_XML_BackUp(Path.Combine(SaveRoute.RoutedBase, $"{slotName}BackUp", $"{slotName}BackUp"));
            sm.TempSave = new TempSaveData();
            SaveManager.DeleteOneSave();

            if (SaveManager.NowSaveSlot == null) SaveManager.NowSaveSlot = new SaveSlotData();
            SaveManager.NowSaveSlot.SaveSlotNum = slotIndex;
            sm.SaveSlotSave(SaveManager.NowSaveSlot);

            WorldFlagManager.SuppressUnlockPopups = true;
            try
            {
                SaveManager.NowData = new NewSaveData();
                SaveManager.NowData.SaveInit();
                CharacterLock.StripNonApFromSavePool();
                GameHooks.ApplyUnlockedLabSkillsToNowData();
                GameHooks.MarkAllTutorialsDone();
                WorldFlagManager.SyncNowData();
                SaveManager.NowSaveSlot.SaveOptionData();
                main.StartFunc();
            }
            finally
            {
                WorldFlagManager.SuppressUnlockPopups = false;
            }
        }
    }
}
