using System;
using System.IO;
using ChronoArkAP.AP;
using ChronoArkAP.Bridge;
using ChronoArkMod;
using ChronoArkMod.ModData;
using ChronoArkMod.ModData.Settings;
using ChronoArkMod.Plugin;
using HarmonyLib;
using UnityEngine;

namespace ChronoArkAP
{
    [PluginConfig("Chrono Arkipelago", "ChronoArkAP", "0.1.0")]
    public class Plugin : ChronoArkPlugin
    {
        internal new const string ModId = "ChronoArkAP";

        private const string KeyHost = "ap_host";
        private const string KeyPort = "ap_port";
        private const string KeySlot = "ap_slot";
        private const string KeyPassword = "ap_password";

        private Harmony _harmony;
        private APConnection _connection;
        private GameObject _pumpGo;

        internal static Plugin Instance;
        internal static volatile bool IsQuitting;

        public override void Initialize()
        {
            Log("ChronoArkAP initializing");
            Instance = this;

            APTables.Load();

            _harmony = new Harmony(GetGuid());
            GameHooks.Install(_harmony);
            ModUIHooks.Install(_harmony);
            SaveRoute.Install(_harmony);
            ReplacementPatches.Install(_harmony);
            Traps.LucyCloneAssetBridge.Register();

            _connection = new APConnection();
            _connection.OnConnectionStatus += (ok, msg) =>
            {
                if (IsQuitting) return;
                ToastOverlay.Show(msg, ok);
                ModUIHooks.SetConnectCaption(ok ? "Connected" : "Connect");
            };
            ApplySettings();
            ItemBridge.Bind(_connection);
            if (string.Equals(Environment.GetEnvironmentVariable("CHRONOARKAP_AUTOCONNECT"), "1", StringComparison.Ordinal))
            {
                Log("CHRONOARKAP_AUTOCONNECT=1; connecting on startup");
                ConnectNow();
            }

            AttachPump();

            Application.quitting += HandleQuitting;
            TouchShutdownLog();
        }

        private static void HandleQuitting()
        {
            IsQuitting = true;
            try { SaveStore.Flush(); } catch { }
        }

        internal static void TouchShutdownLog()
        {
            try
            {
                string dir = SaveRoute.RoutedBase;
                if (string.IsNullOrEmpty(dir)) return;
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "output_log.txt");
                if (!File.Exists(path))
                {
                    using (File.Create(path)) { }
                    Log($"touched empty output_log.txt in {dir}");
                }
            }
            catch (Exception ex)
            {
                Log($"output_log.txt touch failed: {ex.Message}");
            }
        }

        public override void Dispose()
        {
            Log("ChronoArkAP shutting down");
            try { _connection?.Stop(); } catch { }
            try { SaveStore.Flush(); } catch { }
            try { SaveStore.RestoreHidden(); } catch { }
            try { _harmony?.UnpatchAll(_harmony.Id); } catch { }
            try { Traps.LucyCloneAssetBridge.Unregister(); } catch { }
            Instance = null;
            try
            {
                if (_pumpGo != null) UnityEngine.Object.Destroy(_pumpGo);
            }
            catch { }
        }

        public override void OnModSettingUpdate()
        {
            try
            {
                Log("settings updated; re-applying connection options");
                ApplySettings();
            }
            catch (Exception ex)
            {
                Log($"OnModSettingUpdate failed: {ex}");
            }
        }

        private void ApplySettings()
        {
            var info = ModManager.getModInfo(ModId);

            string host = GetStringSetting(info, KeyHost, "localhost");
            int port = GetIntSetting(info, KeyPort, 38281);
            string slot = GetStringSetting(info, KeySlot, "Player");
            string password = GetStringSetting(info, KeyPassword, "");

            host = host?.Trim() ?? "";
            string scheme = null;
            if (host.StartsWith("ws://", StringComparison.OrdinalIgnoreCase))
            {
                scheme = "ws://";
                host = host.Substring(5);
            }
            else if (host.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
            {
                scheme = "wss://";
                host = host.Substring(6);
            }
            host = host.TrimEnd('/');

            if (_connection == null) return;
            _connection.Url = scheme == null ? $"{host}:{port}" : $"{scheme}{host}:{port}";
            _connection.SlotName = string.IsNullOrEmpty(slot) ? "Player" : slot;
            _connection.Password = password ?? "";
            string pwLabel = _connection.Password.Length > 0 ? "(set)" : "(none)";
            Log($"AP connection: url={_connection.Url} slot={_connection.SlotName} password={pwLabel}");
        }

        private static string GetStringSetting(ModInfo info, string key, string fallback)
        {
            try
            {
                var entry = info?.GetSetting<InputFieldSetting>(key);
                if (entry != null && !string.IsNullOrEmpty(entry.Value)) return entry.Value;
            }
            catch (Exception ex)
            {
                Log($"setting read failed ({key}): {ex.Message}");
            }
            return fallback;
        }

        private static int GetIntSetting(ModInfo info, string key, int fallback)
        {
            try
            {
                var entry = info?.GetSetting<InputFieldSetting_Int>(key);
                if (entry != null) return entry.Value;
            }
            catch (Exception ex)
            {
                Log($"setting read failed ({key}): {ex.Message}");
            }
            return fallback;
        }

        private void AttachPump()
        {
            _pumpGo = new GameObject("ChronoArkAP_Overlay");
            _pumpGo.transform.SetParent(null);
            UnityEngine.Object.DontDestroyOnLoad(_pumpGo);
            _pumpGo.AddComponent<MainThreadPump>();
            _pumpGo.AddComponent<ToastOverlay>();
            _pumpGo.AddComponent<TitleConnectOverlay>();
            _pumpGo.AddComponent<APDrawerUI>();
        }

        internal APConnection Connection => _connection;

        internal void ConnectNow()
        {
            try
            {
                Log("connect button pressed");
                ModUIHooks.SetConnectCaption("Connecting...");
                ApplySettings();
                _connection?.Start();
            }
            catch (Exception ex)
            {
                Log($"ConnectNow failed: {ex}");
                ModUIHooks.SetConnectCaption("Connect");
                ToastOverlay.Show($"Connect failed: {ex.Message}", false);
            }
        }

        internal void DisconnectNow()
        {
            try
            {
                if (IsQuitting) return;
                Log("disconnect button pressed");
                bool wasConnected = _connection != null && _connection.IsConnected;
                _connection?.Stop();
                SaveStore.Flush();
                ModUIHooks.SetConnectCaption("Connect");
                if (wasConnected) ToastOverlay.Show("Disconnected from Archipelago", true);
            }
            catch (Exception ex)
            {
                Log($"DisconnectNow failed: {ex}");
                ToastOverlay.Show($"Disconnect failed: {ex.Message}", false);
            }
        }

        internal static void Log(string message) => Debug.Log($"[ChronoArkAP] {message}");
    }
}
