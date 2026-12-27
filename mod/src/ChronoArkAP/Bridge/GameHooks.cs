using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Archipelago.MultiClient.Net.Enums;
using ChronoArkAP.AP;

namespace ChronoArkAP.Bridge
{
    internal static class GameHooks
    {
        public static bool InSaveMigration;

        public static bool ShopPurchaseInProgress;
        private static long _goldBeforeShopPurchase;

        public static void Install(Harmony harmony)
        {
            PatchBossKillAdd(harmony);
            PatchSaveMigrationGuards(harmony);
            PatchRunStart(harmony);
            PatchAzarChatter(harmony);
            PatchTutorialSuppression(harmony);
            PatchDialogueActivate(harmony);
            PatchCharSelectApply(harmony);
            PatchCharSelectClick(harmony);
            PatchXmlSerializeDiagnostic(harmony);
            PatchItemTooltip(harmony);
            PatchBuyButtonClick(harmony);
            PatchArkUpgradeClick(harmony);
            PatchNoOpLabSkillUnlocks(harmony);
            LabShopBinding.Install(harmony);
            RewardBinding.Install(harmony);
            CharacterLock.Install(harmony);
            GameStartGate.Install(harmony);
            LootEligibility.Install(harmony);
            Plugin.Log("GameHooks installed");
        }

        private static void PatchRunStart(Harmony harmony)
        {
            var fieldType = FindGlobalType("FieldSystem");
            if (fieldType == null)
            {
                Plugin.Log("WARN: type FieldSystem not found; Lucy Doll counter will not reset per run");
                return;
            }

            var target = AccessTools.Method(fieldType, "RogurLikeGameStart", Type.EmptyTypes);
            if (target == null)
            {
                Plugin.Log("WARN: FieldSystem.RogurLikeGameStart() not found; Lucy Doll counter will not reset per run");
                return;
            }

            harmony.Patch(target, postfix: new HarmonyMethod(typeof(GameHooks), nameof(RunStartPostfix)));
            Plugin.Log("patched FieldSystem.RogurLikeGameStart (Lucy Doll reset)");
        }

        public static void RunStartPostfix()
        {
            try
            {
                LucyDollTracker.Reset();
                StartStorage.RunStarted();
                ReplacementPatches.ResetRunCounter();
            }
            catch (Exception ex)
            {
                Plugin.Log("RunStart postfix error: " + ex);
            }
        }

        private static void PatchBuyButtonClick(Harmony harmony)
        {
            var buyType = FindGlobalType("BuyWindow");
            if (buyType == null)
            {
                Plugin.Log("WARN: type BuyWindow not found; shop check purchases disabled");
                return;
            }

            var target = AccessTools.Method(buyType, "BuyButtonClick", Type.EmptyTypes);
            if (target == null)
            {
                Plugin.Log("WARN: BuyWindow.BuyButtonClick() not found; shop check purchases disabled");
                return;
            }

            harmony.Patch(target,
                prefix: new HarmonyMethod(typeof(GameHooks), nameof(BuyButtonClickPrefix)),
                postfix: new HarmonyMethod(typeof(GameHooks), nameof(BuyButtonClickPostfix)));
            Plugin.Log("patched BuyWindow.BuyButtonClick (shop checks)");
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
                TryClaimShopCheck("shop purchase (gold " + _goldBeforeShopPurchase + " -> " + goldAfter + ")");
            }
            catch (Exception ex)
            {
                ShopPurchaseInProgress = false;
                Plugin.Log("BuyButtonClick postfix error: " + ex);
            }
        }

        private static bool _shopClaimInProgress;

        private static void TryClaimShopCheck(string source)
        {
            if (_shopClaimInProgress) return; 
            if (!APTables.ShopChecksEnabled) return;
            _shopClaimInProgress = true;
            try
            {
                string name = APTables.NextUncheckedShopCheckName();
                if (name == null)
                {
                    Plugin.Log(source + ": every Shop Check location already collected");
                    return;
                }
                Plugin.Log(source + ": claiming " + name);
                ItemBridge.EnqueueLocationCheck(name);
            }
            catch (Exception ex)
            {
                Plugin.Log("TryClaimShopCheck error: " + ex);
            }
            finally
            {
                _shopClaimInProgress = false;
            }
        }

