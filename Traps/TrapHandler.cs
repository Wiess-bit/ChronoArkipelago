using System;
using System.Collections.Generic;
using ChronoArkAP.AP;
using ChronoArkAP.Bridge;
using UnityEngine;

namespace ChronoArkAP.Traps
{
    internal enum TrapContext
    {
        FieldOutOfCombat = 0,
        BattlePlayerTurn = 1,
        CampfireStage = 2,
        CharSelectMain = 3,
    }

    internal sealed class TrapDefinition
    {
        public TrapDefinition(long itemId, string name, TrapContext context, Func<string, bool> effect)
        {
            ItemId = itemId;
            Name = name;
            Context = context;
            Effect = effect;
        }

        public long ItemId { get; }

        public string Name { get; }

        public TrapContext Context { get; }

        public Func<string, bool> Effect { get; }

        public bool Execute()
        {
            try
            {
                return Effect != null && Effect(Name);
            }
            catch (Exception ex)
            {
                Plugin.Log($"trap effect threw: {Name} -> {ex.Message}");
                return false;
            }
        }
    }

    internal static class TrapHandler
    {
        private const double ContextGraceSeconds = 30.0;
        private const double PendingTrapPollIntervalSeconds = 0.25;
        private const float StageEntryGraceSeconds = 4.0f;
        private static double _nextPendingTrapPollTime;
        private static string _lastStageKey = string.Empty;
        private static float _fieldOutOfCombatReadyTime;

        private static readonly object _lock = new object();

        private static readonly Dictionary<long, TrapDefinition> _byId =
            new Dictionary<long, TrapDefinition>();

        private static readonly Dictionary<string, TrapDefinition> _byName =
            new Dictionary<string, TrapDefinition>(StringComparer.Ordinal);

        private static TrapContext _notifiedContext = TrapContext.FieldOutOfCombat;
        private static DateTime _notifiedUtc = DateTime.MinValue;
        private static bool _installed;

        internal static int RegisteredCount
        {
            get { lock (_lock) return _byId.Count; }
        }

        internal static void Install()
        {
            lock (_lock)
            {
                if (_installed) return;
                _installed = true;

                Register(new TrapDefinition(FieldTraps.CostumeChangeTrapId, "Costume Change Trap",
                    TrapContext.FieldOutOfCombat, FieldTraps.CostumeChange));
                Register(new TrapDefinition(FieldTraps.LucyRocketTrapId, "Lucy Rocket Trap",
                    TrapContext.FieldOutOfCombat, FieldTraps.LucyRocket));
                Register(new TrapDefinition(FieldTraps.BunnyTrapId, "Bunny Trap",
                    TrapContext.FieldOutOfCombat, FieldTraps.BunnyTrap));

                Register(new TrapDefinition(CombatTraps.WellBreadTrapId, "Well-Bread Trap",
                    TrapContext.BattlePlayerTurn, CombatTraps.WellBread));
                Register(new TrapDefinition(CombatTraps.LetsGoGamblingTrapId, "Let's Go Gambling! Trap",
                    TrapContext.BattlePlayerTurn, CombatTraps.LetsGoGambling));

                Register(new TrapDefinition(InvestigatorSwapTrap.SwapTrapId, "Investigator Swap Trap",
                    TrapContext.CampfireStage, InvestigatorSwapTrap.Trigger));

                Register(new TrapDefinition(OopsAllLucyTrap.AllLucyTrapId, "Oops! All Lucy Trap",
                    TrapContext.CharSelectMain, OopsAllLucyTrap.Trigger));
            }
            FieldTraps.InstallBunnyLandingHook();
            Plugin.Log($"TrapHandler installed ({_byId.Count} traps)");
        }

        private static void Register(TrapDefinition definition)
        {
            _byId[definition.ItemId] = definition;
            _byName[definition.Name] = definition;
        }

        internal static bool IsTrapItemId(long itemId, out string trapName)
        {
            trapName = null;
            lock (_lock)
            {
                if (!_byId.TryGetValue(itemId, out var definition)) return false;
                trapName = definition.Name;
                return true;
            }
        }

        internal static bool TryHandleTrap(long itemId, string trapName)
        {
            if (!TryResolve(itemId, trapName, out var definition)) return false;

            if (IsContextActive(definition.Context) && IsSafeNow() && IsTrapContextReady(definition.Context))
            {
                bool fired = definition.Execute();
                string status = fired ? "fired" : "rejected";
                Plugin.Log($"trap {status}: {definition.Name}");
                return fired;
            }

            SaveStore.EnqueueTrap(definition.Name);
            Plugin.Log($"trap queued: {definition.Name}");
            return false;
        }

