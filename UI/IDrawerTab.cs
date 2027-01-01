using UnityEngine;

namespace ChronoArkAP.UI
{
    internal interface IDrawerTab
    {
        string Title { get; }
        void EnsureRoot(Transform parent);
        void SetActive(bool active);
        void Invalidate();
    }
}
