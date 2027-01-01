using System;
using System.Collections.Generic;
using GameDataEditor;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using Random = System.Random;

namespace ChronoArkAP.Traps
{
    internal static class FieldTraps
    {
        private static readonly Random _rng = new Random();

        internal const long CostumeChangeTrapId = 80000426;
        internal const long LucyRocketTrapId = 80000427;
        internal const long BunnyTrapId = 80000428;

        internal static bool CostumeChange(string trapName)
        {
            try
            {
                if (SaveManager.NowData == null) return false;

                int changed = 0;
                var skinOptions = BuildSkinOptions();
                var party = PlayData.TSavedata?.Party;
                if (party != null)
                {
                    for (int i = party.Count - 1; i >= 0; i--)
                    {
                        var character = party[i];
                        if (character == null) continue;
                        string charKey = character.KeyData;
                        if (string.IsNullOrEmpty(charKey) || charKey == GDEItemKeys.Character_LucyC) continue;
                        if (RandomizeCharacterSkin(charKey, skinOptions)) changed++;
                    }
                }

                if (RandomizeLucySkin()) changed++;

                FieldSystem.instance?.PartyWindowInit();

                TrapHandler.ShowTrapBanner("Costume Party!");
                Plugin.Log($"costume change trap applied to {changed} entry(ies)");
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log($"costume change trap failed: {ex.Message}");
                return false;
            }
        }

        private static bool RandomizeCharacterSkin(string charKey, Dictionary<string, List<string>> optionsByChar)
        {
            if (!optionsByChar.TryGetValue(charKey, out var options) || options.Count <= 1) return false;

            string current = CurrentSkinKey(charKey);
            var candidates = new List<string>(options);
            candidates.Remove(current);
            if (candidates.Count == 0) candidates = new List<string>(options);

            string pick = candidates[_rng.Next(candidates.Count)];
            CharacterSkinData.ChangeSkin(charKey, pick);
            return true;
        }

        private static string CurrentSkinKey(string charKey) =>
            CharacterSkinData.GetSkinData(charKey)?.Key ?? string.Empty;

        private static Dictionary<string, List<string>> BuildSkinOptions()
        {
            var optionsByChar = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            if (!GDEDataManager.GetAllDataKeysBySchema(GDESchemaKeys.Character_Skin, out var allKeys))
                return optionsByChar;

            bool swimDlc = CharacterSkinData.SteamDLCCheck(2780000u);
            bool casinoDlc = CharacterSkinData.SteamDLCCheck(3193720u);

            for (int i = 0; i < allKeys.Count; i++)
            {
                var skin = new GDECharacter_SkinData(allKeys[i]);
                var character = skin?.Character;
                if (character == null || string.IsNullOrEmpty(character.Key) || string.IsNullOrEmpty(skin.Key))
                    continue;

                var skinType = skin.SkinType;
                if (skinType != null)
                {
                    string typeKey = skinType.Key;
                    if (typeKey == GDEItemKeys.Character_SkinType_Swim && !swimDlc) continue;
                    if (typeKey == GDEItemKeys.Character_SkinType_Casino && !casinoDlc) continue;
                }

                if (!optionsByChar.TryGetValue(character.Key, out var keys))
                {
                    keys = new List<string> { string.Empty };
                    optionsByChar[character.Key] = keys;
                }
                if (!keys.Contains(skin.Key)) keys.Add(skin.Key);
            }

            return optionsByChar;
        }

        private static bool RandomizeLucySkin()
        {
            var keys = new List<string>(CharacterSkinData._lucySkinKeys);
            if (keys.Count == 0) return false;

            string current = SaveManager.NowData?.LucySkin;
            keys.Remove(current);
            if (keys.Count == 0) keys = new List<string>(CharacterSkinData._lucySkinKeys);

            string pick = keys[_rng.Next(keys.Count)];
            CharacterSkinData.ChangeSkin(pick);
            return true;
        }

        private const int RocketPhaseIdle = 0;
        private const int RocketPhaseRoot = 1;
        private const int RocketPhaseBurn = 2;

        private const float RocketCountdownSeconds = 3.0f;
        private const float RocketBurnSeconds = 4.0f;
        private const float RocketBurnInterval = 0.05f;
        private const float RocketJitterAmount = 0.12f;

