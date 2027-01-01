using System;
using System.Collections.Generic;
using ChronoArkAP.AP;
using ChronoArkAP.Bridge;
using UnityEngine;
using UnityEngine.UI;

namespace ChronoArkAP.UI
{
    internal sealed class APDrawerShopTab : IDrawerTab
    {
        private static readonly string[] _rowOrder =
        {
            SaveStore.UpgradeUnlockConsumables,
            SaveStore.UpgradeUnlockSkillBooks,
            SaveStore.UpgradeSoulStones,
            SaveStore.UpgradeGold,
            SaveStore.UpgradeStoragePicks
        };

        private readonly Action _onChanged;
        private readonly List<Text> _rowLabels = new List<Text>();
        private readonly List<Button> _rowButtons = new List<Button>();
        private GameObject _root;

        internal APDrawerShopTab(Action onChanged) => _onChanged = onChanged;

        public string Title => "Shop";

        public void EnsureRoot(Transform parent)
        {
            if (_root != null) return;

            var go = new GameObject("DrawerTab_Shop", typeof(RectTransform));
            _root = go;
            var rect = go.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            UIBuilder.Stretch(rect);

            var layout = _root.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 8f;
            layout.padding = new RectOffset(12, 12, 8, 8);
            layout.childControlWidth = true;
            layout.childControlHeight = false;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            layout.childAlignment = TextAnchor.UpperCenter;

            for (int i = 0; i < _rowOrder.Length; i++)
            {
                string key = _rowOrder[i];
                var rowGo = new GameObject($"Row_{key}", typeof(RectTransform));
                rowGo.transform.SetParent(_root.transform, false);

                var rowLayout = rowGo.AddComponent<HorizontalLayoutGroup>();
                rowLayout.spacing = 8f;
                rowLayout.padding = new RectOffset(0, 16, 0, 0);
                rowLayout.childControlWidth = true;
                rowLayout.childControlHeight = true;
                rowLayout.childForceExpandWidth = false;
                rowLayout.childForceExpandHeight = false;
                rowLayout.childAlignment = TextAnchor.MiddleLeft;

                var rowEl = rowGo.AddComponent<LayoutElement>();
                rowEl.preferredHeight = 72f;
                rowEl.flexibleHeight = 0f;

                var label = UIBuilder.CreateLabel(rowGo.transform, "Label", 15, Color.white, TextAnchor.MiddleLeft);
                var labelEl = label.gameObject.AddComponent<LayoutElement>();
                labelEl.preferredWidth = 480f;
                labelEl.flexibleWidth = 1f;
                labelEl.preferredHeight = 36f;
                labelEl.flexibleHeight = 0f;
                _rowLabels.Add(label);

                string buyKey = key;
                var button = UIBuilder.CreateButton(rowGo.transform, "Buy", "", 14, () => BuyUpgrade(buyKey));
                var buttonEl = button.gameObject.AddComponent<LayoutElement>();
                buttonEl.preferredWidth = 140f;
                buttonEl.flexibleWidth = 0f;
                buttonEl.preferredHeight = 36f;
                buttonEl.flexibleHeight = 0f;
                UIBuilder.Frame(button.GetComponent<RectTransform>(), new Color(0.5f, 0.56f, 0.7f, 0.9f), 1f);
                _rowButtons.Add(button);
            }

            Invalidate();
        }

        public void SetActive(bool active)
        {
            if (_root != null) _root.SetActive(active);
            if (active) Invalidate();
        }

        public void Invalidate()
        {
            if (_root == null) return;

            int dolls = SaveStore.LucyDolls;

            for (int i = 0; i < _rowOrder.Length && i < _rowLabels.Count; i++)
            {
                string key = _rowOrder[i];
                int next = SaveStore.GetNextUpgradeCost(key);
                int tier = SaveStore.GetUpgradeTier(key);
                int max = SaveStore.GetUpgradeMax(key);

                _rowLabels[i].text = $"{DisplayName(key)}  |  Tier {tier} / {max}  |  {EffectText(key)}";

                if (i < _rowButtons.Count)
                {
                    var button = _rowButtons[i];
                    button.interactable = next >= 0;
                    var buttonLabel = button.GetComponentInChildren<Text>(true);
                    if (buttonLabel != null)
                        buttonLabel.text = next >= 0 ? $"Buy ({next})" : "MAXED";

                    if (button.targetGraphic is Image buttonImage)
                    {
                        bool affordable = next >= 0 && dolls >= next;
                        buttonImage.color = affordable
                            ? new Color(0.18f, 0.22f, 0.32f, 0.95f)
                            : new Color(0.3f, 0.3f, 0.33f, 0.9f);
                    }
                }
            }
        }

        private void BuyUpgrade(string key)
        {
            int next = SaveStore.GetNextUpgradeCost(key);
            if (next < 0)
            {
                ToastOverlay.Show($"{DisplayName(key)} is already maxed.", false);
                return;
            }

            if (SaveStore.TryBuyUpgrade(key))
            {
                int tier = SaveStore.GetUpgradeTier(key);
                ToastOverlay.Show($"{DisplayName(key)} | tier {tier} / {SaveStore.GetUpgradeMax(key)} | {EffectText(key)}", true);
                _onChanged?.Invoke();
                Invalidate();
            }
            else
            {
                ToastOverlay.Show($"Not enough Lucy Dolls for {DisplayName(key)} (next tier costs {next}).", false);
            }
        }

        private static string DisplayName(string key)
        {
            if (string.Equals(key, SaveStore.UpgradeUnlockConsumables, StringComparison.Ordinal))
                return "Unlock Consumables";
            if (string.Equals(key, SaveStore.UpgradeUnlockSkillBooks, StringComparison.Ordinal))
                return "Unlock Skill Books";
            if (string.Equals(key, SaveStore.UpgradeSoulStones, StringComparison.Ordinal))
                return "Starting Soul Stones";
            if (string.Equals(key, SaveStore.UpgradeGold, StringComparison.Ordinal))
                return "Starting Gold";
            if (string.Equals(key, SaveStore.UpgradeStoragePicks, StringComparison.Ordinal))
                return "Extra Starting Storage Pick";
            return key;
        }

        private static string EffectText(string key)
        {
            if (string.Equals(key, SaveStore.UpgradeUnlockConsumables, StringComparison.Ordinal))
                return "one-time unlock: consumable items can appear in the drawer";
            if (string.Equals(key, SaveStore.UpgradeUnlockSkillBooks, StringComparison.Ordinal))
                return "one-time unlock: skill books can appear in the drawer";
            if (string.Equals(key, SaveStore.UpgradeSoulStones, StringComparison.Ordinal))
                return "+3 starting soul stones per tier";
            if (string.Equals(key, SaveStore.UpgradeGold, StringComparison.Ordinal))
                return "+150 starting gold per tier";
            if (string.Equals(key, SaveStore.UpgradeStoragePicks, StringComparison.Ordinal))
                return "+1 Starting Storage pick per run per tier";
            return string.Empty;
        }
    }
}
