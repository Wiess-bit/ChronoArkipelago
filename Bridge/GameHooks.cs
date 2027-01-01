using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using ChronoArkAP.AP;
using ChronoArkAP.Traps;

namespace ChronoArkAP.Bridge
{
    internal static class GameHooks
    {
        public static bool InSaveMigration;

        public static bool ShopPurchaseInProgress;
        public static bool ShopCartInProgress;
        private static long _goldBeforeShopPurchase;
        private static int _shopCartDepth;

        // Engine Save() fires in bursts (one call per state change); fold each burst into a single write per window.
        private const int SaveCoalesceWindowMs = 1200;
        private static int _saveCoalesceLastExecTicks;
        private static int _saveCoalesceLastCallTicks;
        private static int _saveCoalesceSuppressed;
        private static bool _saveCoalesceBypass;

        public static void Install(Harmony harmony)
        {
            PatchBossKillAdd(harmony);
            PatchSaveMigrationGuards(harmony);
            PatchRunStart(harmony);
            PatchPlayDataInit(harmony);
            PatchAzarChatter(harmony);
            PatchTutorialSuppression(harmony);
            PatchDialogueActivate(harmony);
            PatchCharSelectApply(harmony);
            PatchCharSelectLifecycle(harmony);
            PatchCharSelectClick(harmony);
            PatchXmlSerializeDiagnostic(harmony);
            PatchItemTooltip(harmony);
            PatchBuyButtonClick(harmony);
            PatchArkUpgradeClick(harmony);
            PatchNoOpLabSkillUnlocks(harmony);
            PatchUnlockWindowPopups(harmony);
            PatchFreeModeNoticePopup(harmony);
            LabShopBinding.Install(harmony);
            RewardBinding.Install(harmony);
            CharacterLock.Install(harmony);
            GameStartGate.Install(harmony);
            ScrollImagePadding.Install(harmony);
            LootEligibility.Install(harmony);
            ChronoArkAP.UI.APOObjectiveTracker.Install(harmony);
            TrapHandler.Install();
            PatchTrapContextHooks(harmony);
            PatchUnlockWindowStart(harmony);
            Plugin.Log("GameHooks installed");
        }

        private static void PatchRunStart(Harmony harmony)
        {
            // typo in game assembly: RogurLikeGameStart
            var target = AccessTools.Method(typeof(FieldSystem), nameof(FieldSystem.RogurLikeGameStart), Type.EmptyTypes);
            if (target == null)
            {
                Plugin.Log("failed to patch FieldSystem.RogurLikeGameStart");
                return;
            }

            harmony.Patch(target, postfix: new HarmonyMethod(typeof(GameHooks), nameof(RunStartPostfix)));
            Plugin.Log("patched FieldSystem.RogurLikeGameStart");
        }

        private static void PatchPlayDataInit(Harmony harmony)
        {
            var target = AccessTools.Method(typeof(PlayData), nameof(PlayData.init), Type.EmptyTypes);
            if (target == null)
            {
                Plugin.Log("failed to patch PlayData.init");
                return;
            }

            harmony.Patch(target, postfix: new HarmonyMethod(typeof(GameHooks), nameof(PlayDataInitPostfix)));
            Plugin.Log("patched PlayData.init");
        }

        public static void PlayDataInitPostfix()
        {
            try
            {
                StartingBonuses.ResetRunStartingBonus();
                OopsAllLucyTrap.EnsureLucyClones();
            }
            catch (Exception ex)
            {
                Plugin.Log($"PlayData.init postfix error: {ex}");
            }
        }

        public static void RunStartPostfix()
        {
            try
            {
                LucyDollTracker.Reset();
                StartStorage.RunStarted();
                ReplacementPatches.ResetRunCounter();
                APTables.ResetOfferedPoolSlots();
                NotifyTrapContext(TrapContext.FieldOutOfCombat);
            }
            catch (Exception ex)
            {
                Plugin.Log($"RunStart postfix error: {ex}");
            }
        }

        private static void NotifyTrapContext(TrapContext context)
        {
            try
            {
                TrapHandler.NotifyContext(context);
                TrapHandler.TryFlushPendingTraps(context);
            }
            catch (Exception ex)
            {
                Plugin.Log($"trap context notify error ({context}): {ex}");
            }
        }

        private static void PatchTrapContextHooks(Harmony harmony)
        {
            PatchTrapContextMethod(harmony, typeof(CampUI), nameof(CampUI.CampUIOn),
                new[] { typeof(bool) }, nameof(TrapCampfireContextPostfix));
            PatchTrapContextMethod(harmony, typeof(BattleActWindow), nameof(BattleActWindow.Draw),
                new[] { typeof(BattleTeam), typeof(bool) }, nameof(TrapBattleContextPostfix));
        }

        private static void PatchTrapContextMethod(Harmony harmony, Type ownerType, string methodName,
            Type[] argTypes, string postfixName)
        {
            var target = AccessTools.Method(ownerType, methodName, argTypes);
            if (target == null)
            {
                Plugin.Log($"failed to patch {ownerType.Name}.{methodName}");
                return;
            }

            harmony.Patch(target, postfix: new HarmonyMethod(typeof(GameHooks), postfixName));
            Plugin.Log($"patched {ownerType.Name}.{methodName}");
        }

        public static void TrapCampfireContextPostfix() => NotifyTrapContext(TrapContext.CampfireStage);

        public static void TrapBattleContextPostfix()
        {
            if (BattleSystem.instance == null) return;
            NotifyTrapContext(TrapContext.BattlePlayerTurn);
        }

