using System;
using ChronoArkMod;
using ChronoArkMod.ModData;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ChronoArkAP.Bridge
{
    internal static class ModUIHooks
    {
        private static GameObject _connectRow;
        private static GameObject _disconnectRow;
        private static TMP_Text _connectCaption;

        private static volatile string _pendingCaption;

        public static void Install(Harmony harmony)
        {
            var target = AccessTools.Method(typeof(ModUI), "UpdateSettings", new[] { typeof(ModInfo) }); // private in game assembly
            if (target == null)
            {
                Plugin.Log("failed to patch ModUI.UpdateSettings(ModInfo)");
                return;
            }
            harmony.Patch(target, postfix: new HarmonyMethod(typeof(ModUIHooks), nameof(UpdateSettingsPostfix)));
            Plugin.Log("patched ModUI.UpdateSettings (Connect button)");
        }

        internal static void SetConnectCaption(string text) => _pendingCaption = text;

        internal static void Pump()
        {
            var text = _pendingCaption;
            if (text == null) return;
            _pendingCaption = null;
            if (_connectCaption != null) _connectCaption.text = text;
        }

        public static void UpdateSettingsPostfix(ModUI __instance, ModInfo modInfo)
        {
            try
            {
                if (_connectRow != null) UnityEngine.Object.Destroy(_connectRow);
                if (_disconnectRow != null) UnityEngine.Object.Destroy(_disconnectRow);
                _connectRow = null;
                _disconnectRow = null;
                _connectCaption = null;
                if (modInfo == null || modInfo.id != Plugin.ModId) return;
                if (__instance.SettingsHolder == null) return;
                var scroll = __instance.SettingsHolder.GetComponent<ScrollRect>();
                if (scroll == null || scroll.content == null) return;

                _connectRow = BuildButtonRow(__instance, "Connect",
                    "Connect to the Archipelago server configured above",
                    () => Plugin.Instance?.ConnectNow(), out TMP_Text caption);
                _connectCaption = caption;
                if (_connectCaption != null)
                {
                    var conn = Plugin.Instance?.Connection;
                    _connectCaption.text = conn != null && conn.IsConnected ? "Connected" : "Connect";
                }

                _disconnectRow = BuildButtonRow(__instance, "Disconnect",
                    "Disconnect from the Archipelago server",
                    () => Plugin.Instance?.DisconnectNow(), out _);
            }
            catch (Exception ex)
            {
                Plugin.Log($"failed to add connect buttons: {ex}");
            }
        }

        private static GameObject BuildButtonRow(ModUI ui,
            string caption, string tooltip, Action onClick, out TMP_Text captionText)
        {
            GameObject row = ui.ModPanel_SettingEntry_InputField_Prefab != null
                ? UnityEngine.Object.Instantiate(ui.ModPanel_SettingEntry_InputField_Prefab)
                : new GameObject("ChronoArkAP_Row");
            row.name = "ChronoArkAP_Row";
            row.SetActive(true);

            var input = row.GetComponent<TMP_InputField>();
            captionText = null;
            if (input != null)
            {
                captionText = input.placeholder as TMP_Text;
                UnityEngine.Object.DestroyImmediate(input);
            }

            var img = row.GetComponent<Image>() ?? row.AddComponent<Image>();
            var button = row.AddComponent<Button>();
            button.targetGraphic = img;
            button.transition = Selectable.Transition.ColorTint;
            button.onClick.AddListener(() => onClick());

            foreach (var g in row.GetComponentsInChildren<Graphic>(true))
            {
                if (g != img) g.raycastTarget = false;
            }

            if (row.transform.childCount > 0)
            {
                var label = row.transform.GetChild(0).GetComponent<TMP_Text>();
                if (label != null && label != captionText) label.text = "";
                var st = row.transform.GetChild(0).GetComponent<SimpleTooltip>();
                if (st != null) st.TooltipString = tooltip;
            }

            if (captionText != null)
            {
                captionText.text = caption;
                captionText.alignment = TextAlignmentOptions.Center;
                captionText.color = Color.white;
            }

            row.transform.SetParent(ui.SettingsHolder.GetComponent<ScrollRect>().content, false);
            row.transform.SetAsLastSibling();
            row.transform.localScale = Vector3.one;
            return row;
        }
    }
}