        internal static int TryFlushPendingTraps(TrapContext currentContext)
        {
            if (SaveStore.PendingTrapCount <= 0 || !IsContextActive(currentContext) || !IsSafeNow()) return 0;

            int fired = 0;
            var names = SaveStore.SnapshotPendingTraps();
            for (int i = 0; i < names.Count; i++)
            {
                if (!TryResolveByName(names[i], out var definition))
                {
                    DropPendingByName(names[i]);
                    continue;
                }
                if (definition.Context != currentContext) continue;
                if (!definition.Execute()) continue;
                fired++;
                if (!SaveStore.ConsumePendingTrap(definition.Name)) DropPendingByName(definition.Name);
            }

            if (fired > 0) Plugin.Log($"traps fired: {fired}");
            return fired;
        }

        internal static void NotifyContext(TrapContext context)
        {
            lock (_lock)
            {
                _notifiedContext = context;
                _notifiedUtc = DateTime.UtcNow;
            }
        }

        internal static bool IsContextActive(TrapContext context)
        {
            switch (context)
            {
                case TrapContext.FieldOutOfCombat:
                    return FieldSystem.instance != null && BattleSystem.instance == null && InDungeonStage();
                case TrapContext.BattlePlayerTurn:
                    return BattleSystem.instance != null;
                default:
                    lock (_lock)
                    {
                        if (_notifiedContext != context) return false;
                        return (DateTime.UtcNow - _notifiedUtc).TotalSeconds < ContextGraceSeconds;
                    }
            }
        }