        private static void PatchBuyButtonClick(Harmony harmony)
        {
            var target = AccessTools.Method(typeof(BuyWindow), nameof(BuyWindow.BuyButtonClick), Type.EmptyTypes);
            if (target == null)
            {
                Plugin.Log("failed to patch BuyWindow.BuyButtonClick");
                return;
            }

            harmony.Patch(target,
                prefix: new HarmonyMethod(typeof(GameHooks), nameof(BuyButtonClickPrefix)),
                postfix: new HarmonyMethod(typeof(GameHooks), nameof(BuyButtonClickPostfix)));
            Plugin.Log("patched BuyWindow.BuyButtonClick");

            PatchShopCartAdd(harmony);
        }

        private static void PatchShopCartAdd(Harmony harmony)
        {
            var cartTarget = FindSingleMethodByName(typeof(BuyWindow), nameof(BuyWindow.ToCashDesk));
            if (cartTarget == null)
            {
                Plugin.Log("failed to patch BuyWindow.ToCashDesk");
                return;
            }

            harmony.Patch(cartTarget,
                prefix: new HarmonyMethod(typeof(GameHooks), nameof(ShopCartPrefix)),
                finalizer: new HarmonyMethod(typeof(GameHooks), nameof(ShopCartFinalizer)));
            Plugin.Log("patched BuyWindow.ToCashDesk");
        }

        private static MethodInfo FindSingleMethodByName(Type owner, string name)
        {
            if (owner == null || string.IsNullOrEmpty(name)) return null;
            MethodInfo found = null;
            foreach (var m in owner.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (!string.Equals(m.Name, name, StringComparison.Ordinal)) continue;
                if (found != null) return null;
                found = m;
            }
            return found;
        }

        public static void ShopCartPrefix()
        {
            _shopCartDepth++;
            ShopCartInProgress = true;
        }

        public static void ShopCartFinalizer()
        {
            if (_shopCartDepth > 0) _shopCartDepth--;
            if (_shopCartDepth <= 0)
            {
                _shopCartDepth = 0;
                ShopCartInProgress = false;
            }
        }

        public static void BuyButtonClickPrefix()
        {
            try { _goldBeforeShopPurchase = PlayData.Gold; }
            catch { _goldBeforeShopPurchase = 0; }
            ShopPurchaseInProgress = true;
        }

        public static void BuyButtonClickPostfix()
        {
            try
            {
                ShopPurchaseInProgress = false;
                long goldAfter = 0;
                try { goldAfter = PlayData.Gold; } catch { }
                if (goldAfter >= _goldBeforeShopPurchase) return;
                TryClaimShopCheck($"shop purchase (gold {_goldBeforeShopPurchase} -> {goldAfter})");
                FlushMetaSave("hub shop purchase");
            }
            catch (Exception ex)
            {
                ShopPurchaseInProgress = false;
                Plugin.Log($"BuyButtonClick postfix error: {ex}");
            }
        }

        private static long _metaSaveFlushes;

        internal static void FlushMetaSave(string reason)
        {
            try
            {
                var inst = SaveManager.savemanager;
                if (inst == null) return;
                inst.Save();
                _metaSaveFlushes++;
                if (_metaSaveFlushes <= 3 || _metaSaveFlushes % 50 == 0)
                    Plugin.Log($"meta-save flushed ({_metaSaveFlushes}x): {reason}");
            }
            catch (Exception ex)
            {
                Plugin.Log($"meta-save flush failed ({reason}): {ex.Message}");
            }
        }

        private static long _timeMoneyBeforeUpgradeClick;

        private static void PatchArkUpgradeClick(Harmony harmony)
        {
            var target = AccessTools.Method(typeof(ArkUpgradeButton), nameof(ArkUpgradeButton.Click), Type.EmptyTypes);
            if (target == null)
            {
                Plugin.Log("failed to patch ArkUpgradeButton.Click()");
                return;
            }

            harmony.Patch(target,
                prefix: new HarmonyMethod(typeof(GameHooks), nameof(ArkUpgradeClickPrefix)),
                postfix: new HarmonyMethod(typeof(GameHooks), nameof(ArkUpgradeClickPostfix)));
            Plugin.Log("patched ArkUpgradeButton.Click");
        }

        public static void ArkUpgradeClickPrefix() => _timeMoneyBeforeUpgradeClick = ReadTimeMoney();

        public static void ArkUpgradeClickPostfix()
        {
            try
            {
                long before = _timeMoneyBeforeUpgradeClick;
                long after = ReadTimeMoney();
                if (before < 0 || after < 0 || after >= before) return;
                TryClaimShopCheck($"lab purchase (TimeMoney {before} -> {after})");
                FlushMetaSave("lab purchase");
            }
            catch (Exception ex)
            {
                Plugin.Log($"ArkUpgradeClick postfix error: {ex}");
            }
        }

        private static long ReadTimeMoney()
        {
            var nowData = SaveManager.NowData;
            if (nowData == null) return -1;
            return nowData.TimeMoney;
        }

        internal static bool TryGrantTimeMoney(long amount)
        {
            try
            {
                if (amount <= 0) return false;
                var nowData = SaveManager.NowData;
                if (nowData == null) return false;
                long current = nowData.TimeMoney;
                nowData.TimeMoney = Convert.ToInt32(current + amount);
                WorldFlagManager.SaveNowDataDebounced();
                Plugin.Log($"TimeMoney granted: {amount} ({current} -> {current + amount})");
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log($"TryGrantTimeMoney failed: {ex.Message}");
                return false;
            }
        }

