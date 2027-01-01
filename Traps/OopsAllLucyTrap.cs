using System;
using System.Collections.Generic;
using ChronoArkAP.Bridge;
using GameDataEditor;

namespace ChronoArkAP.Traps
{
    internal static class OopsAllLucyTrap
    {
        internal const long AllLucyTrapId = 80000432;

        private static readonly string[] CloneKeys =
        {
            "LucyC_Clone1",
            "LucyC_Clone2",
            "LucyC_Clone3",
        };

        internal static bool IsCloneKey(string key)
        {
            if (key == null) return false;
            for (int i = 0; i < CloneKeys.Length; i++)
                if (string.Equals(key, CloneKeys[i], StringComparison.Ordinal)) return true;
            return false;
        }

        private static object DeepCopy(object value)
        {
            if (value is Dictionary<string, object> dict)
            {
                var copy = new Dictionary<string, object>(dict.Count);
                foreach (var pair in dict)
                    copy[pair.Key] = DeepCopy(pair.Value);
                return copy;
            }
            if (value is List<object> list)
            {
                var copy = new List<object>(list.Count);
                foreach (var item in list)
                    copy.Add(DeepCopy(item));
                return copy;
            }
            if (value is object[] array)
            {
                var copy = new object[array.Length];
                for (int i = 0; i < array.Length; i++)
                    copy[i] = DeepCopy(array[i]);
                return copy;
            }
            return value;
        }

        internal static bool Trigger(string trapName)
        {
            try
            {
                EnsureLucyClones();
                if (SaveManager.NowData == null) return false;
                if (string.IsNullOrEmpty(SaveManager.NowData._lucyBasicSkillKey))
                    SaveManager.NowData._lucyBasicSkillKey = GDEItemKeys.Skill_S_Lucy_0;

                if (PlayData.TSavedata == null) return false;
                if (PlayData.TSavedata.Party == null)
                    PlayData.TSavedata.Party = new List<Character>();

                if (PlayData.TSavedata.SpRule != null)
                {
                    var pick = PlayData.TSavedata.SpRule.PickSetting();
                    PlayData.TSavedata.SpRule.PSetting = pick;
                    foreach (var ban in pick.BanCharacter)
                        PlayData.TSavedata.DonAliveChars.Add(ban);
                }

                PlayData.TSavedata.Party.Clear();
                PlayData.TSavedata.NowMaxMemberNum = 0;
                PlayData.TSavedata.LucyInfo = new Character();
                PlayData.TSavedata.LucyInfo.LucyInit();
                PlayData.TSavedata.DonAliveChars.Clear();
                PlayData.TSavedata.LucySkills.Clear();
                PlayData.TSavedata.LucySkills.Add(SaveManager.NowData._lucyBasicSkillKey);
                PlayData.TSavedata.LucySkillList_Legendary.Add(SaveManager.NowData._lucyBasicSkillKey);
                PlayData.TSavedata.IdentifyItems.Add(GDEItemKeys.Item_Scroll_Scroll_Identify);
                if (SaveManager.Difficalty != 2)
                {
                    PlayData.TSavedata.IdentifyItems.Add(GDEItemKeys.Item_Scroll_Scroll_Uncurse);
                    PlayData.TSavedata.IdentifyItems.Add(GDEItemKeys.Item_Scroll_Scroll_Midas);
                    PlayData.TSavedata.PassiveList.Add(GDEItemKeys.Item_Passive_CursedMask);
                }

                var lucyKeys = new List<string> { GDEItemKeys.Character_LucyC };
                lucyKeys.AddRange(CloneKeys);
                foreach (var key in lucyKeys)
                    FieldSystem.PartyAdd(new GDECharacterData(key));
                MirrorLucySkinParity();

                PlayData.TSavedata.NowMaxMemberNum = 4;

                if (PlayData.TSavedata.Party.Count > 0)
                    PlayData.TSavedata.LastPickChar1 = PlayData.TSavedata.Party[0].KeyData;

                if (PlayData.TSavedata.Party.Count > 1
                    && (PlayData.TSavedata.SpRule == null || PlayData.TSavedata.SpRule.PSetting.MaxParty != 1))
                {
                    PlayData.TSavedata.LastPickChar2 = PlayData.TSavedata.Party[1].KeyData;
                }

                if (PlayData.TSavedata.SpRule != null)
                {
                    PlayData.TSavedata.SpRule.GameSetting();
                    PlayData.TSavedata.CantStoryAndAchievethisrun = true;
                    var rule = new GDESpecialRuleData(PlayData.SpalcialRule);
                    PlayData.TSavedata.SpRule.Name = $"<size=28><b>{rule.Name}</b></size>";
                    PlayData.TSavedata.SpRule.Desc = rule.Desc;
                    if (PartyInventory.Ins?.SpruleTooltip != null)
                        PartyInventory.Ins.SpruleTooltip.TooltipString = $"{PlayData.TSavedata.SpRule.Name}\n{PlayData.TSavedata.SpRule.Desc}";
                    PlayData.TSavedata.SpRule.Key = PlayData.SpalcialRule;
                }

                GamepadManager.IsLayoutMode = false;
                GameHooks.CloseActiveCharSelect();
                TrapHandler.ShowTrapBanner("It's Lucy! and Lucy. and Lucy... and.... Lucy?");
                Plugin.Log("Oops! All Lucy Trap fired");
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log($"Oops! All Lucy Trap trigger failed: {ex}");
                return false;
            }
        }

        internal static void MirrorLucySkinParity()
        {
            try
            {
                if (SaveManager.NowData == null || SaveManager.NowData.EnableSkins == null) return;
                string skinKey = null;
                foreach (var skin in SaveManager.NowData.EnableSkins)
                {
                    if (skin.charKey == GDEItemKeys.Character_LucyC)
                    {
                        skinKey = skin.skinKey;
                        break;
                    }
                }
                if (string.IsNullOrEmpty(skinKey)) return;
                foreach (var key in CloneKeys)
                    CharacterSkinData.ChangeSkin(key, skinKey);
                Plugin.Log($"Oops! All Lucy Trap: mirrored skin '{skinKey}'");
            }
            catch (Exception ex)
            {
                Plugin.Log($"MirrorLucySkinParity failed: {ex}");
            }
        }

        internal static void EnsureLucyClones()
        {
            try
            {
                var master = GDEDataManager.masterData;
                if (master == null || !master.TryGetValue(GDEItemKeys.Character_LucyC, out object source))
                {
                    if (master != null) Plugin.Log("Oops! All Lucy Trap: Character_LucyC missing from GDE masterData");
                    return;
                }
                int added = 0;
                foreach (var key in CloneKeys)
                {
                    if (master.ContainsKey(key)) continue;
                    if (!(DeepCopy(source) is Dictionary<string, object> clone)) continue;
                    clone["Off"] = true;
                    clone["Lock"] = false;
                    master[key] = clone;
                    added++;
                }
                if (added > 0)
                {
                    GDEDataManager.BuildDataKeysBySchemaList();
                    Plugin.Log($"Oops! All Lucy Trap: registered {added} clone key(s)");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log($"EnsureLucyClones failed: {ex}");
            }
        }
    }
}
