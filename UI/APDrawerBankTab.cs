using System;
using System.Collections.Generic;
using ChronoArkAP.AP;
using ChronoArkAP.Bridge;
using UnityEngine;
using UnityEngine.UI;

namespace ChronoArkAP.UI
{
    internal sealed class APDrawerBankTab : IDrawerTab
    {
        private static APDrawerBankTab _instance;
        private static bool _eventHooked;

        private readonly List<Text> _balanceLabels = new List<Text>();
        private readonly List<Button> _withdrawButtons = new List<Button>();
        private readonly List<Func<int>> _withdrawBalance = new List<Func<int>>();
        private readonly List<int> _withdrawCost = new List<int>();
        private Text _runStateLabel;
        private GameObject _root;
        private bool _dirty = true;
        private bool _inRun;

        public string Title => "Bank";

        public void EnsureRoot(Transform parent)
        {
            if (_root != null) return;

            _instance = this;
            HookEvent();

            var go = new GameObject("DrawerTab_Bank", typeof(RectTransform));
            _root = go;
            var rect = go.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            UIBuilder.Stretch(rect);

            var layout = go.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 6f;
            layout.padding = new RectOffset(12, 12, 8, 8);
            layout.childControlWidth = true;
            layout.childControlHeight = false;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            layout.childAlignment = TextAnchor.UpperCenter;

            var intro = UIBuilder.CreateLabel(go.transform, "Intro", 13, new Color(0.86f, 0.9f, 1f, 1f), TextAnchor.MiddleLeft);
            var introEl = intro.gameObject.AddComponent<LayoutElement>();
            introEl.preferredHeight = 34f;
            introEl.flexibleHeight = 0f;
            intro.text = "Banked filler currencies survive between runs. Gold and soulstones are credited here as soon as they arrive; withdraw them into the active run below.";

            AddRow("GoldRow", new[] { "Withdraw 100 Gold", "Withdraw 300 Gold" }, 0);
            AddRow("SoulstoneRow", new[] { "Withdraw 1 Soulstone", "Withdraw 2 Soulstones" }, 1);
            AddRow("KeyRow", new[] { "Withdraw 1 Chest Key" }, 2);

            _runStateLabel = UIBuilder.CreateLabel(go.transform, "RunState", 13, new Color(1f, 0.82f, 0.55f, 1f), TextAnchor.MiddleLeft);
            var runStateEl = _runStateLabel.gameObject.AddComponent<LayoutElement>();
            runStateEl.preferredHeight = 24f;
            runStateEl.flexibleHeight = 0f;

            _dirty = true;
            Rebuild();
        }

        public void SetActive(bool active)
        {
            if (_root != null) _root.SetActive(active);
            if (active) _dirty = true;
        }

        public void Invalidate() => _dirty = true;

        internal void Update()
        {
            bool inRun = PlayData.TSavedata != null;
            if (inRun != _inRun)
            {
                _inRun = inRun;
                _dirty = true;
            }

            if (!_dirty) return;

            _dirty = false;
            Rebuild();
        }

        private void AddRow(string name, string[] buttons, int balanceKind)
        {
            var rowGo = new GameObject(name, typeof(RectTransform));
            rowGo.transform.SetParent(_root.transform, false);

            var rowLayout = rowGo.AddComponent<HorizontalLayoutGroup>();
            rowLayout.spacing = 8f;
            rowLayout.padding = new RectOffset(0, 0, 0, 0);
            rowLayout.childControlWidth = true;
            rowLayout.childControlHeight = true;
            rowLayout.childForceExpandWidth = false;
            rowLayout.childForceExpandHeight = false;
            rowLayout.childAlignment = TextAnchor.MiddleLeft;

            var rowEl = rowGo.AddComponent<LayoutElement>();
            rowEl.preferredHeight = 40f;
            rowEl.flexibleHeight = 0f;

            var label = UIBuilder.CreateLabel(rowGo.transform, "Balance", 15, Color.white, TextAnchor.MiddleLeft);
            var labelEl = label.gameObject.AddComponent<LayoutElement>();
            labelEl.preferredWidth = 300f;
            labelEl.flexibleWidth = 1f;
            labelEl.preferredHeight = 36f;
            labelEl.flexibleHeight = 0f;
            _balanceLabels.Add(label);

            for (int i = 0; i < buttons.Length; i++)
            {
                int balanceKindCopy = balanceKind;
                int index = _withdrawButtons.Count;
                int cost = WithdrawCostOf(balanceKindCopy, i);
                var button = UIBuilder.CreateButton(rowGo.transform, $"Withdraw_{i}", buttons[i], 14, () => OnWithdraw(index));
                var buttonEl = button.gameObject.AddComponent<LayoutElement>();
                buttonEl.preferredWidth = 140f;
                buttonEl.flexibleWidth = 0f;
                buttonEl.preferredHeight = 36f;
                buttonEl.flexibleHeight = 0f;
                UIBuilder.Frame(button.GetComponent<RectTransform>(), new Color(0.5f, 0.56f, 0.7f, 0.9f), 1f);
                _withdrawButtons.Add(button);
                _withdrawBalance.Add(BalanceGetterOf(balanceKindCopy));
                _withdrawCost.Add(cost);
            }
        }

