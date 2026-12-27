using System;
using ChronoArkAP.AP;
using ChronoArkMod;
using ChronoArkMod.ModData.Settings;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ChronoArkAP.Bridge
{
    internal class TitleConnectOverlay : MonoBehaviour
    {
        private const string KeyHost = "ap_host";
        private const string KeyPort = "ap_port";
        private const string KeySlot = "ap_slot";
        private const string KeyPassword = "ap_password";

        private const string TitleSceneName = "Main";

        private string _host = "localhost";
        private string _portText = "38281";
        private string _slot = "";
        private string _password = "";

        private bool _visible;
        private bool _manuallyClosed;     
        private string _lastSceneName;    
        private bool _loadedFromSettings;

        private void Awake()
        {
            try
            {
                SceneManager.sceneLoaded += OnSceneLoaded;
            }
            catch (Exception ex)
            {
                Plugin.Log("overlay: sceneLoaded hook failed: " + ex.Message);
            }
        }

        private void OnDestroy()
        {
            try
            {
                SceneManager.sceneLoaded -= OnSceneLoaded;
            }
            catch {  }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            Plugin.Log("scene loaded: " + scene.name + " (mode=" + mode + ")");
            _manuallyClosed = false; 
        }

        private void Update()
        {
            try
            {
                string active = SceneManager.GetActiveScene().name;
                if (!string.Equals(active, _lastSceneName, StringComparison.Ordinal))
                {
                    Plugin.Log("active scene: '" + active + "' (was '" + _lastSceneName + "')");
                    _lastSceneName = active;
                }

                bool onTitle = string.Equals(active, TitleSceneName, StringComparison.OrdinalIgnoreCase);
                bool connected = IsConnected();
                bool want = onTitle && !connected && !_manuallyClosed;
                if (want != _visible)
                {
                    _visible = want;
                    Plugin.Log("title connect overlay visible=" + want +
                              " (titleScene=" + onTitle + ", connected=" + connected + ")");
                    if (want) _loadedFromSettings = false;
                }
                if (_visible && !_loadedFromSettings) LoadFromSettings();
            }
            catch (Exception ex)
            {
                Plugin.Log("overlay update failed: " + ex);
            }
        }

        private static bool IsConnected()
        {
            var plugin = Plugin.Instance;
            return plugin != null && plugin.Connection != null && plugin.Connection.IsConnected;
        }

        private void LoadFromSettings()
        {
            _loadedFromSettings = true;
            try
            {
                var info = ModManager.getModInfo(Plugin.ModId);
                var host = Entry(info, KeyHost);
                if (host != null && !string.IsNullOrEmpty(host.Value)) _host = host.Value;
                var port = EntryInt(info, KeyPort);
                if (port != null) _portText = port.Value.ToString();
                var slot = Entry(info, KeySlot);
                if (slot != null) _slot = slot.Value ?? "";
                var pw = Entry(info, KeyPassword);
                if (pw != null) _password = pw.Value ?? "";
            }
            catch (Exception ex)
            {
                Plugin.Log("overlay: load settings failed: " + ex.Message);
            }
        }

        private static InputFieldSetting Entry(ChronoArkMod.ModData.ModInfo info, string key)
        {
            try { return info?.GetSetting<InputFieldSetting>(key); }
            catch { return null; }
        }

        private static InputFieldSetting_Int EntryInt(ChronoArkMod.ModData.ModInfo info, string key)
        {
            try { return info?.GetSetting<InputFieldSetting_Int>(key); }
            catch { return null; }
        }

        private void OnGUI()
        {
            if (!_visible) return;

            const float w = 330f, h = 268f, margin = 16f;
            var rect = new Rect(Screen.width - w - margin, margin, w, h);

            var boxStyle = new GUIStyle(GUI.skin.box) { padding = new RectOffset(14, 14, 10, 10) };
            GUI.Box(rect, GUIContent.none, boxStyle);

            var titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 18,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            GUI.Label(new Rect(rect.x + 10, rect.y + 6, w - 60, 26), "Archipelago Connection", titleStyle);

            if (GUI.Button(new Rect(rect.x + w - 34, rect.y + 6, 28, 24), "X"))
            {
                _manuallyClosed = true;
                _visible = false;
                SaveSettingsToEntries();
            }

            const float labelW = 78f;
            const float fieldX = labelW + 8f;
            const float fieldW = w - fieldX - 24f;
            float y = rect.y + 36f;
            const float rowH = 28f;

            GUI.Label(new Rect(rect.x + 12, y + 4, labelW, 22), "Host");
            var newHost = GUI.TextField(new Rect(rect.x + fieldX, y, fieldW, 24), _host ?? "");
            if (newHost != _host) { _host = newHost; SyncEntry(KeyHost, _host); }
            y += rowH;

            GUI.Label(new Rect(rect.x + 12, y + 4, labelW, 22), "Port");
            var newPort = GUI.TextField(new Rect(rect.x + fieldX, y, fieldW, 24), _portText ?? "");
            if (newPort != _portText)
            {
                _portText = newPort;
                int parsed;
                if (int.TryParse(_portText, out parsed) && parsed > 0 && parsed <= 65535)
                    SyncEntryInt(KeyPort, parsed);
            }
            y += rowH;

            GUI.Label(new Rect(rect.x + 12, y + 4, labelW, 22), "Slot");
            var newSlot = GUI.TextField(new Rect(rect.x + fieldX, y, fieldW, 24), _slot ?? "");
            if (newSlot != _slot) { _slot = newSlot; SyncEntry(KeySlot, _slot); }
            y += rowH;

            GUI.Label(new Rect(rect.x + 12, y + 4, labelW, 22), "Password");
            var newPassword = GUI.PasswordField(new Rect(rect.x + fieldX, y, fieldW, 24), _password ?? "", '*');
            if (newPassword != _password) { _password = newPassword; SyncEntry(KeyPassword, _password); }
            y += rowH;

            y += 6f;

            bool connected = IsConnected();
            var statusStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                normal = { textColor = connected ? new Color(0.55f, 1f, 0.55f) : new Color(0.8f, 0.8f, 0.8f) }
            };
            GUI.Label(new Rect(rect.x + 12, y, w - 24, 20),
                      connected ? "Status: connected" : "Status: not connected", statusStyle);
            y += 26f;

            float btnW = (w - 24f - 10f) / 2f;
            if (GUI.Button(new Rect(rect.x + 12, y, btnW, 30), connected ? "Reconnect" : "Connect"))
            {
                SaveSettingsToEntries();
                var plugin = Plugin.Instance;
                if (plugin != null) plugin.ConnectNow();
            }
            if (GUI.Button(new Rect(rect.x + 12 + btnW + 10f, y, btnW, 30), "Disconnect"))
            {
                var plugin = Plugin.Instance;
                if (plugin != null) plugin.DisconnectNow();
            }
        }

        private static void SyncEntry(string key, string value)
        {
            try
            {
                var entry = Entry(ModManager.getModInfo(Plugin.ModId), key);
                if (entry != null) entry.Value = value ?? "";
            }
            catch (Exception ex)
            {
                Plugin.Log("overlay: write setting failed (" + key + "): " + ex.Message);
            }
        }

        private static void SyncEntryInt(string key, int value)
        {
            try
            {
                var entry = EntryInt(ModManager.getModInfo(Plugin.ModId), key);
                if (entry != null) entry.Value = value;
            }
            catch (Exception ex)
            {
                Plugin.Log("overlay: write setting failed (" + key + "): " + ex.Message);
            }
        }

        private void SaveSettingsToEntries()
        {
            try
            {
                var info = ModManager.getModInfo(Plugin.ModId);
                if (info != null) info.SaveSetting();
            }
            catch (Exception ex)
            {
                Plugin.Log("overlay: SaveSetting failed: " + ex.Message);
            }
        }
    }
}
