using System;
using ChronoArkAP.AP;

namespace ChronoArkAP.Bridge
{
    internal static class StartingBonuses
    {
        private static bool _runStartingBonusApplied;

        internal static void ApplyRunStartBonuses()
        {
            if (_runStartingBonusApplied)
            {
                Plugin.Log("StartingBonuses: run starting bonus already granted this run; skipping");
                return;
            }

            _runStartingBonusApplied = true;

            try { ApplyOne("PlayData.Gold", SaveStore.StartingGoldBonus, () => PlayData.Gold, v => PlayData.Gold = v); }
            catch (Exception ex) { Plugin.Log($"StartingBonuses gold scan error: {ex.Message}"); }

            try { ApplyOne("PlayData.Soul", SaveStore.StartingSoulStonesBonus, () => PlayData.Soul, v => PlayData.Soul = v); }
            catch (Exception ex) { Plugin.Log($"StartingBonuses soul stone scan error: {ex.Message}"); }
        }

        internal static void ResetRunStartingBonus()
        {
            if (!_runStartingBonusApplied) return;
            _runStartingBonusApplied = false;
            Plugin.Log("StartingBonuses: run boundary cleared (PlayData.init); starting bonus latch reset");
        }

        internal static void AddGold(int amount) =>
            ApplyOne("PlayData.Gold", amount, () => PlayData.Gold, v => PlayData.Gold = v);

        internal static void AddSoulStones(int amount) =>
            ApplyOne("PlayData.Soul", amount, () => PlayData.Soul, v => PlayData.Soul = v);

        private static void ApplyOne(string label, int delta, Func<int> read, Action<int> write)
        {
            if (delta == 0) return;

            try
            {
                int current = read();
                int next = current + delta;
                write(next);
                Plugin.Log($"StartingBonuses: {label} {current} -> {next}");
            }
            catch (Exception ex)
            {
                Plugin.Log($"StartingBonuses could not write {label}: {ex.Message}");
            }
        }
    }
}