        private static int _rocketPhase = RocketPhaseIdle;
        private static float _rocketElapsed;
        private static float _rocketNextBurnTime;
        private static PlayerJump _rocketJump;
        private static PlayerController _rocketControl;
        private static Transform _rocketVisual;
        private static int _rocketStartingJumpLeft = -1;
        private static int _rocketSavedSpeedPer = -1;
        private static bool _rocketSavedStopRun;
        private static bool _rocketStopRunSaved;
        private static string _rocketLastBanner = string.Empty;

        internal static bool LucyRocket(string trapName)
        {
            try
            {
                var control = FieldSystem.instance?.Playercontrol;
                if (control == null)
                {
                    Plugin.Log("lucy rocket trap: no Playercontrol");
                    return TrapHandler.StubEffect(trapName);
                }

                _rocketControl = control;
                _rocketJump = control.Jumpval;
                _rocketVisual = control.LucyCharMiantr;

                _rocketStartingJumpLeft = _rocketJump != null
                    ? Mathf.Max(1, _rocketJump.JumpLeft)
                    : 1;

                if (_rocketSavedSpeedPer < 0) _rocketSavedSpeedPer = control.SpeedPer;
                control.SpeedPer = 0;

                if (!_rocketStopRunSaved)
                {
                    _rocketSavedStopRun = control.StopRun;
                    _rocketStopRunSaved = true;
                }
                control.StopRun = true;

                _rocketPhase = RocketPhaseRoot;
                _rocketElapsed = 0f;
                _rocketNextBurnTime = 0f;
                _rocketLastBanner = string.Empty;

                TrapHandler.ShowTrapBanner(RocketCountdownBanner(0f));
                Plugin.Log($"lucy rocket trap armed: countdown {RocketCountdownSeconds}s + burn {RocketBurnSeconds}s");
                return true;
            }
            catch (Exception ex)
            {
                ResetRocketEffect();
                Plugin.Log($"lucy rocket trap failed: {ex.Message}");
                return false;
            }
        }

        private static void UpdateRocketEffect()
        {
            if (_rocketPhase == RocketPhaseIdle) return;

            if (!TrapHandler.IsContextActive(TrapContext.FieldOutOfCombat))
            {
                Plugin.Log("lucy rocket trap: context lost");
                ResetRocketEffect();
                return;
            }

            _rocketElapsed += Time.deltaTime;

            if (_rocketPhase == RocketPhaseRoot)
            {
                if (_rocketElapsed >= RocketCountdownSeconds)
                {
                    BeginRocketBurn();
                    return;
                }

                if (_rocketVisual != null)
                {
                    var local = _rocketVisual.localPosition;
                    local.x = (float)((_rng.NextDouble() * 2.0 - 1.0) * RocketJitterAmount);
                    _rocketVisual.localPosition = local;
                }
                ShowRocketCountdown();
                return;
            }

            if (_rocketPhase == RocketPhaseBurn)
            {
                if (_rocketElapsed >= RocketCountdownSeconds + RocketBurnSeconds)
                {
                    FinishRocketBurn();
                    return;
                }

                if (_rocketElapsed >= _rocketNextBurnTime)
                {
                    _rocketNextBurnTime = _rocketElapsed + RocketBurnInterval;
                    ApplyRocketJumpImpulse();
                }
            }
        }

        private static void BeginRocketBurn()
        {
            // burn starts with movement unlocked; jump charges stay spent until landing
            if (_rocketStopRunSaved)
            {
                var control = _rocketControl ?? FieldSystem.instance?.Playercontrol;
                if (control != null)
                {
                    control.SpeedPer = _rocketSavedSpeedPer < 0 ? 125 : _rocketSavedSpeedPer;
                    control.StopRun = _rocketSavedStopRun;
                }
            }
            _rocketSavedSpeedPer = -1;
            _rocketStopRunSaved = false;

            if (_rocketVisual != null)
            {
                var local = _rocketVisual.localPosition;
                local.x = 0f;
                _rocketVisual.localPosition = local;
            }

            _rocketPhase = RocketPhaseBurn;
            _rocketNextBurnTime = _rocketElapsed;
            _rocketLastBanner = string.Empty;

            TrapHandler.ShowTrapBanner("Lift off!");
            Plugin.Log("lucy rocket trap: lift off");
        }

