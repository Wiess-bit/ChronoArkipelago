using System;
using System.Collections.Generic;
using ChronoArkAP.AP;

namespace ChronoArkAP.Bridge
{
    internal static class FillerHandler
    {
        internal const string TimeMoneySmallName = "Time Money (5)";
        internal const string TimeMoneyLargeName = "Time Money (10)";
        internal const string ChestKeyName = "Chest Key";
        internal const string GoldSmallName = "Gold Bundle (300)";
        internal const string GoldLargeName = "Gold Bundle (600)";
        internal const string SoulstoneSmallName = "Soulstone Bundle (2)";
        internal const string SoulstoneLargeName = "Soulstone Bundle (4)";

        internal const string KindTimeMoney = "time_money";
        internal const string KindChestKey = "chest_key";
        internal const string KindGold = "gold";
        internal const string KindSoulstone = "soulstone";
        internal const string ChestKeyGameId = "Item_Key";

        private static readonly Dictionary<string, int> _amountByName = new Dictionary<string, int>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> _kindByName = new Dictionary<string, string>(StringComparer.Ordinal);

        static FillerHandler()
        {
            RegisterName(TimeMoneySmallName, KindTimeMoney, 5);
            RegisterName(TimeMoneyLargeName, KindTimeMoney, 10);
            RegisterName(ChestKeyName, KindChestKey, 1);
            RegisterName(GoldSmallName, KindGold, 300);
            RegisterName(GoldLargeName, KindGold, 600);
            RegisterName(SoulstoneSmallName, KindSoulstone, 2);
            RegisterName(SoulstoneLargeName, KindSoulstone, 4);
        }

        private static void RegisterName(string name, string kind, int amount)
        {
            _amountByName[name] = amount;
            _kindByName[name] = kind;
        }

        internal static bool IsFillerId(int itemId) =>
            APTables.TryGetItemKey(itemId, out string key) && IsFillerName(key);

        internal static bool IsFillerName(string apName) =>
            !string.IsNullOrEmpty(apName) && _kindByName.ContainsKey(apName);

        internal static int AmountOf(string apName) =>
            !string.IsNullOrEmpty(apName) && _amountByName.TryGetValue(apName, out int amount) ? amount : 0;

        internal static bool TryHandleFiller(int itemId, string suffix, out string summary)
        {
            summary = null;
            return APTables.TryGetItemKey(itemId, out string key) && TryHandleFillerByName(key, suffix, out summary);
        }

        internal static bool TryHandleFillerByName(string apName, string suffix, out string summary)
        {
            summary = null;
            if (string.IsNullOrEmpty(apName) || !_kindByName.TryGetValue(apName, out string kind)) return false;
            return Dispatch(apName, kind, suffix, out summary);
        }

        private static bool Dispatch(string apName, string kind, string suffix, out string summary)
        {
            int amount = AmountOf(apName);
            if (amount <= 0)
            {
                summary = null;
                return false;
            }

            if (string.Equals(kind, KindTimeMoney, StringComparison.Ordinal))
            {
                if (!GameHooks.TryGrantTimeMoney(amount))
                {
                    summary = null;
                    return false;
                }
                Plugin.Log($"filler granted via AP: {apName} ({amount} Time Money){suffix}");
                summary = $"{apName} ({amount} Time Money){suffix}";
                return true;
            }

            Deposit(kind, amount, apName, suffix, out summary);
            return summary != null;
        }

        private static void Deposit(string kind, int amount, string apName, string suffix, out string summary)
        {
            summary = null;
            try
            {
                string detail;
                if (string.Equals(kind, KindGold, StringComparison.Ordinal))
                {
                    SaveStore.DepositGold(amount);
                    detail = $"Bank Gold: {SaveStore.BankGold}";
                }
                else if (string.Equals(kind, KindSoulstone, StringComparison.Ordinal))
                {
                    SaveStore.DepositSoulstones(amount);
                    detail = $"Bank Soulstones: {SaveStore.BankSoulstones}";
                }
                else if (string.Equals(kind, KindChestKey, StringComparison.Ordinal))
                {
                    SaveStore.DepositKeys(amount);
                    detail = $"Bank Keys: {SaveStore.BankKeys}";
                }
                else
                {
                    return;
                }

                summary = $"{apName} ({detail}){suffix}";
                try { ToastOverlay.Show($"{apName} banked ({detail})", true); }
                catch { }
                Plugin.Log($"filler banked via AP: {apName} ({amount}) -> {detail}{suffix}");
            }
            catch (Exception ex)
            {
                summary = null;
                Plugin.Log($"filler bank deposit failed for {apName}: {ex.Message}");
            }
        }

        internal static bool WithdrawGold(int amount)
        {
            if (amount <= 0) return false;
            if (!SaveStore.TryWithdrawGold(amount)) return false;
            if (PlayData.TSavedata == null)
            {
                SaveStore.DepositGold(amount);
                return false;
            }
            try
            {
                PlayData.Gold += amount;
                Plugin.Log($"bank withdrawal: gold: {amount} (now {PlayData.Gold})");
                return true;
            }
            catch (Exception ex)
            {
                SaveStore.DepositGold(amount);
                Plugin.Log($"bank withdrawal failed for gold: {ex.Message}");
                return false;
            }
        }

        internal static bool WithdrawSoulstones(int amount)
        {
            if (amount <= 0) return false;
            if (!SaveStore.TryWithdrawSoulstones(amount)) return false;
            if (PlayData.TSavedata == null)
            {
                SaveStore.DepositSoulstones(amount);
                return false;
            }
            try
            {
                PlayData.Soul += amount;
                Plugin.Log($"bank withdrawal: soulstones: {amount} (now {PlayData.Soul})");
                return true;
            }
            catch (Exception ex)
            {
                SaveStore.DepositSoulstones(amount);
                Plugin.Log($"bank withdrawal failed for soulstones: {ex.Message}");
                return false;
            }
        }

        internal static bool WithdrawKey()
        {
            if (!SaveStore.TryWithdrawKey()) return false;
            if (PlayData.TSavedata == null || PartyInventory.InvenM == null)
            {
                SaveStore.DepositKeys(1);
                return false;
            }
            try
            {
                ReplacementPatches.InOwnGrant = true;
                try { PartyInventory.InvenM.AddNewItem(ChestKeyGameId); }
                finally { ReplacementPatches.InOwnGrant = false; }
                Plugin.Log($"bank withdrawal: chest key (now {SaveStore.BankKeys} keys banked)");
                return true;
            }
            catch (Exception ex)
            {
                SaveStore.DepositKeys(1);
                Plugin.Log($"bank withdrawal failed for chest key: {ex.Message}");
                return false;
            }
        }
    }
}
