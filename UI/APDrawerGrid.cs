using System;
using System.Collections.Generic;
using ChronoArkAP.Bridge;
using UnityEngine;
using UnityEngine.UI;

namespace ChronoArkAP.UI
{
    internal sealed class APDrawerGrid
    {
        private const int Columns = 8;
        private const int Rows = 6;
        private const int PageSlots = Columns * Rows;

        private readonly List<StartStorage.PoolEntry> _entries = new List<StartStorage.PoolEntry>();
        private readonly List<Button> _pageButtons = new List<Button>();
        private GameObject _root;
        private RectTransform _pageTabRect;
        private RectTransform _scrollRect;
        private RectTransform _contentRect;
        private InventoryManager _manager;
        private Text _emptyText;
        private Text _bannerText;
        private int _page;
        private int _pageButtonCount = -1;
        private bool _built;
        private Action<StartStorage.PoolEntry> _onClick;
        private Func<StartStorage.PoolEntry, bool> _isDimmed;

        internal Action<StartStorage.PoolEntry> OnSlotClicked
        {
            get => _onClick;
            set => _onClick = value;
        }

        internal Func<StartStorage.PoolEntry, bool> IsSlotDimmed
        {
            get => _isDimmed;
            set => _isDimmed = value;
        }

        internal int PageCount => (PageSlots + _entries.Count - 1) / PageSlots;

        internal int Page => _page;

        internal void Build(Transform parent)
        {
            if (_built) return;
            _built = true;

            var go = new GameObject("APDrawerGrid", typeof(RectTransform));
            _root = go;
            var root = go.GetComponent<RectTransform>();
            root.SetParent(parent, false);
            UIBuilder.Stretch(root);

            var bannerRect = UIBuilder.CreateRect(root.transform, "Banner");
            UIBuilder.Band(bannerRect, 30f, 6f, 6f);
            _bannerText = UIBuilder.CreateLabel(bannerRect, "Text", 15, new Color(1f, 0.6f, 0.35f, 1f), TextAnchor.MiddleLeft);
            UIBuilder.Stretch(_bannerText.rectTransform);

            _pageTabRect = UIBuilder.CreateRect(root.transform, "PageTabs");
            UIBuilder.Column(_pageTabRect, 40f, 4f, 34f, true);
            var tabLayout = _pageTabRect.gameObject.AddComponent<VerticalLayoutGroup>();
            tabLayout.spacing = 4f;
            tabLayout.padding = new RectOffset(2, 2, 2, 2);
            tabLayout.childControlWidth = false;
            tabLayout.childControlHeight = false;
            tabLayout.childForceExpandWidth = false;
            tabLayout.childForceExpandHeight = false;
            tabLayout.childAlignment = TextAnchor.UpperCenter;
            var tabFitter = _pageTabRect.gameObject.AddComponent<ContentSizeFitter>();
            tabFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            tabFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var scrollRect = UIBuilder.CreateRect(root.transform, "Scroll");
            _scrollRect = scrollRect;
            UIBuilder.Box(scrollRect, 44f, 6f, 4f, 34f);
            var scroll = scrollRect.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30f;

            var viewport = UIBuilder.CreateRect(scrollRect, "Viewport");
            UIBuilder.Stretch(viewport);
            var viewportImage = viewport.gameObject.AddComponent<Image>();
            viewportImage.color = new Color(0f, 0f, 0f, 0f);
            viewportImage.raycastTarget = false;
            viewport.gameObject.AddComponent<RectMask2D>();
            scroll.viewport = viewport;

            _contentRect = UIBuilder.CreateRect(viewport, "Content");
            var grid = _contentRect.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(80f, 73f);
            grid.spacing = new Vector2(8f, 6f);
            grid.padding = new RectOffset(10, 10, 10, 10);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = Columns;
            grid.startAxis = GridLayoutGroup.Axis.Horizontal;
            grid.startCorner = GridLayoutGroup.Corner.UpperLeft;
            grid.childAlignment = TextAnchor.MiddleCenter;
            _contentRect.anchorMin = new Vector2(0f, 1f);
            _contentRect.anchorMax = new Vector2(1f, 1f);
            _contentRect.pivot = new Vector2(0.5f, 1f);
            _contentRect.anchoredPosition = Vector2.zero;
            _contentRect.sizeDelta = Vector2.zero;
            var contentFitter = _contentRect.gameObject.AddComponent<ContentSizeFitter>();
            contentFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            contentFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.content = _contentRect;

            _emptyText = UIBuilder.CreateLabel(viewport, "Empty", 16, new Color(0.75f, 0.75f, 0.8f, 1f), TextAnchor.UpperCenter);
            var emptyRect = _emptyText.rectTransform;
            emptyRect.anchorMin = new Vector2(0f, 1f);
            emptyRect.anchorMax = new Vector2(1f, 1f);
            emptyRect.pivot = new Vector2(0.5f, 1f);
            emptyRect.anchoredPosition = new Vector2(0f, -40f);
            emptyRect.sizeDelta = new Vector2(0f, 60f);
            _emptyText.gameObject.SetActive(false);

            _manager = _root.AddComponent<InventoryManager>();
            _manager.Nomanager = false;
            _manager.ItemView = true;
            _manager.NoSlot = false;
            _manager.IsActive = false;
            _manager.Align = _contentRect.gameObject;
        }

        internal void SetBanner(string text)
        {
            if (_bannerText == null) return;
            _bannerText.text = text ?? string.Empty;
            _bannerText.gameObject.SetActive(!string.IsNullOrEmpty(_bannerText.text));
        }