        private static void PatchBossKillAdd(Harmony harmony)
        {
            // typo in game assembly: BossKIllAdd
            var target = AccessTools.Method(typeof(Statistics), nameof(Statistics.BossKIllAdd), new[] { typeof(string) });
            if (target == null)
            {
                Plugin.Log("failed to patch Statistics.BossKIllAdd");
                return;
            }

            harmony.Patch(target, postfix: new HarmonyMethod(typeof(GameHooks), nameof(BossKillAddPostfix)));
            Plugin.Log("patched Statistics.BossKIllAdd");
        }

        public static void BossKillAddPostfix(string Key)
        {
            try
            {
                if (InSaveMigration) return;
                ItemBridge.EnqueueBossCheck(Key);
                ItemBridge.NoteTargetBossKill(Key);
            }
            catch (Exception ex)
            {
                Plugin.Log($"BossKillAdd postfix error: {ex}");
            }
        }

        private static void PatchItemTooltip(Harmony harmony)
        {
            var target = AccessTools.Method(typeof(ToolTipWindow), nameof(ToolTipWindow.itemTooltip),
                new[] { typeof(Transform), typeof(ItemBase) });
            if (target == null)
            {
                Plugin.Log("failed to patch ToolTipWindow.itemTooltip");
                return;
            }

            harmony.Patch(target, postfix: new HarmonyMethod(typeof(GameHooks), nameof(ItemTooltipPostfix)));
            Plugin.Log("patched ToolTipWindow.itemTooltip");
        }

        public static void ItemTooltipPostfix(GameObject __result, Transform trans, ItemBase Item)
        {
            try
            {
                if (__result == null || Item == null) return;
                var key = Item.itemkey;
                if (string.IsNullOrEmpty(key)) return;

                if (APTables.IsAPPlaceholderKey(key))
                {
                    if (RewardBinding.TryGetOwnMaskKey(Item, out string ownKey) && !string.IsNullOrEmpty(ownKey))
                    {
                        string body = RewardBinding.ResolveOwnKeyTooltipBody(ownKey);

                        string ownOwnerName = "?";
                        if (RewardBinding.TryGet(Item, out int ownPid) && ownPid > 0 &&
                            APConnection.TryGetScoutOwner(ownPid, out int ownOwner))
                        {
                            var ownName = APConnection.GetSlotName(ownOwner);
                            if (!string.IsNullOrEmpty(ownName)) ownOwnerName = ownName;
                        }

                        string ownRewardName = "?";
                        int ownFlags = 0;
                        if (ownPid > 0 && APConnection.TryGetScoutItemInfo(ownPid, out string ownScouted, out ownFlags))
                        {
                            if (!string.IsNullOrEmpty(ownScouted)) ownRewardName = ownScouted;
                        }

                        string ownText = $"{body}\n[AP Check]\n{APTables.ScoutRewardLine(ownOwnerName, ownRewardName, ownFlags)}";

                        var ownTtw = __result.GetComponent<ToolTipWindow>();
                        if (ownTtw?.Description != null)
                            ownTtw.Description.text = ownText;
                    }
                    else if (RewardBinding.TryGet(Item, out int pid) && pid > 0)
                    {
                        string pOwnerName = "?";
                        if (APConnection.TryGetScoutOwner(pid, out int pOwner))
                        {
                            var pn = APConnection.GetSlotName(pOwner);
                            if (!string.IsNullOrEmpty(pn)) pOwnerName = pn;
                        }

                        string pRewardName = "?";
                        int pflags = 0;
                        if (APConnection.TryGetScoutItemInfo(pid, out string pScouted, out pflags))
                        {
                            if (!string.IsNullOrEmpty(pScouted)) pRewardName = pScouted;
                        }

                        string ptext = "Multi-World Item\n" + APTables.ScoutRewardLine(pOwnerName, pRewardName, pflags);

                        var ptw = __result.GetComponent<ToolTipWindow>();
                        if (ptw?.Description != null)
                            ptw.Description.text = ptext;
                    }
                    return;
                }

                if (!APTables.IsAPItemKey(key) || StartStorage.Contains(key)) return;
                var inv = PartyInventory.InvenM;
                if (inv != null && inv.FindItem(key) > 0) return;

                if (!RewardBinding.TryGet(Item, out int checkId) || checkId == 0) return;

                string ownerName = "?";
                if (APConnection.TryGetScoutOwner(checkId, out int owner))
                {
                    var n = APConnection.GetSlotName(owner);
                    if (!string.IsNullOrEmpty(n)) ownerName = n;
                }

                string rewardName = key;
                int flags = 0;
                if (APConnection.TryGetScoutItemInfo(checkId, out string scouted, out flags))
                {
                    if (!string.IsNullOrEmpty(scouted)) rewardName = scouted;
                }

                string text = "[AP Check]\n" + APTables.ScoutRewardLine(ownerName, rewardName, flags);

                var tt = __result.GetComponent<ToolTipWindow>();
                if (tt?.Description != null)
                    tt.Description.text = string.IsNullOrEmpty(tt.Description.text) ? text : $"{tt.Description.text}\n{text}";
            }
            catch (Exception ex)
            {
                Plugin.Log($"ItemTooltip postfix error: {ex.Message}");
            }
        }

        private static void PatchAzarChatter(Harmony harmony)
        {
            var target = AccessTools.Method(typeof(ArkCode), nameof(ArkCode.TalkAzar), Type.EmptyTypes);
            if (target == null)
            {
                Plugin.Log("failed to patch ArkCode.TalkAzar");
                return;
            }

            harmony.Patch(target, prefix: new HarmonyMethod(typeof(GameHooks), nameof(AzarTalkPrefix)));
            Plugin.Log("patched ArkCode.TalkAzar");
        }

        public static bool AzarTalkPrefix() => false;

