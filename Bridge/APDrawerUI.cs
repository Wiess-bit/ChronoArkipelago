using System;
using System.Collections.Generic;
using ChronoArkAP.AP;
using ChronoArkAP.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ChronoArkAP.Bridge
{
    internal class APDrawerUI : MonoBehaviour
    {
        private GUIStyle _buttonStyle;
        private GameObject _nativeRoot;
        private Text _headerText;
        private readonly List<IDrawerTab> _tabs = new List<IDrawerTab>();
        private readonly List<Button> _tabButtons = new List<Button>();
        private APDrawerBankTab _bankTab;
        private int _activeTab = -1;
        private bool _nativeReady;
        private bool _windowOpen;
        private int _rowsVersion = -1;
        private int _lastConsumablesTier = -1;
        private int _lastSkillBooksTier = -1;
        private int _lastToggleKey = int.MinValue;
        private int _hDolls = -1;
        private int _hClaims = -1;
        private int _hCap = -1;
        private string _goalSegmentCache;
        private string _goalTokenCache;
        private int _goalA = int.MinValue;
        private int _goalB = int.MinValue;
        private Rect _toggleRect = new Rect(-1f, -1f, 150f, 30f);
        private int _lastScreenW = -1;
        private int _lastScreenH = -1;
        private Transform _lastAlign;
        private int _lastSlotCount = -1;
        private GUIContent _toggleContent;
        private RectTransform _bgRect;

        private void Update()
        {
            if (StartStorage.Version != _rowsVersion)
            {
                _rowsVersion = StartStorage.Version;
                InvalidateActiveTab();
            }

            StartStorage.ConsumeDrawerOpenRequest();

            if (Screen.width != _lastScreenW || Screen.height != _lastScreenH)
            {
                _lastScreenW = Screen.width;
                _lastScreenH = Screen.height;
                if (_nativeRoot != null)
                    PlaceNativeWindow();
            }

            if (_windowOpen && Input.GetKeyDown(KeyCode.Escape))
                CloseWindow();

            if (_windowOpen && !CanShow())
                CloseWindow();

            bool show = _windowOpen && CanShow();
            if (show && !_nativeReady)
                EnsureNativeWindow();

            if (_nativeRoot != null && _nativeRoot.activeSelf != show)
                _nativeRoot.SetActive(show);

            if (!show) return;

            int consumablesTier = SaveStore.UnlockConsumablesTier;
            int skillBooksTier = SaveStore.UnlockSkillBooksTier;
            if (consumablesTier != _lastConsumablesTier || skillBooksTier != _lastSkillBooksTier)
            {
                _lastConsumablesTier = consumablesTier;
                _lastSkillBooksTier = skillBooksTier;
                InvalidateActiveTab();
            }

            _bankTab?.Update();
            UpdateHeader();
        }

        private void OnGUI()
        {
            if (!CanShow()) return;

            if (_buttonStyle == null)
            {
                _buttonStyle = new GUIStyle(GUI.skin.button)
                {
                    fontSize = 16,
                    fontStyle = FontStyle.Bold,
                    padding = new RectOffset(40, 10, 3, 3)
                };
            }

            int claims = StartStorage.RemainingClaims();
            if (_toggleContent == null || claims != _lastToggleKey)
            {
                _lastToggleKey = claims;
                string text = $"AP ({claims}/{StartStorage.PicksCap})";
                if (_toggleContent == null)
                    _toggleContent = new GUIContent(text);
                else
                    _toggleContent.text = text;
            }

            Rect rect = ToggleRect();
            if (GUI.Button(rect, _toggleContent, _buttonStyle))
                _windowOpen = !_windowOpen;

            Texture2D emblem = DrawerGui.EmblemTexture;
            if (emblem != null)
            {
                const float icon = 24f;
                GUI.DrawTexture(new Rect(rect.x + 8f, rect.y + (rect.height - icon) * 0.5f, icon, icon), emblem);
            }
        }

        private Rect ToggleRect()
        {
            var mgr = PartyInventory.InvenM;
            Transform align = mgr?.Align?.transform;
            int count = align != null ? align.childCount : -1;

            if (Screen.width != _lastScreenW || Screen.height != _lastScreenH
                || !ReferenceEquals(align, _lastAlign) || count != _lastSlotCount)
            {
                _lastScreenW = Screen.width;
                _lastScreenH = Screen.height;
                _lastAlign = align;
                _lastSlotCount = count;
                _toggleRect = ComputeToggleRect(align);
            }

            return _toggleRect;
        }

        private Rect ComputeToggleRect(Transform align)
        {
            const float buttonW = 150f;
            const float buttonH = 30f;
            Rect fallback = new Rect(12f, 8f, buttonW, buttonH);
            try
            {
                if (align == null || align.childCount == 0 || !align.gameObject.activeInHierarchy)
                    return fallback;

                var canvas = align.GetComponentInParent<Canvas>();
                Camera cam = canvas != null ? canvas.worldCamera : null;
                if (cam == null) cam = Camera.main;

                float minX = float.MaxValue;
                float minY = float.MaxValue;
                float maxX = float.MinValue;
                float maxY = float.MinValue;
                bool any = false;
                var corners = new Vector3[4];
                for (int i = 0; i < align.childCount; i++)
                {
                    var rt = align.GetChild(i) as RectTransform;
                    if (rt == null || !rt.gameObject.activeInHierarchy) continue;

                    rt.GetWorldCorners(corners);
                    for (int c = 0; c < 4; c++)
                    {
                        Vector2 sp = RectTransformUtility.WorldToScreenPoint(cam, corners[c]);
                        if (sp.x < minX) minX = sp.x;
                        if (sp.y < minY) minY = sp.y;
                        if (sp.x > maxX) maxX = sp.x;
                        if (sp.y > maxY) maxY = sp.y;
                        any = true;
                    }
                }

                if (!any || maxX - minX < 8f || maxY - minY < 8f)
                    return fallback;

                float screenW = Screen.width;
                float screenH = Screen.height;
                if (maxX < 0f || minX > screenW || maxY < 0f || minY > screenH)
                    return fallback;

                // left-aligned with the inventory grid, 6px below its bottom edge
                float x = Mathf.Clamp(minX, 4f, screenW - buttonW - 4f);
                float y = Mathf.Clamp((screenH - minY) + 6f, 4f, screenH - buttonH - 4f);
                return new Rect(x, y, buttonW, buttonH);
            }
            catch
            {
                return fallback;
            }
        }

        public static bool CanShow()
        {
            var conn = Plugin.Instance?.Connection;
            if (conn == null || !conn.IsConnected) return false;
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "Field") return false;
            if (!PlayData.GameStarted) return false;
            if (BattleSystem.instance != null) return false;
            if (PlayData.TSavedata == null || PlayData.TSavedata.StageNum < 0) return false;
            return true;
        }

        private void EnsureNativeWindow()
        {
            _nativeReady = true;

            _nativeRoot = new GameObject("ChronoArkAP_Drawer_Native");
            DontDestroyOnLoad(_nativeRoot);
            var canvas = _nativeRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1;
            _nativeRoot.AddComponent<GraphicRaycaster>();

            RectTransform bgRect = UIBuilder.CreateRect(_nativeRoot.transform, "Bg");
            var bg = bgRect.gameObject.AddComponent<Image>();
            bg.color = new Color(0.05f, 0.05f, 0.07f, 0.96f);
            _bgRect = bgRect;
            PlaceNativeWindow();
            UIBuilder.Frame(bgRect, new Color(0.42f, 0.46f, 0.58f, 0.95f), 2f);

            Text headerText = UIBuilder.CreateLabel(bgRect, "Header", 18, Color.white, TextAnchor.MiddleLeft);
            headerText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _headerText = headerText;
            RectTransform headerRect = headerText.GetComponent<RectTransform>();
            headerRect.anchorMin = new Vector2(0f, 1f);
            headerRect.anchorMax = new Vector2(1f, 1f);
            headerRect.pivot = new Vector2(0.5f, 1f);
            headerRect.offsetMin = new Vector2(12f, -72f);
            headerRect.offsetMax = new Vector2(-64f, -8f);

            RectTransform closeRect = UIBuilder.CreateRect(bgRect, "CloseButton");
            var closeImg = closeRect.gameObject.AddComponent<Image>();
            closeImg.color = new Color(0.55f, 0.1f, 0.1f, 1f);
            var closeBtn = closeRect.gameObject.AddComponent<Button>();
            closeBtn.targetGraphic = closeImg;
            closeBtn.onClick.AddListener(CloseFromNativeButton);
            closeRect.anchorMin = new Vector2(1f, 1f);
            closeRect.anchorMax = new Vector2(1f, 1f);
            closeRect.pivot = new Vector2(1f, 1f);
            closeRect.anchoredPosition = new Vector2(-10f, -10f);
            closeRect.sizeDelta = new Vector2(40f, 34f);

            Text closeLabel = UIBuilder.CreateLabel(closeRect, "CloseLabel", 18, Color.white, TextAnchor.MiddleCenter);
            closeLabel.text = "X";
            closeLabel.raycastTarget = false;
            RectTransform closeLabelRect = closeLabel.GetComponent<RectTransform>();
            closeLabelRect.anchorMin = Vector2.zero;
            closeLabelRect.anchorMax = Vector2.one;
            closeLabelRect.offsetMin = Vector2.zero;
            closeLabelRect.offsetMax = Vector2.zero;

            RectTransform tabBarRect = UIBuilder.CreateRect(bgRect, "TabBar");
            var tabBarLayout = tabBarRect.gameObject.AddComponent<HorizontalLayoutGroup>();
            tabBarLayout.spacing = 4f;
            tabBarLayout.padding = new RectOffset(8, 8, 3, 3);
            tabBarLayout.childControlWidth = true;
            tabBarLayout.childControlHeight = true;
            tabBarLayout.childForceExpandWidth = false;
            tabBarLayout.childForceExpandHeight = true;
            tabBarLayout.childAlignment = TextAnchor.MiddleLeft;
            tabBarRect.anchorMin = new Vector2(0f, 1f);
            tabBarRect.anchorMax = new Vector2(1f, 1f);
            tabBarRect.pivot = new Vector2(0.5f, 1f);
            tabBarRect.offsetMin = new Vector2(0f, -116f);
            tabBarRect.offsetMax = new Vector2(0f, -72f);

            RectTransform sepRect = UIBuilder.CreateRect(bgRect, "HeaderSeparator");
            sepRect.anchorMin = new Vector2(0f, 1f);
            sepRect.anchorMax = new Vector2(1f, 1f);
            sepRect.pivot = new Vector2(0.5f, 1f);
            sepRect.offsetMin = new Vector2(8f, -73f);
            sepRect.offsetMax = new Vector2(-8f, -72f);
            var sepImg = sepRect.gameObject.AddComponent<Image>();
            sepImg.color = new Color(0.38f, 0.42f, 0.54f, 0.9f);
            sepImg.raycastTarget = false;

            RectTransform contentRect = UIBuilder.CreateRect(bgRect, "TabContent");
            contentRect.anchorMin = new Vector2(0f, 0f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.pivot = new Vector2(0.5f, 0.5f);
            contentRect.offsetMin = new Vector2(6f, 6f);
            contentRect.offsetMax = new Vector2(-6f, -120f);

            _tabs.Clear();
            _tabs.Add(new APDrawerStorageTab(DrawerStorageCategory.Relics));
            _tabs.Add(new APDrawerStorageTab(DrawerStorageCategory.Equipment));
            _tabs.Add(new APDrawerStorageTab(DrawerStorageCategory.Consumables));
            _tabs.Add(new APDrawerStorageTab(DrawerStorageCategory.SkillBooks));
            _bankTab = new APDrawerBankTab();
            _tabs.Add(_bankTab);
            _tabs.Add(new APDrawerShopTab(OnShopChanged));

            _tabButtons.Clear();
            for (int i = 0; i < _tabs.Count; i++)
            {
                int index = i;
                Button button = UIBuilder.CreateButton(tabBarRect, $"Tab_{i}", _tabs[i].Title, 14, () => SwitchTab(index));
                UIBuilder.AddLayoutElement(button.gameObject, 120f, 38f);
                // tab titles must never wrap mid-word ("Consu-mables")
                button.GetComponentInChildren<Text>().horizontalOverflow = HorizontalWrapMode.Overflow;
                _tabButtons.Add(button);
                _tabs[i].EnsureRoot(contentRect);
                _tabs[i].SetActive(false);
            }

            SwitchTab(0);
        }

        private void SwitchTab(int index)
        {
            if (index < 0 || index >= _tabs.Count) return;

            _activeTab = index;
            for (int i = 0; i < _tabs.Count; i++)
                _tabs[i].SetActive(i == index);

            RefreshTabButtons();
            _tabs[index].Invalidate();
        }

        private void RefreshTabButtons()
        {
            for (int i = 0; i < _tabButtons.Count; i++)
            {
                Button button = _tabButtons[i];
                bool active = i == _activeTab;

                if (button.targetGraphic is Image image)
                    image.color = active ? new Color(0.22f, 0.34f, 0.56f, 0.95f) : new Color(0.12f, 0.14f, 0.20f, 0.85f);

                Text label = button.GetComponentInChildren<Text>(true);
                if (label != null)
                {
                    label.color = active ? new Color(1f, 0.92f, 0.55f, 1f) : new Color(0.72f, 0.72f, 0.78f, 1f);
                    label.fontStyle = active ? FontStyle.Bold : FontStyle.Normal;
                }

                var barRect = button.transform.Find("AccentBar") as RectTransform;
                if (barRect == null)
                {
                    barRect = UIBuilder.CreateRect(button.transform, "AccentBar");
                    var barImg = barRect.gameObject.AddComponent<Image>();
                    barImg.color = new Color(1f, 0.84f, 0.2f, 1f);
                    barImg.raycastTarget = false;
                }

                barRect.anchorMin = new Vector2(0f, 0f);
                barRect.anchorMax = new Vector2(1f, 0f);
                barRect.pivot = new Vector2(0.5f, 0f);
                barRect.offsetMin = Vector2.zero;
                barRect.offsetMax = new Vector2(0f, 3f);
                barRect.gameObject.SetActive(active);
            }
        }

        private void OnShopChanged() => InvalidateActiveTab();

        private void InvalidateActiveTab()
        {
            int index = _activeTab;
            if (index >= 0 && index < _tabs.Count)
                _tabs[index].Invalidate();
        }

        private void CloseFromNativeButton() => CloseWindow();

        private void CloseWindow()
        {
            if (!_windowOpen) return;
            _windowOpen = false;
            SaveStore.FlushIfDirty();
        }

        private void PlaceNativeWindow()
        {
            if (_bgRect == null) return;

            float screenW = Screen.width;
            float screenH = Screen.height;

            Rect toggle = ToggleRect();
            // open the drawer just under the toggle; never let it clip off-screen (720p, steam deck)
            float winY = toggle.yMax + 8f;
            float w = Mathf.Min(780f, screenW - 16f);
            // top-anchored: +18px of height only moves the bottom edge, giving the last slot row breathing room
            float h = Mathf.Clamp(658f, 160f, Mathf.Max(160f, screenH - winY - 8f));
            float x = Mathf.Clamp(toggle.x, 8f, Mathf.Max(8f, screenW - w - 8f));
            winY = Mathf.Clamp(winY, 8f, Mathf.Max(8f, screenH - h - 8f));

            _bgRect.anchorMin = new Vector2(0f, 1f);
            _bgRect.anchorMax = new Vector2(0f, 1f);
            _bgRect.pivot = new Vector2(0f, 1f);
            _bgRect.sizeDelta = new Vector2(w, h);
            _bgRect.anchoredPosition = new Vector2(x, -winY);
        }

        private void UpdateHeader()
        {
            if (_headerText == null) return;

            bool goalChanged = RefreshGoalSegment();
            int dolls = SaveStore.LucyDolls;

            int claims = StartStorage.RemainingClaims();
            int cap = StartStorage.PicksCap;
            if (!goalChanged && dolls == _hDolls && claims == _hClaims && cap == _hCap)
                return;

            _hDolls = dolls;
            _hClaims = claims;
            _hCap = cap;
            _headerText.text = $"Starting Storage picks this run: {claims} / {cap}  (each received copy is claimable once per run)  •  {_goalSegmentCache}  •  Lucy Dolls Found: {dolls}";
        }

        private bool RefreshGoalSegment()
        {
            string token = WorldFlagManager.ApGoalToken;
            if (string.Equals(token, "1", StringComparison.Ordinal))
            {
                int count = SaveStore.ShadeSliverCount;
                int required = SaveStore.ShadeSliverRequired;
                if (_goalSegmentCache == null || count != _goalA || required != _goalB
                    || !string.Equals(token, _goalTokenCache, StringComparison.Ordinal))
                {
                    _goalA = count;
                    _goalB = required;
                    _goalTokenCache = token;
                    _goalSegmentCache = required <= 0
                        ? $"Goal: Shade Slivers ({count})"
                        : $"Goal: Shade Slivers {count} / {required}";
                    return true;
                }
                return false;
            }

            string bossToken = WorldFlagManager.ApTargetBossToken;
            if (!string.IsNullOrEmpty(bossToken))
            {
                int count = SaveStore.GetBossKillCount(bossToken);
                int required = SaveStore.BossKillsRequired;
                if (_goalSegmentCache == null || count != _goalA || required != _goalB
                    || !string.Equals(bossToken, _goalTokenCache, StringComparison.Ordinal))
                {
                    _goalA = count;
                    _goalB = required;
                    _goalTokenCache = bossToken;
                    _goalSegmentCache = $"Goal: {WorldFlagManager.BossDisplayNameForToken(bossToken)} {count} / {required}";
                    return true;
                }
                return false;
            }

            if (!string.Equals(_goalSegmentCache, "Goal: -", StringComparison.Ordinal))
            {
                _goalSegmentCache = "Goal: -";
                _goalTokenCache = null;
                _goalA = int.MinValue;
                _goalB = int.MinValue;
                return true;
            }
            return false;
        }

        internal static void RequestClaim(StartStorage.PoolEntry entry)
        {
            if (!CanShow()) return;

            ItemBase real = ItemBase.GetItem(entry.Key);
            if (real == null)
            {
                ToastOverlay.Show("That entry has no matching in-game item.", false);
                return;
            }

            if (StartStorage.IsClaimedThisRun(entry.Key))
            {
                ToastOverlay.Show("That item was already claimed this run.", false);
                return;
            }

            if (!LootEligibility.HasBagRoom())
            {
                ToastOverlay.Show("Your bag is full. No room for a new item.", false);
                return;
            }

            if (StartStorage.ClaimByIndex(entry.Index))
                ToastOverlay.Show($"Starting Storage pick claimed: {entry.Key}", true);
            else
                ToastOverlay.Show("No Starting Storage picks remaining this run.", false);
        }
    }

    internal class DrawerSlotClickHandler : MonoBehaviour, IPointerClickHandler
    {
        private Action<StartStorage.PoolEntry> _onClick;
        private StartStorage.PoolEntry _entry;

        internal void Bind(Action<StartStorage.PoolEntry> onClick, StartStorage.PoolEntry entry)
        {
            _onClick = onClick;
            _entry = entry;
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left) return;
            if (string.IsNullOrEmpty(_entry.Key) || !APDrawerUI.CanShow()) return;

            if (_onClick != null)
            {
                _onClick(_entry);
                return;
            }

            APDrawerUI.RequestClaim(_entry);
        }
    }
}
