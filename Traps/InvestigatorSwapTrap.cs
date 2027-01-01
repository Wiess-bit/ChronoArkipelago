namespace ChronoArkAP.Traps
{
    internal static class InvestigatorSwapTrap
    {
        internal const long SwapTrapId = 80000431;

        internal static bool Trigger(string trapName) => TrapHandler.StubEffect(trapName);
    }
}
