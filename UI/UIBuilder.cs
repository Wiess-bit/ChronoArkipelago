using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace ChronoArkAP.UI
{
    internal static class UIBuilder
    {
        private static Font _font;

        internal static Font GuiFont =>
            _font ?? (_font = Resources.GetBuiltinResource<Font>("Arial.ttf"));

        internal static RectTransform CreateRect(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go.GetComponent<RectTransform>();
        }

        internal static Text CreateLabel(Transform parent, string name, int size, Color color, TextAnchor anchor)
        {
            var rect = CreateRect(parent, name);
            var text = rect.gameObject.AddComponent<Text>();
            text.font = GuiFont;
            text.fontSize = size;
            text.color = color;
            text.alignment = anchor;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            return text;
        }

        internal static Button CreateButton(Transform parent, string name, string text, int fontSize, UnityAction onClick)
        {
            var rect = CreateRect(parent, name);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = new Color(0.2f, 0.2f, 0.26f, 1f);
            image.raycastTarget = true;

            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.ColorTint;
            button.colors = new ColorBlock
            {
                normalColor = Color.white,
                highlightedColor = new Color(1.4f, 1.4f, 1.6f, 1f),
                pressedColor = new Color(0.6f, 0.6f, 0.75f, 1f),
                disabledColor = new Color(0.45f, 0.45f, 0.5f, 1f),
                fadeDuration = 0.1f
            };
            if (onClick != null) button.onClick.AddListener(onClick);

            var label = CreateLabel(rect, "Label", fontSize, Color.white, TextAnchor.MiddleCenter);
            label.text = text;
            var labelRect = label.rectTransform;
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(2f, 2f);
            labelRect.offsetMax = new Vector2(-2f, -2f);
            return button;
        }

        internal static LayoutElement AddLayoutElement(GameObject go, float preferredWidth, float preferredHeight)
        {
            var element = go.AddComponent<LayoutElement>();
            element.preferredWidth = preferredWidth;
            element.preferredHeight = preferredHeight;
            return element;
        }

        internal static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        internal static void Band(RectTransform rect, float height, float leftInset, float rightInset)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(-(leftInset + rightInset), -height);
            rect.offsetMin = new Vector2(leftInset, -height);
            rect.offsetMax = new Vector2(-rightInset, 0f);
        }

        internal static void Column(RectTransform rect, float width, float bottomInset, float topInset, bool onLeft)
        {
            rect.anchorMin = new Vector2(onLeft ? 0f : 1f, 0f);
            rect.anchorMax = new Vector2(onLeft ? 0f : 1f, 1f);
            rect.pivot = onLeft ? new Vector2(0f, 0.5f) : new Vector2(1f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(width, -(bottomInset + topInset));
            rect.offsetMin = new Vector2(onLeft ? 0f : -width, bottomInset);
            rect.offsetMax = new Vector2(onLeft ? width : 0f, -topInset);
        }

        internal static void Box(RectTransform rect, float leftInset, float rightInset, float bottomInset, float topInset)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.offsetMin = new Vector2(leftInset, bottomInset);
            rect.offsetMax = new Vector2(-rightInset, -topInset);
        }

        internal static void Frame(RectTransform rect, Color color, float thickness)
        {
            if (rect == null) return;

            CreateBar(rect, "FrameTop", color, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -thickness), Vector2.zero);
            CreateBar(rect, "FrameBottom", color, new Vector2(0f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, thickness));
            CreateBar(rect, "FrameLeft", color, new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(thickness, 0f));
            CreateBar(rect, "FrameRight", color, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-thickness, 0f), Vector2.zero);
        }

        private static void CreateBar(RectTransform parent, string name, Color color, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rect = go.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;
            var image = go.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
        }
    }
}