        private static int WithdrawCostOf(int balanceKind, int buttonIndex)
        {
            if (balanceKind == 0) return buttonIndex == 0 ? 100 : 300;
            if (balanceKind == 1) return buttonIndex == 0 ? 1 : 2;
            return 1;
        }

        private static Func<int> BalanceGetterOf(int balanceKind)
        {
            if (balanceKind == 0) return () => SaveStore.BankGold;
            if (balanceKind == 1) return () => SaveStore.BankSoulstones;
            return () => SaveStore.BankKeys;
        }

        private void OnWithdraw(int index)
        {
            if (index < 0 || index >= _withdrawButtons.Count) return;

            var buttonLabel = _withdrawButtons[index].GetComponentInChildren<Text>(true);
            string name = buttonLabel != null ? buttonLabel.text : "Withdraw";
            int balance = ReadBank(_withdrawBalance[index]);

            if (PlayData.TSavedata == null || balance < _withdrawCost[index])
            {
                ToastOverlay.Show($"Start or load a run to withdraw {name}.", false);
                _dirty = true;
                return;
            }

            bool ok;
            if (index == 4)
                ok = FillerHandler.WithdrawKey();
            else if (index < 2)
                ok = FillerHandler.WithdrawGold(_withdrawCost[index]);
            else
                ok = FillerHandler.WithdrawSoulstones(_withdrawCost[index]);

            if (ok)
                ToastOverlay.Show($"{name} moved into this run.", true);
            else
                ToastOverlay.Show($"Cannot withdraw {name} right now.", false);

            _dirty = true;
        }

        private void Rebuild()
        {
            if (_root == null) return;

            int gold = ReadBank(() => SaveStore.BankGold);
            int soul = ReadBank(() => SaveStore.BankSoulstones);
            int keys = ReadBank(() => SaveStore.BankKeys);
            bool inRun = PlayData.TSavedata != null;

            if (_balanceLabels.Count > 0) _balanceLabels[0].text = $"Gold in bank: {gold}";
            if (_balanceLabels.Count > 1) _balanceLabels[1].text = $"Soulstones in bank: {soul}";
            if (_balanceLabels.Count > 2) _balanceLabels[2].text = $"Chest keys in bank: {keys}";

            int[] balances = { gold, gold, soul, soul, keys };
            for (int i = 0; i < _withdrawButtons.Count; i++)
            {
                var button = _withdrawButtons[i];
                bool usable = inRun && (i >= _withdrawBalance.Count || _withdrawBalance[i] != null) && balances[i] >= _withdrawCost[i];
                button.interactable = usable;

                if (button.targetGraphic is Image image)
                {
                    image.color = usable
                        ? new Color(0.18f, 0.22f, 0.32f, 0.95f)
                        : new Color(0.3f, 0.3f, 0.33f, 0.9f);
                }

                var buttonLabel = button.GetComponentInChildren<Text>(true);
                if (buttonLabel != null)
                    buttonLabel.text = WithdrawLabelOf(i, balances[i]);
            }

            if (_runStateLabel != null)
            {
                _runStateLabel.text = inRun
                    ? "Withdrawing credits the run in progress; balances stay banked until you withdraw them."
                    : "Start or load a run to withdraw";
            }
        }

        private static string WithdrawLabelOf(int index, int balance)
        {
            if (index == 0) return "Withdraw 100 Gold";
            if (index == 1) return "Withdraw 300 Gold";
            if (index == 2) return balance >= 1 ? "Withdraw 1 Soulstone" : "Withdraw 1 Soulstone (need 1)";
            if (index == 3) return balance >= 2 ? "Withdraw 2 Soulstones" : "Withdraw 2 Soulstones (need 2)";
            return balance >= 1 ? "Withdraw 1 Chest Key" : "Withdraw 1 Chest Key (need 1)";
        }

        private static int ReadBank(Func<int> getter)
        {
            try { return getter != null ? getter() : 0; }
            catch (Exception) { return 0; }
        }

        private static void HookEvent()
        {
            if (_eventHooked) return;
            _eventHooked = true;
            SaveStore.AddBankChangedListener(RaiseDirty);
        }

        private static void RaiseDirty()
        {
            var tab = _instance;
            if (tab != null) tab._dirty = true;
        }
    }
}
