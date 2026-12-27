using System;
using UnityEngine;

namespace ChronoArkAP.Bridge
{
    internal class APDrawerUI : MonoBehaviour
    {
        private bool _windowOpen;
        private Vector2 _scroll;
        private GUIStyle _buttonStyle;
        private GUIStyle _labelStyle;
        private GUIStyle _claimedStyle;
        private Rect _windowRect;

        private void Awake()
        {
            _windowRect = new Rect(
                (Screen.width - 420f) / 2f, (Screen.height - 480f) / 2f,
                Mathf.Min(420f, Screen.width - 40f), Mathf.Min(480f, Screen.height - 40f));
        }

        private void EnsureStyles()
        {
            if (_buttonStyle != null) return;
            _buttonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 16,
                fontStyle = FontStyle.Bold,
            };
            _labelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                wordWrap = true,
            };
            _claimedStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                fontStyle = FontStyle.Italic,
                wordWrap = true,
            };
            _claimedStyle.normal.textColor = new Color(0.6f, 0.6f, 0.6f);
        }

        private void Update()
        {
            if (StartStorage.ConsumeDrawerOpenRequest())
            {
                _windowOpen = true;
            }

            if (_windowOpen && Input.GetKeyDown(KeyCode.Escape))
            {
                _windowOpen = false;
            }

            if (_windowOpen && !CanShow())
            {
                _windowOpen = false;
            }
        }

        private static bool CanShow()
        {
            var plugin = Plugin.Instance;
            if (plugin == null || plugin.Connection == null || !plugin.Connection.IsConnected) return false;
            try
            {
                if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "Field") return false;
                if (!PlayData.GameStarted) return false;
                if (BattleSystem.instance != null) return false;
                if (PlayData.TSavedata == null) return false;
                if (PlayData.TSavedata.StageNum < 0) return false;
            }
            catch (Exception)
            {
                return false;
            }
            return true;
        }

        private void OnGUI()
        {
            if (!CanShow()) return;
            EnsureStyles();

            int remaining = StartStorage.RemainingClaims();
            int cap = StartStorage.PicksCap;
            var buttonRect = new Rect(Screen.width - 150f, 6f, 142f, 30f);
            string label = remaining > 0
                ? "AP (" + remaining + "/" + cap + ")"
                : "AP (0/" + cap + ")";
            if (GUI.Button(buttonRect, label, _buttonStyle) && !_windowOpen)
            {
                _windowOpen = true;
            }

            if (!_windowOpen) return;
            DrawDrawerWindow();
        }

        private void DrawDrawerWindow()
        {
            GUI.Box(new Rect(0f, 0f, Screen.width, Screen.height), GUIContent.none);

            _windowRect = GUI.Window(
                0x219D0001, 
                _windowRect,
                DrawWindowContents,
                "Archipelago Drawer");
        }

        private void DrawWindowContents(int windowID)
        {
            int remaining = StartStorage.RemainingClaims();
            int cap = StartStorage.PicksCap;

            string pDollText;
            try { pDollText = LucyDollTracker.Count.ToString(); }
            catch (Exception) { pDollText = "?"; }
            GUI.Label(
                new Rect(12f, 24f, _windowRect.width - 64f, 44f),
                "Starting Storage picks this run: " + remaining + " / " + cap +
                "  (each received copy is claimable once per run)" +
                "  •  Lucy Doll's Found: " + pDollText,
                _labelStyle);

            if (GUI.Button(new Rect(_windowRect.width - 40f, 24f, 28f, 26f), "X", _buttonStyle))
            {
                _windowOpen = false;
            }

            var listRect = new Rect(12f, 72f, _windowRect.width - 24f, _windowRect.height - 114f);
            _scroll = GUI.BeginScrollView(listRect, _scroll, new Rect(0f, 0f, listRect.width - 20f, ContentHeight()), GUI.skin.box, GUI.skin.verticalScrollbar);

            var entries = StartStorage.SnapshotPoolEntries();
            if (entries.Count == 0)
            {
                GUI.Label(new Rect(8f, 8f, listRect.width - 40f, 40f),
                    "No items received from the multiworld yet. They appear here as checks are completed.",
                    _labelStyle);
            }
            else
            {
                float y = 8f;
                const float rowHeight = 56f;
                foreach (var entry in entries)
                {
                    DrawEntryRow(entry, new Rect(8f, y, listRect.width - 40f, rowHeight));
                    y += rowHeight + 4f;
                }
            }

            GUI.EndScrollView();

            var closeRect = new Rect((_windowRect.width - 140f) / 2f, _windowRect.height - 36f, 140f, 28f);
            if (GUI.Button(closeRect, "Close", _buttonStyle))
            {
                _windowOpen = false;
            }
        }

        private float ContentHeight()
        {
            int count = StartStorage.SnapshotPoolEntries().Count;
            return Mathf.Max(1f, 8f + count * 60f + 8f);
        }

        private void DrawEntryRow(StartStorage.PoolEntry entry, Rect row)
        {
            GUI.Box(new Rect(row.x, row.y, row.width, row.height), GUIContent.none);

            string displayName = entry.Key;
            Texture icon = null;
            try
            {
                var item = ItemBase.GetItem(entry.Key);
                if (item != null)
                {
                    string name = null;
                    try { name = item.GetName; }
                    catch (Exception) { name = null; }
                    if (!string.IsNullOrEmpty(name)) displayName = name + "  (" + entry.Key + ")";
                    try { var sp = item.GetSprite; icon = sp != null ? sp.texture : null; }
                    catch (Exception) { icon = null; }
                }
            }
            catch (Exception)
            {
            }

            if (icon != null)
            {
                GUI.Label(new Rect(row.x + 6f, row.y + 6f, 44f, 44f), new GUIContent(icon));
            }

            var textRect = new Rect(row.x + (icon != null ? 56f : 8f), row.y + 6f, row.width - 178f, row.height - 12f);
            GUI.Label(textRect, new GUIContent("#" + (entry.Index + 1) + "  " + displayName),
                entry.ClaimedThisRun ? _claimedStyle : _labelStyle);

            var claimRect = new Rect(row.xMax - 118f, row.y + (row.height - 30f) / 2f, 110f, 30f);
            if (entry.ClaimedThisRun)
            {
                GUI.Label(claimRect, "Claimed", _claimedStyle);
            }
            else if (LootEligibility.IsEquipped(entry.Key))
            {
                GUI.Label(claimRect, "Equipped", _claimedStyle);
            }
            else if (LootEligibility.IsInPartyBag(entry.Key))
            {
                GUI.Label(claimRect, "Owned", _claimedStyle);
            }
            else
            {
                bool hasRoom = LootEligibility.HasBagRoom();
                bool canClaim = hasRoom && StartStorage.RemainingClaims() > 0;
                GUI.enabled = canClaim;
                if (GUI.Button(claimRect, hasRoom ? "Claim" : "Bag full", _buttonStyle))
                {
                    bool claimed = StartStorage.ClaimByIndex(entry.Index);
                    if (!claimed)
                        ToastOverlay.Show("Could not claim this item (cap reached).", false);
                }
                GUI.enabled = true;
            }
        }
    }
}