        private static void FinishRocketBurn()
        {
            if (_rocketStopRunSaved)
            {
                var control = _rocketControl ?? FieldSystem.instance?.Playercontrol;
                if (control != null)
                {
                    control.SpeedPer = _rocketSavedSpeedPer < 0 ? 125 : _rocketSavedSpeedPer;
                    control.StopRun = _rocketSavedStopRun;
                }
            }
            _rocketSavedSpeedPer = -1;
            _rocketStopRunSaved = false;

            if (_rocketVisual != null)
            {
                var local = _rocketVisual.localPosition;
                local.x = 0f;
                _rocketVisual.localPosition = local;
            }

            if (_rocketStartingJumpLeft >= 0)
            {
                var jump = _rocketJump ?? (_rocketControl ?? FieldSystem.instance?.Playercontrol)?.Jumpval;
                if (jump != null)
                {
                    int left = _rocketStartingJumpLeft - 1;
                    jump.JumpLeft = left < 0 ? 0 : left;
                }
                _rocketStartingJumpLeft = -1;
            }

            _rocketPhase = RocketPhaseIdle;
            Plugin.Log("lucy rocket trap: landed");
        }

        private static void ResetRocketEffect()
        {
            bool wasActive = _rocketPhase != RocketPhaseIdle;

            if (wasActive)
            {
                if (_rocketStopRunSaved)
                {
                    var control = _rocketControl ?? FieldSystem.instance?.Playercontrol;
                    if (control != null)
                    {
                        control.SpeedPer = _rocketSavedSpeedPer < 0 ? 125 : _rocketSavedSpeedPer;
                        control.StopRun = _rocketSavedStopRun;
                    }
                }
                _rocketSavedSpeedPer = -1;
                _rocketStopRunSaved = false;

                if (_rocketVisual != null)
                {
                    var local = _rocketVisual.localPosition;
                    local.x = 0f;
                    _rocketVisual.localPosition = local;
                }

                if (_rocketStartingJumpLeft >= 0)
                {
                    var jump = _rocketJump ?? (_rocketControl ?? FieldSystem.instance?.Playercontrol)?.Jumpval;
                    if (jump != null)
                    {
                        int left = _rocketStartingJumpLeft - 1;
                        jump.JumpLeft = left < 0 ? 0 : left;
                    }
                    _rocketStartingJumpLeft = -1;
                }
            }

            _rocketPhase = RocketPhaseIdle;
            _rocketElapsed = 0f;
            _rocketNextBurnTime = 0f;
            _rocketJump = null;
            _rocketControl = null;
            _rocketVisual = null;
            _rocketStartingJumpLeft = -1;
            _rocketSavedSpeedPer = -1;
            _rocketSavedStopRun = false;
            _rocketLastBanner = string.Empty;

            if (wasActive) Plugin.Log("lucy rocket trap: state reset");
        }

        private static void ApplyRocketJumpImpulse()
        {
            var jump = _rocketJump ?? (_rocketControl ?? FieldSystem.instance?.Playercontrol)?.Jumpval;
            if (jump == null) return;

            int left = jump.JumpLeft - 1;
            jump.JumpLeft = left < 0 ? 0 : left;
            jump.JumpSpeed = jump.Jump;
        }

        private static void ShowRocketCountdown()
        {
            string text = RocketCountdownBanner(_rocketElapsed);
            if (string.Equals(text, _rocketLastBanner, StringComparison.Ordinal)) return;
            _rocketLastBanner = text;
            TrapHandler.ShowTrapBanner(text);
        }

        private static string RocketCountdownBanner(float elapsed)
        {
            if (elapsed >= RocketCountdownSeconds) return "Lift off!";

            int step = (int)elapsed;
            if (step < 0) step = 0;
            if (step > 2) step = 2;
            return $"{3 - step}...";
        }

        private const float BunnySeconds = 10f;
        private const float BunnyGroundY = 0.07f;

        private static float _bunnyTimeRemaining;
        private static PlayerJump _bunnyJump;
        private static int _bunnySavedJumpLeft = -1;

        private static readonly string[] _bunnyWords = { "Bounce", "Bounce", "bounce", "bounce", "bounce" };
        private static readonly int[] _bunnyDesignSizes = { 42, 36, 30, 24, 18 };

