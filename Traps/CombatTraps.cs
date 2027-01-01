namespace ChronoArkAP.Traps
{
    internal static class CombatTraps
    {
        internal const long WellBreadTrapId = 80000429;
        internal const long LetsGoGamblingTrapId = 80000430;

        internal static bool WellBread(string trapName) => TrapHandler.StubEffect(trapName);

        internal static bool LetsGoGambling(string trapName) => TrapHandler.StubEffect(trapName);
    }
}