        private static FieldInfo _timeMoneyField;
        private static long _timeMoneyBeforeUpgradeClick;

        private static void PatchArkUpgradeClick(Harmony harmony)
        {
            var btnType = FindGlobalType("ArkUpgradeButton") ?? FindNestedType("ArkUpgradeButton");
            if (btnType == null)
            {
                Plugin.Log("WARN: type ArkUpgradeButton not found; lab purchase shop checks disabled");
                return;
            }

            var target = AccessTools.Method(btnType, "Click", Type.EmptyTypes);
            if (target == null)
            {
                Plugin.Log("WARN: ArkUpgradeButton.Click() not found; lab purchase shop checks disabled");
                return;
            }

            harmony.Patch(target,
                prefix: new HarmonyMethod(typeof(GameHooks), nameof(ArkUpgradeClickPrefix)),
                postfix: new HarmonyMethod(typeof(GameHooks), nameof(ArkUpgradeClickPostfix)));
            Plugin.Log("patched ArkUpgradeButton.Click (shop checks)");
        }

        public static void ArkUpgradeClickPrefix()
        {
            _timeMoneyBeforeUpgradeClick = ReadTimeMoney();
        }

        public static void ArkUpgradeClickPostfix()
        {
            try
            {
                long before = _timeMoneyBeforeUpgradeClick;
                long after = ReadTimeMoney();
                if (before < 0 || after < 0) return; 
                if (after >= before) return;          
                TryClaimShopCheck("lab purchase (TimeMoney " + before + " -> " + after + ")");
            }
            catch (Exception ex)
            {
                Plugin.Log("ArkUpgradeClick postfix error: " + ex);
            }
        }

        private static long ReadTimeMoney()
        {
            try
            {
                if (_timeMoneyField == null)
                {
                    if (_nowDataProp == null)
                    {
                        var saveMgrType = FindGlobalType("SaveManager");
                        if (saveMgrType == null) return -1;
                        _nowDataProp = saveMgrType.GetProperty("NowData");
                        if (_nowDataProp == null) return -1;
                    }
                    _timeMoneyField = _nowDataProp.PropertyType.GetField("TimeMoney");
                    if (_timeMoneyField == null) return -1;
                }
                var nowData = _nowDataProp.GetValue(null);
                if (nowData == null) return -1;
                return Convert.ToInt64(_timeMoneyField.GetValue(nowData));
            }
            catch { return -1; }
        }

        private static void PatchBossKillAdd(Harmony harmony)
        {
            var statisticsType = FindGlobalType("Statistics");
            if (statisticsType == null)
            {
                Plugin.Log("WARN: type Statistics not found; boss checks disabled");
                return;
            }

            var target = AccessTools.Method(statisticsType, "BossKIllAdd",
                new[] { typeof(string) });
            if (target == null)
            {
                Plugin.Log("WARN: Statistics.BossKIllAdd(string) not found; boss checks disabled");
                return;
            }

            harmony.Patch(target,
                postfix: new HarmonyMethod(typeof(GameHooks), nameof(BossKillAddPostfix)));
            Plugin.Log("patched Statistics.BossKIllAdd");
        }

        public static void BossKillAddPostfix(string Key)
        {
            try
            {
                if (InSaveMigration) return;
                ItemBridge.EnqueueBossCheck(Key);
            }
            catch (Exception ex)
            {
                Plugin.Log("BossKillAdd postfix error: " + ex);
            }
        }

        private static void PatchItemTooltip(Harmony harmony)
        {
            var type = FindGlobalType("ToolTipWindow");
            if (type == null)
            {
                Plugin.Log("WARN: type ToolTipWindow not found; multi-world classification tooltip disabled");
                return;
            }

            MethodInfo target = null;
            foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (m.Name != "itemTooltip") continue;
                var ps = m.GetParameters();
                if (ps.Length == 2 && ps[0].ParameterType == typeof(Transform) && ps[1].ParameterType == typeof(ItemBase))
                {
                    target = m;
                    break;
                }
            }
            if (target == null)
            {
                Plugin.Log("WARN: ToolTipWindow.itemTooltip(Transform, ItemBase) not found; classification tooltip disabled");
                return;
            }

