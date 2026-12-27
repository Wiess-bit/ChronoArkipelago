using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using ChronoArkAP.AP;

namespace ChronoArkAP.Bridge
{
    internal static class SaveRoute
    {
        private static readonly string[] RedirectedRootTypes =
        {
            "SaveManager",
            "SaveLoadUI",
            "UI_DebugLoadWindow",
        };

        private const string GameAssemblyName = "Assembly-CSharp";

        private static string _vanillaBase;    
        private static string _gameSaveBase;   
        private static string _routedBase;     
        private static string _lastIdentityKey;
        private static readonly List<string> _knownBases = new List<string>();
        private static bool _enabled;

        internal static string GameSaveBase => _gameSaveBase;

        internal static string RoutedBase => _routedBase;

        internal static void Install(Harmony harmony)
        {
            try
            {
                _vanillaBase = Application.persistentDataPath;
                _gameSaveBase = Path.Combine(_vanillaBase, "Mod", "ChronoArkAP", "GameSaves");
                Directory.CreateDirectory(_gameSaveBase);
                _routedBase = _gameSaveBase;
                _knownBases.Add(_vanillaBase);
                _knownBases.Add(_gameSaveBase);

                var getter = typeof(Application).GetProperty(
                    "persistentDataPath", BindingFlags.Public | BindingFlags.Static)?.GetGetMethod();
                if (getter == null)
                {
                    Plugin.Log("WARN: Application.persistentDataPath getter not found; game saves stay in the vanilla folder");
                    return;
                }

                _enabled = true;
                harmony.Patch(getter, transpiler: new HarmonyMethod(typeof(SaveRoute), nameof(PersistentDataPathTranspiler)));
                Plugin.Log("SaveRoute installed: game saves -> " + _gameSaveBase);

                TryCopyVanillaSettings(_gameSaveBase);

                FixSaveManagerFields();
            }
            catch (Exception ex)
            {
                _enabled = false;
                Plugin.Log("WARN: SaveRoute install failed, game saves stay in the vanilla folder: " + ex);
            }
        }

        internal static void SyncIdentity()
        {
            string key = SaveStore.CurrentIdentityKey;
            if (string.Equals(key, _lastIdentityKey, StringComparison.Ordinal)) return;
            _lastIdentityKey = key;

            try
            {
                string newBase = string.IsNullOrEmpty(key) ? _gameSaveBase : Path.Combine(_gameSaveBase, key);
                Directory.CreateDirectory(newBase);
                MirrorBackUpFolders(newBase);
                AddKnownBase(newBase);
                _routedBase = newBase;
                TryCopyVanillaSettings(newBase);
                Plugin.Log("SaveRoute: save identity -> " + key + ", game saves -> " + newBase);

                if (SaveManager.savemanager != null) FixSaveManagerFields();

                Plugin.TouchShutdownLog();
            }
            catch (Exception ex)
            {
                Plugin.Log("SaveRoute identity sync failed: " + ex.Message);
            }
        }

        private static void AddKnownBase(string b)
        {
            if (string.IsNullOrEmpty(b)) return;
            foreach (var known in _knownBases)
                if (string.Equals(known, b, StringComparison.Ordinal)) return;
            _knownBases.Add(b);
        }

        private static void MirrorBackUpFolders(string destDir)
        {
            try
            {
                bool foundAny = false;
                foreach (var dir in Directory.GetDirectories(_vanillaBase))
                {
                    var name = Path.GetFileName(dir);
                    if (!name.EndsWith("BackUp", StringComparison.OrdinalIgnoreCase)) continue;
                    foundAny = true;
                    Directory.CreateDirectory(Path.Combine(destDir, name));
                }
                if (!foundAny)
                {
                    for (int i = 1; i <= 3; i++)
                        Directory.CreateDirectory(Path.Combine(destDir, "Save" + i + "BackUp"));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log("SaveRoute: backup folder mirror failed: " + ex.Message);
            }
        }

        private static void TryCopyVanillaSettings(string destDir)
        {
            try
            {
                string vanillaSlot = Path.Combine(_vanillaBase, "SaveSlot.sav");
                string destSlot = Path.Combine(destDir, "SaveSlot.sav");
                if (File.Exists(vanillaSlot) && !File.Exists(destSlot))
                {
                    File.Copy(vanillaSlot, destSlot);
                    Plugin.Log("SaveRoute: copied vanilla settings config (SaveSlot.sav) -> " + destDir);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log("SaveRoute: vanilla settings copy failed: " + ex.Message);
            }
        }

        public static IEnumerable<CodeInstruction> PersistentDataPathTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            var redirect = typeof(SaveRoute).GetMethod(
                nameof(GetRedirectedPath), BindingFlags.Public | BindingFlags.Static);
            return new List<CodeInstruction>
            {
                new CodeInstruction(OpCodes.Call, redirect),
                new CodeInstruction(OpCodes.Ret),
            };
        }

        public static string GetRedirectedPath()
        {
            try
            {
                if (_enabled && IsSaveCaller())
                {
                    return _routedBase;
                }
            }
            catch
            {
            }
            return _vanillaBase;
        }

        private static bool IsSaveCaller()
        {
            var trace = new StackTrace(false);
            for (int i = 0; i < trace.FrameCount; i++)
            {
                var method = trace.GetFrame(i)?.GetMethod();
                var type = method?.DeclaringType;
                if (type == null) continue;
                if (type.Assembly.GetName().Name != GameAssemblyName) continue;

                var fullName = type.FullName;
                int plus = fullName.IndexOf('+');
                var root = plus >= 0 ? fullName.Substring(0, plus) : fullName;
                foreach (var allowed in RedirectedRootTypes)
                {
                    if (root == allowed) return true;
                }
                return false;
            }
            return false;
        }

        private static void FixSaveManagerFields()
        {
            try
            {
                var inst = SaveManager.savemanager;
                if (inst == null) return;

                var t = typeof(SaveManager);
                string[] names =
                {
                    "DataPath_Steam",
                    "DataPath2_Steam",
                    "HopeModeDataPath_Steam",
                    "DataPath_Steam_XML",
                    "DataPath_Steam_XML_BackUp",
                    "DataPath_SaveSlot_XML",
                };

                bool changed = false;
                foreach (var name in names)
                {
                    var f = t.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    if (f == null) continue;
                    var val = f.GetValue(inst) as string;
                    if (string.IsNullOrEmpty(val)) continue;

                    string best = null;
                    foreach (var known in _knownBases)
                    {
                        if (string.IsNullOrEmpty(known)) continue;
                        if (!val.StartsWith(known, StringComparison.Ordinal)) continue;
                        if (best == null || known.Length > best.Length) best = known;
                    }
                    if (best == null) continue;
                    if (string.Equals(best, _routedBase, StringComparison.Ordinal)) continue;

                    f.SetValue(inst, _routedBase + val.Substring(best.Length));
                    changed = true;
                }

                if (changed) Plugin.Log("SaveRoute: rewrote SaveManager path fields to " + _routedBase);
            }
            catch (Exception ex)
            {
                Plugin.Log("SaveRoute field fix failed: " + ex.Message);
            }
        }
    }
}