        private static void PatchTutorialSuppression(Harmony harmony)
        {
            PatchSkipMethod(harmony, typeof(TutorialSystem), nameof(TutorialSystem.TutorialFlag),
                new[] { typeof(int) });
            PatchSkipMethod(harmony, typeof(DialogueMap_AzarRoom), nameof(DialogueMap_AzarRoom.TutoOn), null);
        }

        private static void PatchSkipMethod(Harmony harmony, Type ownerType, string methodName, Type[] args)
        {
            var target = AccessTools.Method(ownerType, methodName, args ?? Type.EmptyTypes);
            if (target == null)
            {
                Plugin.Log($"failed to patch {ownerType.Name}.{methodName}");
                return;
            }

            harmony.Patch(target, prefix: new HarmonyMethod(typeof(GameHooks), nameof(SkipPrefix)));
            Plugin.Log($"patched {ownerType.Name}.{methodName}");
        }

        public static bool SkipPrefix() => false;

        private static void PatchNoOpLabSkillUnlocks(Harmony harmony)
        {
            // typo in game assembly: AddLucySKillUnlock
            PatchSkipMethod(harmony, typeof(PlayData), nameof(PlayData.AddLucySKillUnlock), null);
            PatchSkipMethod(harmony, typeof(PlayData), nameof(PlayData.AddPublicSkillUnlock), null);
        }

        public static void ApplyUnlockedLabSkillsToNowData()
        {
            var now = SaveManager.NowData;
            if (now == null) return;
            var lists = now.unlockList;

            foreach (var key in SaveStore.SnapshotApUnlockedLabSkills())
            {
                if (!APTables.IsLabSkillKey(key)) continue;
                var list = APTables.IsLabSkillPublicKey(key)
                    ? lists.PublicSkillKey
                    : lists.LucySkillKey;
                if (list != null && !list.Contains(key))
                    list.Add(key);
            }
        }

        public static void StripNonApLabSkillsFromNowData()
        {
            var now = SaveManager.NowData;
            if (now == null) return;
            var lists = now.unlockList;
            StripNonApLabSkillKeys(lists.LucySkillKey);
            StripNonApLabSkillKeys(lists.PublicSkillKey);
        }

        public static void SeedMirrorSkinUnlock()
        {
            try
            {
                var items = SaveManager.NowData?.unlockList.UnlockItems;
                if (items != null && !items.Contains("skin_3"))
                    items.Add("skin_3");
            }
            catch (Exception ex)
            {
                Plugin.Log($"SeedMirrorSkinUnlock failed: {ex.Message}");
            }
        }

        private static void StripNonApLabSkillKeys(List<string> list)
        {
            if (list == null) return;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var key = list[i];
                if (APTables.IsLabSkillKey(key) && !SaveStore.IsApUnlockedLabSkill(key))
                    list.RemoveAt(i);
            }
        }