        private static bool InDungeonStage()
        {
            var save = PlayData.TSavedata;
            if (save?.Party == null || save.Party.Count <= 0) return false;
            var stage = StageSystem.instance;
            if (stage?.StageData == null) return false;
            return !string.Equals(stage.StageData.Key, "Ark", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsSafeNow()
        {
            if (SaveStore.IsFlushInProgress || GameHooks.InSaveMigration || GameHooks.ShopPurchaseInProgress)
                return false;
            return SaveManager.NowData != null;
        }

        internal static bool StubEffect(string trapName)
        {
            ShowTrapBanner($"Trap: {trapName}");
            Plugin.Log($"trap stub executed: {trapName}");
            return true;
        }

        private static bool TryResolve(long itemId, string trapName, out TrapDefinition definition)
        {
            definition = null;
            lock (_lock)
            {
                if (_byId.TryGetValue(itemId, out var byId))
                {
                    definition = byId;
                    return true;
                }
                if (!string.IsNullOrEmpty(trapName)) return TryResolveByName(trapName, out definition);
            }
            return false;
        }

        private static bool TryResolveByName(string trapName, out TrapDefinition definition)
        {
            definition = null;
            if (string.IsNullOrEmpty(trapName)) return false;
            lock (_lock)
            {
                if (!_byName.TryGetValue(trapName, out var found)) return false;
                definition = found;
                return true;
            }
        }

        private static void DropPendingByName(string trapName)
        {
            var live = SaveStore.SnapshotPendingTraps();
            int index = live.IndexOf(trapName);
            if (index >= 0) SaveStore.RemovePendingTrapAt(index);
        }

        // stage-grace + banner machinery bolted on after the first field traps shipped

        internal static void Tick()
        {
            NoteStageEntry();
            FieldTraps.UpdateActiveEffects();
            TryFlushFieldTrapsOnCurrentFloor();
            WorldFlagManager.PumpPendingSave();
        }

        private static void NoteStageEntry()
        {
            try
            {
                string key = CurrentStageKey();
                if (string.Equals(key, _lastStageKey, StringComparison.Ordinal)) return;
                _lastStageKey = key;
                if (key.Length == 0) return;

                _fieldOutOfCombatReadyTime = Time.unscaledTime + StageEntryGraceSeconds;
                Plugin.Log($"TrapHandler: entered stage {key}");
            }
            catch (Exception ex)
            {
                Plugin.Log($"stage-entry detection failed: {ex.Message}");
            }
        }

        private static string CurrentStageKey()
        {
            var data = StageSystem.instance?.StageData;
            if (data == null || string.Equals(data.Key, "Ark", StringComparison.OrdinalIgnoreCase))
                return string.Empty;
            return data.Key ?? string.Empty;
        }

        private static bool IsTrapContextReady(TrapContext context) =>
            context != TrapContext.FieldOutOfCombat || Time.unscaledTime >= _fieldOutOfCombatReadyTime;

        private static void TryFlushFieldTrapsOnCurrentFloor()
        {
            if (SaveStore.PendingTrapCount <= 0)
            {
                _nextPendingTrapPollTime = 0.0;
                return;
            }

            if (!IsTrapContextReady(TrapContext.FieldOutOfCombat)) return;

            double now = Time.unscaledTime;
            if (now < _nextPendingTrapPollTime) return;
            _nextPendingTrapPollTime = now + PendingTrapPollIntervalSeconds;

            try
            {
                if (!IsContextActive(TrapContext.FieldOutOfCombat) || !IsSafeNow()) return;
                TryFlushPendingTraps(TrapContext.FieldOutOfCombat);
            }
            catch (Exception ex)
            {
                Plugin.Log($"field trap auto-flush failed: {ex.Message}");
            }
        }

        private static TrapBannerRenderer _banner;

        private static TrapBannerRenderer EnsureBannerRenderer()
        {
            if (_banner != null) return _banner;
            var go = new GameObject("ChronoArkAP_TrapBanner");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<Canvas>();
            go.AddComponent<CanvasGroup>();
            _banner = go.AddComponent<TrapBannerRenderer>();
            return _banner;
        }

        internal static void ShowTrapBanner(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            try
            {
                EnsureBannerRenderer()?.Show(message);
                Plugin.Log($"trap banner: {message}");
            }
            catch (Exception ex)
            {
                Plugin.Log($"trap banner failed: {ex.Message}");
            }
        }
    }

    internal sealed class TrapBannerRenderer : MonoBehaviour
    {
        internal const int BaseFontSize = 40;
        internal const int DesignFontSize = 40;

        private const float HoldSeconds = 1.5f;
        private const float FadeSeconds = 1.0f;

        internal static int ScaleFontSize(int designSize)
        {
            if (designSize <= 0) return BaseFontSize;
            float scaled = designSize * ((float)BaseFontSize / DesignFontSize);
            int final = Mathf.RoundToInt(scaled);
            return final < 1 ? 1 : final;
        }

        private GUIStyle _style;
        private CanvasGroup _group;
        private GUIContent _content;
        private Vector2 _contentSize;
        private string _message = string.Empty;
        private double _expireAt;
        private float _lastAlpha = -1f;

        internal void Show(string message)
        {
            string text = message ?? string.Empty;
            if (!string.Equals(text, _message, StringComparison.Ordinal))
            {
                _message = text;
                _content = null;
                _lastAlpha = -1f;
            }
            _expireAt = Time.unscaledTime + HoldSeconds + FadeSeconds;
        }

        private void EnsureStyle()
        {
            if (_style != null) return;
            _style = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = BaseFontSize,
                fontStyle = FontStyle.Bold,
                wordWrap = true,
                richText = true,
                normal = { textColor = Color.white }
            };
        }

        private void EnsureContent()
        {
            if (_content != null) return;
            _content = new GUIContent(_message);
            _contentSize = _style.CalcSize(_content);
        }

        private void EnsureGroup()
        {
            if (_group != null) return;
            _group = GetComponent<CanvasGroup>();
            if (_group == null) _group = gameObject.AddComponent<CanvasGroup>();
        }

        private void SetAlpha(float alpha)
        {
            if (_group == null || Mathf.Abs(alpha - _lastAlpha) < 0.002f) return;
            _lastAlpha = alpha;
            _group.alpha = alpha;
        }

        private void OnGUI()
        {
            if (string.IsNullOrEmpty(_message)) return;

            double remain = _expireAt - Time.unscaledTime;
            if (remain <= 0.0)
            {
                _message = string.Empty;
                _content = null;
                _lastAlpha = -1f;
                return;
            }

            EnsureStyle();
            EnsureContent();
            EnsureGroup();

            float alpha = remain < FadeSeconds ? (float)(remain / FadeSeconds) : 1f;
            SetAlpha(alpha);

            GUI.contentColor = new Color(0f, 0f, 0f, alpha);
            DrawShadowed();

            GUI.contentColor = new Color(1f, 1f, 1f, alpha);
            GUI.Label(RectFor(0f, 0f), _content, _style);
        }

        private void DrawShadowed()
        {
            GUI.Label(RectFor(2f, 2f), _content, _style);
            GUI.Label(RectFor(-2f, 2f), _content, _style);
            GUI.Label(RectFor(2f, -2f), _content, _style);
            GUI.Label(RectFor(-2f, -2f), _content, _style);
        }

        private Rect RectFor(float dx, float dy)
        {
            float width = Mathf.Min(_contentSize.x + 60f, Screen.width - 40f);
            float height = _contentSize.y + 24f;
            float x = (Screen.width - width) * 0.5f + dx;
            float y = Screen.height * 0.34f + dy;
            return new Rect(x, y, width, height);
        }
    }
}