        internal static void InstallBunnyLandingHook()
        {
            try
            {
                var target = AccessTools.Method(typeof(PlayerJump), nameof(PlayerJump.FixedUpdate), Type.EmptyTypes);
                if (target == null)
                {
                    Plugin.Log("failed to patch PlayerJump.FixedUpdate");
                    return;
                }

                var harmony = new Harmony("ChronoArkAP.Traps.FieldTraps");
                harmony.Patch(target, postfix: new HarmonyMethod(typeof(FieldTraps), nameof(BunnyJumpFixedUpdatePostfix)));
                Plugin.Log("patched PlayerJump.FixedUpdate");
            }
            catch (Exception ex)
            {
                Plugin.Log($"Bunny Trap hook install failed: {ex.Message}");
            }
        }

        public static void BunnyJumpFixedUpdatePostfix(PlayerJump __instance)
        {
            try
            {
                if (_bunnyTimeRemaining <= 0f) return;

                _bunnyJump = __instance;

                var control = __instance.MainCont;
                if (control == null) return;

                var trans = control.LucyCharMiantr;
                if (trans == null) return;

                bool nowGrounded = __instance.JumpSpeed <= 0f && trans.localPosition.y <= BunnyGroundY;
                if (!nowGrounded) return;
                if (!TrapHandler.IsContextActive(TrapContext.FieldOutOfCombat)) return;
                if (!FieldMovementFree()) return;

                if (_bunnySavedJumpLeft < 0) _bunnySavedJumpLeft = __instance.JumpLeft;

                int left = __instance.JumpLeft - 1;
                __instance.JumpLeft = left < 0 ? 0 : left;
                __instance.JumpSpeed = __instance.Jump;
            }
            catch (Exception ex)
            {
                _bunnyTimeRemaining = 0f;
                RestoreBunnyJumpLeft();
                Plugin.Log($"bunny landing hook error: {ex.Message}");
            }
        }

        private static void RestoreBunnyJumpLeft()
        {
            if (_bunnySavedJumpLeft < 0) return;
            try
            {
                if (_bunnyJump != null) _bunnyJump.JumpLeft = _bunnySavedJumpLeft;
            }
            catch { }
            _bunnySavedJumpLeft = -1;
            _bunnyJump = null;
        }

        internal static bool BunnyTrap(string trapName)
        {
            try
            {
                _bunnyTimeRemaining = BunnySeconds;
                _bunnyJump = null;
                _bunnySavedJumpLeft = -1;
                TrapHandler.ShowTrapBanner(BunnyBannerText());
                Plugin.Log($"bunny trap armed: {BunnySeconds}s auto-bounce");
                return true;
            }
            catch (Exception ex)
            {
                _bunnyTimeRemaining = 0f;
                RestoreBunnyJumpLeft();
                Plugin.Log($"bunny trap failed: {ex.Message}");
                return false;
            }
        }

        internal static void UpdateActiveEffects()
        {
            UpdateRocketEffect();
            UpdateBunnyEffect();
        }

        private static void UpdateBunnyEffect()
        {
            if (_bunnyTimeRemaining <= 0f) return;

            if (!TrapHandler.IsContextActive(TrapContext.FieldOutOfCombat))
            {
                _bunnyTimeRemaining = 0f;
                RestoreBunnyJumpLeft();
                return;
            }

            _bunnyTimeRemaining -= Time.deltaTime;
            if (_bunnyTimeRemaining <= 0f)
            {
                _bunnyTimeRemaining = 0f;
                RestoreBunnyJumpLeft();
            }
        }

        private static bool FieldMovementFree()
        {
            var control = FieldSystem.instance?.Playercontrol;
            if (control == null || !control.enabled || control.StopRun) return false;

            var events = EventSystem.current;
            return events == null || !events.IsPointerOverGameObject();
        }

        private static string BunnyBannerText()
        {
            var parts = new List<string>();
            for (int i = 0; i < _bunnyWords.Length; i++)
            {
                int size = TrapBannerRenderer.ScaleFontSize(_bunnyDesignSizes[i]);
                parts.Add($"<size={size}>{_bunnyWords[i]}</size>");
            }
            return string.Join(", ", parts);
        }
    }
}
