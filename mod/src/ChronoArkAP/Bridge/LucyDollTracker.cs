using System;

namespace ChronoArkAP.Bridge
{
    internal static class LucyDollTracker
    {
        private static readonly object _lock = new object();
        private static int _countThisRun;

        public static int Count
        {
            get { lock (_lock) return _countThisRun; }
        }

        public static void Add(int foreignItemId)
        {
            lock (_lock) _countThisRun++;
            Plugin.Log("Lucy Doll collected: foreign item id " + foreignItemId +
                      " (this run: " + Count + ")");
        }

        public static void Reset()
        {
            lock (_lock) _countThisRun = 0;
            Plugin.Log("Lucy Doll counter reset (new run)");
        }
    }
}
