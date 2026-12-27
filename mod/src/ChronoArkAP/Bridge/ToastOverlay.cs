using System;
using System.Collections.Concurrent;
using UnityEngine;

namespace ChronoArkAP.Bridge
{
    internal class ToastOverlay : MonoBehaviour
    {
        private struct Toast
        {
            public string Message;
            public bool Success;
            public double ExpireAt; 
            public Texture Icon;    
        }

        private static readonly ConcurrentQueue<Toast> _pending = new ConcurrentQueue<Toast>();
        private static ToastOverlay _instance;

        private Toast _current;
        private bool _hasCurrent;
        private GUIStyle _boxStyle;
        private GUIStyle _labelStyle;

        private const double DisplaySeconds = 4.0;

        private void Awake()
        {
            _instance = this;
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        public static void Show(string message, bool success)
        {
            Show(message, success, null);
        }

        public static void Show(string message, bool success, Texture icon)
        {
            _pending.Enqueue(new Toast
            {
                Message = message ?? "",
                Success = success,
                ExpireAt = Time.unscaledTime + DisplaySeconds,
                Icon = icon,
            });
        }

        private void EnsureStyles()
        {
            if (_boxStyle != null) return;
            _boxStyle = new GUIStyle(GUI.skin.box)
            {
                padding = new RectOffset(18, 18, 10, 10),
                margin = new RectOffset(0, 0, 0, 0),
            };
            _labelStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 22,
                fontStyle = FontStyle.Bold,
                wordWrap = true,
            };
        }

        private void OnGUI()
        {
            if (!_hasCurrent || Time.unscaledTime > _current.ExpireAt)
            {
                _hasCurrent = false;
                Toast next;
                if (_pending.TryDequeue(out next))
                {
                    next.ExpireAt = Time.unscaledTime + DisplaySeconds;
                    _current = next;
                    _hasCurrent = true;
                }
            }

            if (!_hasCurrent) return;

            EnsureStyles();
            _labelStyle.normal.textColor = _current.Success ? new Color(0.55f, 1f, 0.55f) : new Color(1f, 0.45f, 0.45f);

            var content = new GUIContent(_current.Message);
            var size = _labelStyle.CalcSize(content);
            const float iconSize = 30f;
            bool withIcon = _current.Icon != null;
            float width = Mathf.Min(size.x + 60f + (withIcon ? iconSize + 12f : 0f), Screen.width - 80f);
            float height = Mathf.Max(size.y + 30f, withIcon ? iconSize + 24f : 0f);
            var rect = new Rect((Screen.width - width) / 2f, 60f, width, height);

            GUI.Box(rect, GUIContent.none, _boxStyle);
            if (withIcon)
            {
                GUI.Label(
                    new Rect(rect.x + 14f, rect.center.y - iconSize / 2f, iconSize, iconSize),
                    new GUIContent(_current.Icon));
                var labelRect = new Rect(rect.x + 14f + iconSize + 12f, rect.y, width - (14f + iconSize + 12f + 14f), height);
                GUI.Label(labelRect, content, _labelStyle);
            }
            else
            {
                GUI.Label(rect, content, _labelStyle);
            }
        }
    }
}