        internal void SetEntries(List<StartStorage.PoolEntry> entries)
        {
            _entries.Clear();
            if (entries != null) _entries.AddRange(entries);

            if (_page > PageCount - 1) _page = 0;
            Rebuild();
        }

        internal void ShowPage(int index)
        {
            int pages = PageCount;
            if (pages <= 0 || index < 0)
                index = 0;
            else if (index > pages - 1)
                index = pages - 1;

            if (_page == index) return;

            _page = index;
            RefreshPageButtons();
            RebuildItems();
        }

        internal void Rebuild()
        {
            if (!_built) return;
            RebuildPageTabs();
            RebuildItems();
        }

        private void RebuildPageTabs()
        {
            if (_pageTabRect == null) return;

            int pages = PageCount;
            if (pages != _pageButtonCount)
            {
                _pageButtonCount = pages;
                for (int i = _pageTabRect.childCount - 1; i >= 0; i--)
                    UnityEngine.Object.Destroy(_pageTabRect.GetChild(i).gameObject);

                _pageButtons.Clear();
                for (int i = 0; i < pages; i++)
                {
                    int index = i;
                    var button = UIBuilder.CreateButton(_pageTabRect, $"Page{i}", $"P{i + 1}", 13, () => ShowPage(index));
                    UIBuilder.AddLayoutElement(button.gameObject, 34f, 24f);
                    _pageButtons.Add(button);
                }
            }

            _pageTabRect.gameObject.SetActive(pages > 1);
            if (_scrollRect != null)
                UIBuilder.Box(_scrollRect, pages > 1 ? 44f : 6f, 6f, 4f, 34f);

            RefreshPageButtons();
        }

        private void RefreshPageButtons()
        {
            for (int i = 0; i < _pageButtons.Count; i++)
            {
                if (!(_pageButtons[i].targetGraphic is Image image)) continue;
                image.color = i == _page ? new Color(0.32f, 0.42f, 0.68f, 1f) : new Color(0.2f, 0.2f, 0.26f, 1f);
            }
        }

        private void RebuildItems()
        {
            if (_manager == null || _contentRect == null) return;

            var items = new List<ItemBase>();
            var kept = new List<StartStorage.PoolEntry>();
            int start = _page * PageSlots;
            for (int i = start; i < start + PageSlots && i < _entries.Count; i++)
            {
                var entry = _entries[i];
                ItemBase item = null;
                try { item = ItemBase.GetItem(entry.Key); }
                catch (Exception) { item = null; }
                items.Add(item);
                kept.Add(entry);
            }

            while (items.Count < PageSlots)
                items.Add(null);

            _manager.CreateInven(items);
            PaintFallbackSlots(items);
            DimSlots(kept);
            AttachClickHandlers(kept);

            if (_emptyText != null)
                _emptyText.gameObject.SetActive(kept.Count == 0);
        }

        private void PaintFallbackSlots(List<ItemBase> items)
        {
            if (_contentRect == null) return;

            PlaceholderIcons.Ensure();
            var sprite = PlaceholderIcons.Prog;
            if (sprite == null) return;

            int max = Mathf.Min(_contentRect.childCount, items.Count);
            for (int i = 0; i < max; i++)
            {
                if (items[i] != null) continue;

                var slot = _contentRect.GetChild(i);
                var images = slot.GetComponentsInChildren<Image>(true);
                for (int j = 0; j < images.Length; j++)
                {
                    if (images[j].sprite == null)
                    {
                        images[j].sprite = sprite;
                        break;
                    }
                }
            }
        }

        private void DimSlots(List<StartStorage.PoolEntry> kept)
        {
            if (_contentRect == null || _isDimmed == null) return;

            int max = Mathf.Min(_contentRect.childCount, kept.Count);
            for (int i = 0; i < max; i++)
            {
                if (!_isDimmed(kept[i])) continue;

                var slot = _contentRect.GetChild(i);
                var images = slot.GetComponentsInChildren<Image>(true);
                for (int j = 0; j < images.Length; j++)
                {
                    var color = images[j].color;
                    color.r *= 0.35f;
                    color.g *= 0.35f;
                    color.b *= 0.35f;
                    images[j].color = color;
                }

                var texts = slot.GetComponentsInChildren<Text>(true);
                for (int j = 0; j < texts.Length; j++)
                {
                    var color = texts[j].color;
                    color.r *= 0.35f;
                    color.g *= 0.35f;
                    color.b *= 0.35f;
                    texts[j].color = color;
                }
            }
        }

        private void AttachClickHandlers(List<StartStorage.PoolEntry> kept)
        {
            if (_contentRect == null) return;

            int max = Mathf.Min(_contentRect.childCount, kept.Count);
            for (int i = 0; i < max; i++)
            {
                var slotGo = _contentRect.GetChild(i).gameObject;
                var handler = slotGo.GetComponent<DrawerSlotClickHandler>() ?? slotGo.AddComponent<DrawerSlotClickHandler>();
                ConfigureSlotRaycasts(slotGo);
                handler.Bind(_onClick, kept[i]);
            }
        }

        private static void ConfigureSlotRaycasts(GameObject slotGo)
        {
            var rootImages = slotGo.GetComponents<Image>();
            for (int i = 0; i < rootImages.Length; i++)
                rootImages[i].raycastTarget = true;

            var childGraphics = slotGo.GetComponentsInChildren<Graphic>(false);
            for (int i = 0; i < childGraphics.Length; i++)
            {
                if (childGraphics[i].gameObject == slotGo) continue;
                childGraphics[i].raycastTarget = false;
            }
        }
    }
}