        private static void PatchDialogueActivate(Harmony harmony)
        {
            var target = AccessTools.Method(typeof(Dialogue), nameof(Dialogue.Activate), Type.EmptyTypes);
            if (target == null)
            {
                Plugin.Log("failed to patch Dialogue.Activate");
                return;
            }

            _dialogueTreeField = typeof(Dialogue).GetField("tree"); // private in game assembly
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(GameHooks), nameof(DialogueActivatePrefix)));
            Plugin.Log("patched Dialogue.Activate");
        }

        private static FieldInfo _dialogueTreeField;
        private static readonly HashSet<string> _dialoguesSuppressed = new HashSet<string>();

        private static readonly string[] _suppressedDialoguePrefixes =
            { "LucyStory_LucyRoomAzarTalk", "Story_Lucy_5_Leryn", "Story_DLC_0" };

        public static bool DialogueActivatePrefix(object __instance)
        {
            try
            {
                if (_dialogueTreeField != null && __instance != null)
                {
                    if (_dialogueTreeField.GetValue(__instance) is UnityEngine.Object tree)
                    {
                        var name = tree.name;
                        if (!string.IsNullOrEmpty(name) && IsSuppressedDialogueTree(name))
                        {
                            if (_dialoguesSuppressed.Add(name))
                                Plugin.Log($"suppressed dialogue tree: {name}");
                            return false;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log($"DialogueActivatePrefix error: {ex}");
            }
            return true;
        }

        private static bool IsSuppressedDialogueTree(string name)
        {
            for (int i = 0; i < _suppressedDialoguePrefixes.Length; i++)
            {
                if (name.StartsWith(_suppressedDialoguePrefixes[i], StringComparison.Ordinal)) return true;
            }
            return false;
        }

        public static void MarkAllTutorialsDone()
        {
            var nowData = SaveManager.NowData;
            if (nowData == null) return;

            var flags = nowData.TutorialFlags;
            if (flags != null)
            {
                for (int i = 0; i < flags.Count; i++)
                {
                    if (!flags[i]) flags[i] = true;
                }
            }

            nowData.TutorialEnd = true;
            nowData.Try1Ark = false;
            nowData.ViewDream1 = true;
            nowData.ViewLoop = true;
            nowData.ViewReti = true;
        }

        private static FieldInfo _charSelectNumField;
        private static FieldInfo _charSelectSelectedField;
        private static FieldInfo _charSelectApplyOnField;
        private static FieldInfo _charSelectApplyBtnField;
        private static FieldInfo _charSelectRecruitBtnField;

        private static bool _rosterDirty;
        private static object _lastCharSelectInstance;

        private static void PatchCharSelectApply(Harmony harmony)
        {
            // Update() is private in the game assembly
            var target = AccessTools.Method(typeof(CharSelectMainUIV2), "Update", Type.EmptyTypes);
            if (target == null)
            {
                Plugin.Log("failed to patch CharSelectMainUIV2.Update");
                return;
            }

            _charSelectNumField = typeof(CharSelectMainUIV2).GetField("SelectNum", BindingFlags.Instance | BindingFlags.NonPublic); // private in game assembly
            _charSelectSelectedField = typeof(CharSelectMainUIV2).GetField(nameof(CharSelectMainUIV2.Selected));
            _charSelectApplyOnField = typeof(CharSelectMainUIV2).GetField(nameof(CharSelectMainUIV2.ApplyOn));
            _charSelectApplyBtnField = typeof(CharSelectMainUIV2).GetField(nameof(CharSelectMainUIV2.ApplyBtn));
            _charSelectRecruitBtnField = typeof(CharSelectMainUIV2).GetField(nameof(CharSelectMainUIV2.RecruitBtn));

            harmony.Patch(target, postfix: new HarmonyMethod(typeof(GameHooks), nameof(CharSelectUpdatePostfix)));
            Plugin.Log("patched CharSelectMainUIV2.Update");

            var apply = AccessTools.Method(typeof(CharSelectMainUIV2), nameof(CharSelectMainUIV2.Apply), Type.EmptyTypes);
            if (apply == null)
            {
                Plugin.Log("failed to patch CharSelectMainUIV2.Apply");
            }
            else
            {
                harmony.Patch(apply, prefix: new HarmonyMethod(typeof(GameHooks), nameof(ApplyPrefix)));
                Plugin.Log("patched CharSelectMainUIV2.Apply");
            }
        }

        private static void PatchCharSelectLifecycle(Harmony harmony)
        {
            int patched = 0;

            var selfDestroy = typeof(CharSelectMainUIV2).GetMethod(nameof(CharSelectMainUIV2.SelfDestroy),
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (selfDestroy != null)
            {
                harmony.Patch(selfDestroy,
                    postfix: new HarmonyMethod(typeof(GameHooks), nameof(CharSelectLifecyclePostfix)));
                patched++;
            }
            else
            {
                Plugin.Log("failed to patch CharSelectMainUIV2.SelfDestroy");
            }

            // global:: because the ChronoArkAP.UI namespace shadows the game's UI type; OnDestroy is private
            var onDestroy = typeof(global::UI).GetMethod("OnDestroy",
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (onDestroy != null)
            {
                harmony.Patch(onDestroy,
                    postfix: new HarmonyMethod(typeof(GameHooks), nameof(CharSelectLifecyclePostfix)));
                patched++;
            }
            else
            {
                Plugin.Log("failed to patch UI.OnDestroy");
            }

            Plugin.Log($"patched CharSelectMainUIV2 lifecycle x{patched}");
        }

        public static void CharSelectLifecyclePostfix(object __instance)
        {
            try
            {
                if (ReferenceEquals(_lastCharSelectInstance, __instance))
                {
                    _lastCharSelectInstance = null;
                    _rosterDirty = false;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log($"CharSelect lifecycle postfix failed: {ex.Message}");
            }
        }

        private static void PatchXmlSerializeDiagnostic(Harmony harmony)
        {
            var target = AccessTools.Method(
                typeof(System.Xml.Serialization.XmlSerializer), nameof(System.Xml.Serialization.XmlSerializer.Serialize),
                new[] { typeof(System.IO.TextWriter), typeof(object) });
            if (target == null)
            {
                Plugin.Log("failed to patch XmlSerializer.Serialize");
                return;
            }
            harmony.Patch(target, finalizer: new HarmonyMethod(typeof(GameHooks), nameof(XmlSerializeFinalizer)));
            Plugin.Log("patched XmlSerializer.Serialize");
        }

        public static void XmlSerializeFinalizer(Exception __exception)
        {
            if (__exception != null)
                Plugin.Log($"XmlSerializer.Serialize(TextWriter, object) threw: {__exception}");
        }

        private static FieldInfo _csBtnData, _csBtnIndex, _csBtnIsBox, _csBtnMain, _csBtnLock, _csBtnLockObj;
        private static FieldInfo _csMainRecruitUpdate, _csMainCharButtons;
        private static bool _lucyWasInSlot;

        private static void PatchCharSelectClick(Harmony harmony)
        {
            var target = typeof(CharSelectButtonV2).GetMethod(nameof(CharSelectButtonV2.Click));
            if (target == null)
            {
                Plugin.Log("failed to patch CharSelectButtonV2.Click");
                return;
            }

            _csBtnData = typeof(CharSelectButtonV2).GetField(nameof(CharSelectButtonV2.data));
            _csBtnIndex = typeof(CharSelectButtonV2).GetField(nameof(CharSelectButtonV2.Index));
            _csBtnIsBox = typeof(CharSelectButtonV2).GetField(nameof(CharSelectButtonV2.isBox));
            _csBtnMain = typeof(CharSelectButtonV2).GetField(nameof(CharSelectButtonV2.Main));
            _csBtnLock = typeof(CharSelectButtonV2).GetField(nameof(CharSelectButtonV2.Lock));
            _csBtnLockObj = typeof(CharSelectButtonV2).GetField(nameof(CharSelectButtonV2.LockObj));
            _csMainRecruitUpdate = typeof(CharSelectMainUIV2)
                .GetField("RecruitUpdate", BindingFlags.Instance | BindingFlags.NonPublic); // private in game assembly
            _csMainCharButtons = typeof(CharSelectMainUIV2).GetField(nameof(CharSelectMainUIV2.CharButtons));

            harmony.Patch(target,
                prefix: new HarmonyMethod(typeof(GameHooks), nameof(CharSelectClickPrefix)),
                postfix: new HarmonyMethod(typeof(GameHooks), nameof(CharSelectClickPostfix)));
            Plugin.Log("patched CharSelectButtonV2.Click");
        }

        private static bool LucySlotFilled(object main, int lucyIndex)
        {
            if (main == null || _csBtnData == null) return false;
            var selected = ((CharSelectMainUIV2)main).Selected;
            if (selected == null) return false;
            for (int i = 0; i < selected.Count; i++)
            {
                var slot = selected[i];
                if (slot != null && slot.gameObject != null && slot.gameObject.activeSelf && slot.CharacterNum == lucyIndex)
                    return true;
            }
            return false;
        }

        public static void CharSelectClickPrefix(object __instance)
        {
            try
            {
                _lucyWasInSlot = IsLucyButton(__instance) && LucySlotFilled(MainOf(__instance), IndexOf(__instance));
            }
            catch (Exception ex)
            {
                Plugin.Log($"CharSelectClick prefix error: {ex}");
            }
        }

        public static void CharSelectClickPostfix(object __instance)
        {
            try
            {
                if (!IsLucyButton(__instance)) return;
                var main = MainOf(__instance);
                if (main == null) return;
                int lucyIndex = IndexOf(__instance);
                if (LucySlotFilled(main, lucyIndex) || _lucyWasInSlot) return;

                var ui = (CharSelectMainUIV2)main;
                ui.Input(lucyIndex);

                if (!LucySlotFilled(main, lucyIndex))
                {
                    var slots = ui.Selected;
                    for (int i = 0; i < slots.Count; i++)
                    {
                        var slot = slots[i];
                        if (slot != null && slot.gameObject != null && slot.gameObject.activeSelf && slot.CharacterNum == -1)
                        {
                            slot.Input(lucyIndex);
                            break;
                        }
                    }
                    _csMainRecruitUpdate?.SetValue(ui, true);
                }
                Plugin.Log($"Lucy click: filled party slot {lucyIndex}");
            }
            catch (Exception ex)
            {
                Plugin.Log($"CharSelectClick postfix error: {ex}");
            }
        }

        private static FieldInfo _gdeKeyField;
        private static PropertyInfo _gdeKeyProp;

        private static string KeyOf(object data)
        {
            if (data == null) return null;
            var t = data.GetType();
            if (_gdeKeyField == null)
            {
                for (var bt = t; bt != null; bt = bt.BaseType)
                {
                    _gdeKeyField = bt.GetField("_key", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    if (_gdeKeyField != null) break;
                }
            }
            if (_gdeKeyField != null)
            {
                var k = _gdeKeyField.GetValue(data) as string;
                if (!string.IsNullOrEmpty(k)) return k;
            }
            if (_gdeKeyProp == null) _gdeKeyProp = t.GetProperty("Key");
            return _gdeKeyProp?.GetValue(data) as string;
        }

        private static bool IsLucyButton(object btn) =>
            btn != null && _csBtnData != null && KeyOf(_csBtnData.GetValue(btn)) == CharacterLock.LucyKey;

        private static object MainOf(object btn) => _csBtnMain?.GetValue(btn);

        private static int IndexOf(object btn) =>
            _csBtnIndex?.GetValue(btn) is int i ? i : -1;

        public static void CharSelectUpdatePostfix(object __instance)
        {
            try
            {
                if (!(__instance is MonoBehaviour ui)) return;

                var applyOnField = _charSelectApplyOnField;
                var applyBtn = applyOnField != null
                    ? _charSelectApplyBtnField?.GetValue(ui) as GameObject
                    : null;
                var recruitBtn = _charSelectRecruitBtnField?.GetValue(ui) as GameObject;

                int filled = CountFilledSelection(_charSelectSelectedField, __instance);
                if (filled != 0)
                {
                    applyOnField?.SetValue(ui, true);
                    if (applyBtn != null && !applyBtn.activeSelf) applyBtn.SetActive(true);
                    if (recruitBtn != null && recruitBtn.activeSelf) recruitBtn.SetActive(false);
                }
                else
                {
                    applyOnField?.SetValue(ui, false);
                    if (applyBtn != null && applyBtn.activeSelf) applyBtn.SetActive(false);
                }

                if (_rosterDirty || !ReferenceEquals(_lastCharSelectInstance, __instance))
                {
                    _rosterDirty = false;
                    _lastCharSelectInstance = __instance;
                    RefreshApUnlockedRosterVisuals(__instance);
                }
                NotifyTrapContext(TrapContext.CharSelectMain);
            }
            catch (Exception ex)
            {
                Plugin.Log($"CharSelectUpdate postfix error: {ex}");
            }
        }

        internal static void MarkRosterDirty() => _rosterDirty = true;

        internal static void CloseActiveCharSelect()
        {
            try
            {
                if (!(_lastCharSelectInstance is CharSelectMainUIV2 ui)) return;
                ui.SelfDestroy();
                _lastCharSelectInstance = null;
                _rosterDirty = false;
            }
            catch (Exception ex)
            {
                Plugin.Log($"CloseActiveCharSelect failed: {ex}");
            }
        }

        private static void RefreshApUnlockedRosterVisuals(object main)
        {
            if (main == null || _csMainCharButtons == null || _csBtnData == null
                || _csBtnLock == null || _csBtnLockObj == null) return;
            if (!(_csMainCharButtons.GetValue(main) is System.Collections.IEnumerable buttons)) return;
            foreach (var btn in buttons)
            {
                try
                {
                    if (btn == null) continue;
                    if (!SaveStore.IsApUnlockedCharacter(KeyOf(_csBtnData.GetValue(btn)))) continue;
                    if (!(_csBtnLock.GetValue(btn) is bool locked) || !locked) continue;
                    _csBtnLock.SetValue(btn, false);
                    var lockObj = _csBtnLockObj.GetValue(btn) as GameObject;
                    if (lockObj != null && lockObj.activeSelf) lockObj.SetActive(false);
                }
                catch { }
            }
        }

        private static int CountFilledSelection(FieldInfo selectedField, object main)
        {
            if (main == null || selectedField == null) return -1;
            if (!(selectedField.GetValue(main) is List<SelectedAllyV2> selected)) return -1;
            int filled = 0;
            for (int i = 0; i < selected.Count; i++)
            {
                var sel = selected[i];
                if (sel != null && sel.gameObject != null && sel.gameObject.activeSelf && sel.CharacterNum != -1)
                    filled++;
            }
            return filled;
        }

        public static bool ApplyPrefix(object __instance)
        {
            try
            {
                if (__instance == null || _charSelectNumField == null) return true;
                int filled = CountFilledSelection(_charSelectSelectedField, __instance);
                if (filled == 0)
                {
                    ToastOverlay.Show("Select at least 1 unlocked investigator to start a run.", false);
                    return false;
                }
                if (filled >= 0) _charSelectNumField.SetValue(__instance, filled);
            }
            catch (Exception ex)
            {
                Plugin.Log($"ApplyPrefix error: {ex}");
            }
            return true;
        }

        private static void PatchSaveMigrationGuards(Harmony harmony)
        {
            PatchWithMigrationFlag(harmony, nameof(SaveManager.Load), Type.EmptyTypes);
            PatchWithMigrationFlag(harmony, "VersionUpdate", new[] { typeof(int) }); // private in game assembly
            PatchTutorialFlagsOnLoad(harmony);
            PatchSkinUnlockOnLoad(harmony);
            PatchSaveCoalescer(harmony);
        }

        private static void PatchSaveCoalescer(Harmony harmony)
        {
            var target = AccessTools.Method(typeof(SaveManager), nameof(SaveManager.Save), Type.EmptyTypes);
            if (target == null)
            {
                Plugin.Log("failed to patch SaveManager.Save()");
                return;
            }
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(GameHooks), nameof(SaveCoalescePrefix)));
            Plugin.Log("patched SaveManager.Save");
        }

        // Suppresses engine writes inside the burst window; ForceSaveFlush bypasses to persist the settled state.
        public static bool SaveCoalescePrefix(object __instance)
        {
            int now = Environment.TickCount;
            _saveCoalesceLastCallTicks = now;
            if (_saveCoalesceBypass)
            {
                if (_saveCoalesceSuppressed > 0)
                {
                    Plugin.Log($"save coalesce: bypass flush, folded {_saveCoalesceSuppressed} write(s)");
                    _saveCoalesceSuppressed = 0;
                }
                _saveCoalesceLastExecTicks = now;
                return true;
            }
            if (_saveCoalesceLastExecTicks > 0 && now - _saveCoalesceLastExecTicks < SaveCoalesceWindowMs)
            {
                _saveCoalesceSuppressed++;
                return false;
            }
            if (_saveCoalesceSuppressed > 0)
            {
                Plugin.Log($"save coalesce: burst settled, folded {_saveCoalesceSuppressed} write(s)");
                _saveCoalesceSuppressed = 0;
            }
            _saveCoalesceLastExecTicks = now;
            return true;
        }

        internal static void ForceSaveFlush()
        {
            _saveCoalesceBypass = true;
            try
            {
                SaveManager.savemanager?.Save();
            }
            catch { }
            finally
            {
                _saveCoalesceBypass = false;
                _saveCoalesceSuppressed = 0;
            }
            SaveStore.FlushIfDirty();
        }

        private static void PatchTutorialFlagsOnLoad(Harmony harmony)
        {
            var target = AccessTools.Method(typeof(SaveManager), nameof(SaveManager.Load), Type.EmptyTypes);
            if (target == null)
            {
                Plugin.Log("failed to patch SaveManager.Load()");
                return;
            }
            harmony.Patch(target, postfix: new HarmonyMethod(typeof(GameHooks), nameof(LoadSaveTutorialPostfix)));
            Plugin.Log("patched SaveManager.Load");
        }

        public static void LoadSaveTutorialPostfix()
        {
            MarkAllTutorialsDone();
            SeedMirrorSkinUnlock();
        }

        private static void PatchSkinUnlockOnLoad(Harmony harmony)
        {
            int patched = 0;
            patched += PatchMethodPostfix(harmony, typeof(NewSaveData), nameof(NewSaveData.SaveInit), Type.EmptyTypes);
            patched += PatchMethodPostfix(harmony, typeof(NewSaveData), nameof(NewSaveData.SaveInit), new[] { typeof(Option) });
            Plugin.Log(patched > 0
                ? $"patched NewSaveData.SaveInit x{patched}"
                : "failed to patch NewSaveData.SaveInit");
        }

        private static int PatchMethodPostfix(Harmony harmony, Type type, string method, Type[] args)
        {
            if (type == null) return 0;
            var target = AccessTools.Method(type, method, args);
            if (target == null) return 0;
            harmony.Patch(target, postfix: new HarmonyMethod(typeof(GameHooks), nameof(NewSaveDataPostfix)));
            return 1;
        }

        public static void NewSaveDataPostfix() => SeedMirrorSkinUnlock();

        private static void PatchWithMigrationFlag(Harmony harmony, string method, Type[] args)
        {
            var target = AccessTools.Method(typeof(SaveManager), method, args);
            if (target == null)
            {
                Plugin.Log($"failed to patch SaveManager.{method}");
                return;
            }
            var prefix = new HarmonyMethod(typeof(GameHooks), nameof(MigrationPrefix));
            var postfix = new HarmonyMethod(typeof(GameHooks), nameof(MigrationPostfix));
            harmony.Patch(target, prefix: prefix, postfix: postfix);
            Plugin.Log($"patched SaveManager.{method}");
        }

        public static void MigrationPrefix() => InSaveMigration = true;

        public static void MigrationPostfix() => InSaveMigration = false;

        // sole popup suppression layer
        private static void PatchUnlockWindowPopups(Harmony harmony)
        {
            var stringList = typeof(List<string>);
            int patched = 0;
            patched += PatchUnlockWindowEntry(harmony, nameof(UnlockWindow.UnlockSimple), new[] { typeof(ArkUpgradeButton) });
            patched += PatchUnlockWindowEntry(harmony, nameof(UnlockWindow.ItemUnlock), new[] { typeof(string), typeof(bool) });
            patched += PatchUnlockWindowEntry(harmony, nameof(UnlockWindow.Unlock), new[] { typeof(string), stringList, typeof(string), typeof(bool), typeof(bool) });
            patched += PatchUnlockWindowEntry(harmony, nameof(UnlockWindow.Unlock), new[] { typeof(string), stringList, typeof(string) });
            patched += PatchUnlockWindowEntry(harmony, nameof(UnlockWindow.RecordUnlock), new[] { typeof(string), typeof(bool) });
            patched += PatchUnlockWindowEntry(harmony, nameof(UnlockWindow.SpecialRuleUnlock), new[] { typeof(string) });
            patched += PatchUnlockWindowEntry(harmony, nameof(UnlockWindow.ChallengeUnlock), Type.EmptyTypes);
            patched += PatchUnlockWindowEntry(harmony, nameof(UnlockWindow.UnlockUseKey), new[] { typeof(string), typeof(Sprite), stringList, typeof(string), typeof(string) });
            Plugin.Log($"patched UnlockWindow popups ({patched})");
        }

        private static int PatchUnlockWindowEntry(Harmony harmony, string name, Type[] args)
        {
            var method = AccessTools.Method(typeof(UnlockWindow), name, args);
            if (method == null) return 0;
            harmony.Patch(method, postfix: new HarmonyMethod(typeof(GameHooks), nameof(UnlockWindowPopupSuffix)));
            return 1;
        }

        public static bool ApPopupSuppressionActive()
        {
            var conn = Plugin.Instance?.Connection;
            return conn != null && conn.IsConnected;
        }

        public static void UnlockWindowPopupSuffix()
        {
            if (!ApPopupSuppressionActive()) return;
            foreach (var win in UnityEngine.Object.FindObjectsOfType<UnlockWindow>())
            {
                win.Delete();
            }
        }

        private static void PatchFreeModeNoticePopup(Harmony harmony)
        {
            int patched = 0;
            patched += PatchFreeModeNoticeLifecycleMethod(harmony, "Awake");
            patched += PatchFreeModeNoticeLifecycleMethod(harmony, "OnEnable");
            patched += PatchFreeModeNoticeLifecycleMethod(harmony, "Start");
            Plugin.Log($"patched UI_FreeModeNotice lifecycle ({patched})");
        }

        private static int PatchFreeModeNoticeLifecycleMethod(Harmony harmony, string name)
        {
            var method = AccessTools.Method(typeof(UI_FreeModeNotice), name, Type.EmptyTypes);
            if (method == null || method.DeclaringType != typeof(UI_FreeModeNotice)) return 0;
            harmony.Patch(method, postfix: new HarmonyMethod(typeof(GameHooks), nameof(FreeModeNoticeLifecycleSuffix)));
            return 1;
        }

        public static void FreeModeNoticeLifecycleSuffix(object __instance)
        {
            if (!ApPopupSuppressionActive() || !(__instance is Component comp)) return;
            try
            {
                comp.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(comp.gameObject);
            }
            catch { }
        }

        private static bool _shopClaimInProgress;

        private static void TryClaimShopCheck(string source)
        {
            if (_shopClaimInProgress || !APTables.ShopChecksEnabled) return;
            _shopClaimInProgress = true;
            try
            {
                string name = APTables.NextUncheckedShopCheckName();
                if (name == null)
                {
                    Plugin.Log($"{source}: every Shop Check location already collected");
                    return;
                }
                Plugin.Log($"{source}: claiming {name}");
                ItemBridge.EnqueueLocationCheck(name);
            }
            catch (Exception ex)
            {
                Plugin.Log($"TryClaimShopCheck error: {ex}");
            }
            finally
            {
                _shopClaimInProgress = false;
            }
        }

        private static void PatchUnlockWindowStart(Harmony harmony)
        {
            var start = AccessTools.Method(typeof(UnlockWindow), nameof(UnlockWindow.Start));
            if (start == null)
            {
                Plugin.Log("failed to patch UnlockWindow.Start");
                return;
            }
            harmony.Patch(start, postfix: new HarmonyMethod(typeof(GameHooks), nameof(UnlockWindowStartPostfix)));
            Plugin.Log("patched UnlockWindow.Start");
        }

        private static void UnlockWindowStartPostfix(UnlockWindow __instance)
        {
            if (__instance != null) __instance.Delete();
        }
    }

    internal class MainThreadPump : MonoBehaviour
    {
        private void Update()
        {
            ItemBridge.Pump();
            FriendshipTracker.Pump();
            ModUIHooks.Pump();
            SaveStore.Pump();
            TrapHandler.Tick();
        }

        private void OnApplicationQuit() => GameHooks.ForceSaveFlush();
    }
}