            harmony.Patch(target, postfix: new HarmonyMethod(typeof(GameHooks), nameof(ItemTooltipPostfix)));
            Plugin.Log("patched ToolTipWindow.itemTooltip (classification tooltip)");
        }

        public static void ItemTooltipPostfix(GameObject __result, Transform trans, ItemBase Item)
        {
            try
            {
                if (__result == null || Item == null) return;
                var key = Item.itemkey;
                if (string.IsNullOrEmpty(key)) return;

                if (key == "MultiWorld_Item" || key == "MultiWorld_Item_Prog")
                {
                    int pid;
                    if (RewardBinding.TryGet(Item, out pid) && pid > 0)
                    {
                        string pOwnerName = "?";
                        int pOwner;
                        if (APConnection.TryGetScoutOwner(pid, out pOwner))
                        {
                            var pn = APConnection.GetSlotName(pOwner);
                            if (!string.IsNullOrEmpty(pn)) pOwnerName = pn;
                        }

                        string pRewardName = "?";
                        string pColorHex = "#FFFFFF";
                        int pflags;
                        string pScouted;
                        if (APConnection.TryGetScoutItemInfo(pid, out pScouted, out pflags))
                        {
                            if (!string.IsNullOrEmpty(pScouted)) pRewardName = pScouted;
                            var pf = (ItemFlags)pflags;
                            if ((pf & ItemFlags.Advancement) != 0) pColorHex = "#AF99EF";
                            else if ((pf & ItemFlags.NeverExclude) != 0) pColorHex = "#00FFFF";
                            else if ((pf & ItemFlags.Trap) != 0) pColorHex = "#FF4444";
                        }

                        string colorTag = "<" + "color=" + pColorHex + ">";
                        string ptext = "Multi-World Item\nFor: " + pOwnerName +
                            "\nReward: " + colorTag + pRewardName + "</color>";

                        var ptw = __result.GetComponent<ToolTipWindow>();
                        if (ptw != null && ptw.Description != null)
                            ptw.Description.text = ptext;
                    }
                    return; 
                }

                if (!APTables.IsAPItemKey(key)) return; 
                if (StartStorage.Contains(key)) return; 
                var inv = PartyInventory.InvenM;
                if (inv != null && inv.FindItem(key) > 0) return; 

                int checkId;
                if (!RewardBinding.TryGet(Item, out checkId) || checkId == 0) return;

                string ownerName = "?";
                int owner;
                if (APConnection.TryGetScoutOwner(checkId, out owner))
                {
                    var n = APConnection.GetSlotName(owner);
                    if (!string.IsNullOrEmpty(n)) ownerName = n;
                }

                string rewardName = key;
                string colorHex = "#FFFFFF"; 
                int flags;
                string scouted;
                if (APConnection.TryGetScoutItemInfo(checkId, out scouted, out flags))
                {
                    if (!string.IsNullOrEmpty(scouted)) rewardName = scouted;
                    var f = (ItemFlags)flags;
                    if ((f & ItemFlags.Advancement) != 0) colorHex = "#AF99EF";       
                    else if ((f & ItemFlags.NeverExclude) != 0) colorHex = "#00FFFF"; 
                    else if ((f & ItemFlags.Trap) != 0) colorHex = "#FF4444";         
                }

                string text = "[AP Check]\nFor: " + ownerName +
                    "\nReward: <color=" + colorHex + ">" + rewardName + "</color>";

                var tt = __result.GetComponent<ToolTipWindow>();
                if (tt == null) return;
                var desc = tt.Description; 
                if (desc != null)
                    desc.text = string.IsNullOrEmpty(desc.text) ? text : desc.text + "\n" + text;
            }
            catch (Exception ex)
            {
                Plugin.Log("ItemTooltip postfix error: " + ex.Message);
            }
        }

        private static void PatchAzarChatter(Harmony harmony)
        {
            var type = FindGlobalType("ArkCode");
            if (type == null)
            {
                Plugin.Log("WARN: type ArkCode not found; Azar chatter will not be skipped");
                return;
            }

            var target = AccessTools.Method(type, "TalkAzar", Type.EmptyTypes);
            if (target == null)
            {
                Plugin.Log("WARN: ArkCode.TalkAzar() not found; Azar chatter will not be skipped");
                return;
            }

            harmony.Patch(target, prefix: new HarmonyMethod(typeof(GameHooks), nameof(AzarTalkPrefix)));
            Plugin.Log("patched ArkCode.TalkAzar (Azar chatter skipped)");
        }

        public static bool AzarTalkPrefix()
        {
            return false;
        }

        private static void PatchTutorialSuppression(Harmony harmony)
        {
            PatchSkipMethod(harmony, "TutorialSystem", "TutorialFlag", new[] { typeof(int) },
                "combat tutorial popup suppressed");
            PatchSkipMethod(harmony, "DialogueMap_AzarRoom", "TutoOn", null,
                "Azar room tutorial popup suppressed");
        }

        private static void PatchSkipMethod(Harmony harmony, string typeName, string methodName,
            Type[] args, string what)
        {
            var type = FindGlobalType(typeName);
            if (type == null)
            {
                Plugin.Log("WARN: type " + typeName + " not found; " + what + " not applied");
                return;
            }

            var target = AccessTools.Method(type, methodName, args ?? Type.EmptyTypes);
            if (target == null)
            {
                Plugin.Log("WARN: " + typeName + "." + methodName + " not found; " + what + " not applied");
                return;
            }

            harmony.Patch(target, prefix: new HarmonyMethod(typeof(GameHooks), nameof(SkipPrefix)));
            Plugin.Log("patched " + typeName + "." + methodName + " (" + what + ")");
        }

        public static bool SkipPrefix()
        {
            return false;
        }

        private static void PatchNoOpLabSkillUnlocks(Harmony harmony)
        {
            PatchSkipMethod(harmony, "PlayData", "AddLucySKillUnlock", null,
                "vanilla free Lucy skill grant disabled (lab skills are AP pool items)");
            PatchSkipMethod(harmony, "PlayData", "AddPublicSkillUnlock", null,
                "vanilla free public skill grant disabled (lab skills are AP pool items)");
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
                var now = SaveManager.NowData;
                if (now == null) return;
                var items = now.unlockList.UnlockItems;
                if (items == null) return;
                if (!items.Contains("skin_3"))
                    items.Add("skin_3");
            }
            catch (Exception ex)
            {
                Plugin.Log("SeedMirrorSkinUnlock failed: " + ex.Message);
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
            var type = FindGlobalType("Dialogue");
            if (type == null)
            {
                Plugin.Log("WARN: type Dialogue not found; AutoPlay dialogue suppression not applied");
                return;
            }

            var target = AccessTools.Method(type, "Activate", Type.EmptyTypes);
            if (target == null)
            {
                Plugin.Log("WARN: Dialogue.Activate() not found; AutoPlay dialogue suppression not applied");
                return;
            }

            _dialogueTreeField = type.GetField("tree");
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(GameHooks), nameof(DialogueActivatePrefix)));
            Plugin.Log("patched Dialogue.Activate (scene AutoPlay dialogues filtered)");
        }

        private static FieldInfo _dialogueTreeField;
        private static readonly System.Collections.Generic.HashSet<string> _dialoguesSuppressed =
            new System.Collections.Generic.HashSet<string>();

        public static bool DialogueActivatePrefix(object __instance)
        {
            try
            {
                if (_dialogueTreeField != null && __instance != null)
                {
                    var tree = _dialogueTreeField.GetValue(__instance) as UnityEngine.Object;
                    if (tree != null)
                    {
                        var name = tree.name;
                        if (!string.IsNullOrEmpty(name) &&
                            name.StartsWith("LucyStory_LucyRoomAzarTalk"))
                        {
                            if (_dialoguesSuppressed.Add(name))
                                Plugin.Log("suppressed dialogue tree: " + name);
                            return false;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log("DialogueActivatePrefix error: " + ex);
            }
            return true;
        }

        private static PropertyInfo _nowDataProp;
        private static FieldInfo _tutorialFlagsField;
        private static FieldInfo _tutorialEndField;
        private static FieldInfo _try1ArkField;
        private static FieldInfo _viewDream1Field;
        private static FieldInfo _viewLoopField;
        private static FieldInfo _viewRetiField;

        public static void MarkAllTutorialsDone()
        {
            try
            {
                if (_nowDataProp == null)
                {
                    var saveMgrType = FindGlobalType("SaveManager");
                    if (saveMgrType == null) return;
                    _nowDataProp = saveMgrType.GetProperty("NowData");
                    if (_nowDataProp == null) return;
                    var dataType = _nowDataProp.PropertyType;
                    _tutorialFlagsField = dataType.GetField("TutorialFlags");
                    _tutorialEndField = dataType.GetField("TutorialEnd");
                    _try1ArkField = dataType.GetField("Try1Ark");
                    _viewDream1Field = dataType.GetField("ViewDream1");
                    _viewLoopField = dataType.GetField("ViewLoop");
                    _viewRetiField = dataType.GetField("ViewReti");
                    if (_tutorialFlagsField == null) return;
                    Plugin.Log("MarkAllTutorialsDone: resolved SaveManager.NowData.{TutorialFlags,TutorialEnd,Try1Ark,ViewDream1,ViewLoop,ViewReti}");
                }

                var nowData = _nowDataProp.GetValue(null);
                if (nowData == null) return;

                var flags = _tutorialFlagsField.GetValue(nowData) as System.Collections.Generic.List<bool>;
                if (flags != null)
                {
                    for (int i = 0; i < flags.Count; i++)
                    {
                        if (!flags[i]) flags[i] = true;
                    }
                }

                if (_tutorialEndField != null)
                {
                    var end = (bool)_tutorialEndField.GetValue(nowData);
                    if (!end) _tutorialEndField.SetValue(nowData, true);
                }

                if (_try1ArkField != null)
                {
                    if ((bool)_try1ArkField.GetValue(nowData)) _try1ArkField.SetValue(nowData, false);
                }
                ForceFlagTrue(_viewDream1Field, nowData);
                ForceFlagTrue(_viewLoopField, nowData);
                ForceFlagTrue(_viewRetiField, nowData);
            }
            catch (Exception ex)
            {
                Plugin.Log("MarkAllTutorialsDone error: " + ex);
            }
        }

        private static void ForceFlagTrue(FieldInfo field, object target)
        {
            try
            {
                if (field != null && target != null && !(bool)field.GetValue(target))
                    field.SetValue(target, true);
            }
            catch { }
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
            var type = FindGlobalType("CharSelectMainUIV2");
            if (type == null)
            {
                Plugin.Log("WARN: type CharSelectMainUIV2 not found; run-start softlock fix not applied");
                return;
            }

            var target = AccessTools.Method(type, "Update", Type.EmptyTypes);
            if (target == null)
            {
                Plugin.Log("WARN: CharSelectMainUIV2.Update() not found; run-start softlock fix not applied");
                return;
            }

            _charSelectNumField = type.GetField("SelectNum", BindingFlags.Instance | BindingFlags.NonPublic);
            _charSelectSelectedField = type.GetField("Selected");
            _charSelectApplyOnField = type.GetField("ApplyOn");
            _charSelectApplyBtnField = type.GetField("ApplyBtn");
            _charSelectRecruitBtnField = type.GetField("RecruitBtn");

            harmony.Patch(target, postfix: new HarmonyMethod(typeof(GameHooks), nameof(CharSelectUpdatePostfix)));
            Plugin.Log("patched CharSelectMainUIV2.Update (Apply enabled with 1-2 investigators; 0 hard-blocked)");

            var apply = AccessTools.Method(type, "Apply", Type.EmptyTypes);
            if (apply == null)
            {
                Plugin.Log("WARN: CharSelectMainUIV2.Apply() not found; SelectNum reconciliation not applied");
            }
            else
            {
                harmony.Patch(apply, prefix: new HarmonyMethod(typeof(GameHooks), nameof(ApplyPrefix)));
                Plugin.Log("patched CharSelectMainUIV2.Apply (SelectNum reconciled; 0-investigator start blocked)");
            }
        }

        private static void PatchXmlSerializeDiagnostic(Harmony harmony)
        {
            try
            {
                var target = AccessTools.Method(
                    typeof(System.Xml.Serialization.XmlSerializer), "Serialize",
                    new[] { typeof(System.IO.TextWriter), typeof(object) });
                if (target == null)
                {
                    Plugin.Log("WARN: XmlSerializer.Serialize(TextWriter, object) not found; temp-save failure diagnostic not applied");
                    return;
                }
                harmony.Patch(target, finalizer: new HarmonyMethod(typeof(GameHooks), nameof(XmlSerializeFinalizer)));
                Plugin.Log("patched XmlSerializer.Serialize(TextWriter, object) (temp-save failure diagnostic)");
            }
            catch (Exception ex)
            {
                Plugin.Log("WARN: PatchXmlSerializeDiagnostic failed: " + ex);
            }
        }

        public static void XmlSerializeFinalizer(Exception __exception)
        {
            if (__exception != null)
                Plugin.Log("XmlSerializer.Serialize(TextWriter, object) threw: " + __exception);
        }

        private static FieldInfo _csBtnData, _csBtnIndex, _csBtnIsBox, _csBtnMain, _csBtnLock, _csBtnLockObj;
        private static FieldInfo _csMainRecruitUpdate, _csMainCharButtons;
        private static bool _lucyWasInSlot;

        private static void PatchCharSelectClick(Harmony harmony)
        {
            var type = FindGlobalType("CharSelectButtonV2");
            if (type == null)
            {
                Plugin.Log("WARN: type CharSelectButtonV2 not found; Lucy slot-fill not applied");
                return;
            }

            var target = type.GetMethod("Click");
            if (target == null)
            {
                Plugin.Log("WARN: CharSelectButtonV2.Click() not found; Lucy slot-fill not applied");
                return;
            }

            _csBtnData = type.GetField("data");
            _csBtnIndex = type.GetField("Index");
            _csBtnIsBox = type.GetField("isBox");
            _csBtnMain = type.GetField("Main");
            _csBtnLock = type.GetField("Lock");
            _csBtnLockObj = type.GetField("LockObj");
            _csMainRecruitUpdate = typeof(CharSelectMainUIV2)
                .GetField("RecruitUpdate", BindingFlags.Instance | BindingFlags.NonPublic);
            _csMainCharButtons = typeof(CharSelectMainUIV2).GetField("CharButtons");

            harmony.Patch(target,
                prefix: new HarmonyMethod(typeof(GameHooks), nameof(CharSelectClickPrefix)),
                postfix: new HarmonyMethod(typeof(GameHooks), nameof(CharSelectClickPostfix)));
            Plugin.Log("patched CharSelectButtonV2.Click (Lucy fills a party slot)");
        }

        private static bool LucySlotFilled(object main, int lucyIndex)
        {
            if (main == null || _csBtnData == null) return false;
            var selected = ((CharSelectMainUIV2)main).Selected;
            if (selected == null) return false;
            for (int i = 0; i < selected.Count; i++)
            {
                var slot = selected[i];
                if (slot != null && slot.gameObject != null && slot.gameObject.activeSelf
                    && slot.CharacterNum == lucyIndex)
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
                Plugin.Log("CharSelectClick prefix error: " + ex);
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
                if (LucySlotFilled(main, lucyIndex)) return; 
                if (_lucyWasInSlot) return; 

                var ui = (CharSelectMainUIV2)main;
                ui.Input(lucyIndex);

                if (!LucySlotFilled(main, lucyIndex))
                {
                    var slots = ui.Selected;
                    for (int i = 0; i < slots.Count; i++)
                    {
                        var slot = slots[i];
                        if (slot != null && slot.gameObject != null && slot.gameObject.activeSelf
                            && slot.CharacterNum == -1)
                        {
                            slot.Input(lucyIndex);
                            break;
                        }
                    }
                    _csMainRecruitUpdate?.SetValue(ui, true);
                }
                Plugin.Log("Lucy click: filled party slot " + lucyIndex);
            }
            catch (Exception ex)
            {
                Plugin.Log("CharSelectClick postfix error: " + ex);
            }
        }

        private static FieldInfo _gdeKeyField;
        private static PropertyInfo _gdeKeyProp;

        private static string KeyOf(object data)
        {
            if (data == null) return null;
            var t = data.GetType();
            if (_gdeKeyField == null)
                for (var bt = t; bt != null; bt = bt.BaseType)
                {
                    _gdeKeyField = bt.GetField("_key", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    if (_gdeKeyField != null) break;
                }
            if (_gdeKeyField != null)
            {
                var k = _gdeKeyField.GetValue(data) as string;
                if (!string.IsNullOrEmpty(k)) return k;
            }
            if (_gdeKeyProp == null) _gdeKeyProp = t.GetProperty("Key");
            return _gdeKeyProp?.GetValue(data) as string;
        }

        private static bool IsLucyButton(object btn)
        {
            if (btn == null || _csBtnData == null) return false;
            var data = _csBtnData.GetValue(btn);
            return KeyOf(data) == CharacterLock.LucyKey;
        }

        private static object MainOf(object btn) => _csBtnMain?.GetValue(btn);

        private static int IndexOf(object btn)
        {
            var v = _csBtnIndex?.GetValue(btn);
            return v is int i ? i : -1;
        }

        public static void CharSelectUpdatePostfix(object __instance)
        {
            try
            {
                if (__instance == null) return;

                var ui = __instance as MonoBehaviour;
                if (ui == null) return;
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
            }
            catch (Exception ex)
            {
                Plugin.Log("CharSelectUpdate postfix error: " + ex);
            }
        }

        internal static void MarkRosterDirty()
        {
            _rosterDirty = true;
        }

        private static void RefreshApUnlockedRosterVisuals(object main)
        {
            if (main == null || _csMainCharButtons == null || _csBtnData == null
                || _csBtnLock == null || _csBtnLockObj == null) return;
            var buttons = _csMainCharButtons.GetValue(main) as System.Collections.IEnumerable;
            if (buttons == null) return;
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
                catch
                {
                }
            }
        }

        private static int CountFilledSelection(FieldInfo selectedField, object main)
        {
            if (main == null || selectedField == null) return -1;
            var selected = selectedField.GetValue(main)
                as System.Collections.Generic.List<SelectedAllyV2>;
            if (selected == null) return -1;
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
                Plugin.Log("ApplyPrefix error: " + ex);
            }
            return true;
        }

        private static void PatchSaveMigrationGuards(Harmony harmony)
        {
            var saveType = FindGlobalType("SaveManager");
            if (saveType == null)
            {
                Plugin.Log("WARN: type SaveManager not found; migration noise will pass through");
                return;
            }

            PatchWithMigrationFlag(harmony, saveType, "Load", Type.EmptyTypes);
            PatchWithMigrationFlag(harmony, saveType, "VersionUpdate", new[] { typeof(int) });
            PatchTutorialFlagsOnLoad(harmony, saveType);
        }

        private static void PatchTutorialFlagsOnLoad(Harmony harmony, Type saveType)
        {
            var target = AccessTools.Method(saveType, "Load", Type.EmptyTypes);
            if (target == null)
            {
                Plugin.Log("WARN: SaveManager.Load() not found; tutorial flags rely on the start-game gate only");
                return;
            }
            harmony.Patch(target, postfix: new HarmonyMethod(typeof(GameHooks), nameof(LoadSaveTutorialPostfix)));
            Plugin.Log("patched SaveManager.Load (tutorial flags forced after load)");
        }

        public static void LoadSaveTutorialPostfix()
        {
            MarkAllTutorialsDone();
        }

        private static void PatchWithMigrationFlag(Harmony harmony, Type type, string method, Type[] args)
        {
            var target = AccessTools.Method(type, method, args);
            if (target == null)
            {
                Plugin.Log("WARN: SaveManager." + method + " not found");
                return;
            }
            var prefix = new HarmonyMethod(typeof(GameHooks), nameof(MigrationPrefix));
            var postfix = new HarmonyMethod(typeof(GameHooks), nameof(MigrationPostfix));
            harmony.Patch(target, prefix: prefix, postfix: postfix);
            Plugin.Log("patched SaveManager." + method + " (migration flag)");
        }

        public static void MigrationPrefix()
        {
            InSaveMigration = true;
        }

        public static void MigrationPostfix()
        {
            InSaveMigration = false;
        }

        internal static Type FindGlobalType(string name)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var t = asm.GetType(name, false);
                if (t != null) return t;
            }
            return null;
        }

        private static Type FindNestedType(string name)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    foreach (var t in asm.GetTypes())
                    {
                        if (t.Name == name && t.DeclaringType != null) return t;
                    }
                }
                catch (ReflectionTypeLoadException ex)
                {
                    foreach (var t in ex.Types)
                    {
                        if (t != null && t.Name == name && t.DeclaringType != null) return t;
                    }
                }
                catch {  }
            }
            return null;
        }
    }

    internal class MainThreadPump : MonoBehaviour
    {
        private void Update()
        {
            ItemBridge.Pump();
            FriendshipTracker.Pump();
            ModUIHooks.Pump();
            AP.SaveStore.Pump(); 
        }
    }
}
