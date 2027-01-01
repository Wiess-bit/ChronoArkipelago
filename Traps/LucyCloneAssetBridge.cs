using System;
using System.Collections.Generic;
using GameDataEditor;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;

namespace ChronoArkAP.Traps
{
    internal static class LucyCloneAssetBridge
    {
        internal const string ProviderIdValue = "ChronoArkAP.LucyCloneProvider";
        internal const string LocatorIdValue = "ChronoArkAP.LucyCloneLocator";

        private static LucyCloneLocator locator;
        private static LucyCloneProvider provider;
        private static bool registered;

        internal static void Register()
        {
            if (registered) return;
            try
            {
                locator = new LucyCloneLocator();
                provider = new LucyCloneProvider();
                Addressables.AddResourceLocator(locator);
                Addressables.ResourceManager.ResourceProviders.Add(provider);
                registered = true;
                Plugin.Log("Lucy clone Addressables bridge registered");
            }
            catch (Exception ex)
            {
                Plugin.Log("LucyCloneAssetBridge.Register failed:" + ex);
            }
        }

        internal static void Unregister()
        {
            if (!registered) return;
            try
            {
                if (locator != null) Addressables.RemoveResourceLocator(locator);
                if (provider != null) Addressables.ResourceManager.ResourceProviders.Remove(provider);
            }
            catch (Exception ex)
            {
                Plugin.Log("LucyCloneAssetBridge.Unregister failed:" + ex);
            }
            locator = null;
            provider = null;
            registered = false;
        }
    }

    internal sealed class LucyCloneLocator : IResourceLocator
    {
        public string LocatorId => LucyCloneAssetBridge.LocatorIdValue;

        public IEnumerable<object> Keys => new object[0];

        public bool Locate(object key, Type type, out IList<IResourceLocation> locations)
        {
            locations = null;
            var text = key as string;
            if (text == null || !OopsAllLucyTrap.IsCloneKey(text)) return false;
            if (type != null && !typeof(GameObject).IsAssignableFrom(type)) return false;
            var loc = new ResourceLocationBase("LucyClone", text, LucyCloneAssetBridge.ProviderIdValue, type);
            loc.Data = text;
            locations = new List<IResourceLocation> { loc };
            return true;
        }
    }

    internal sealed class LucyCloneProvider : ResourceProviderBase
    {
        public override string ProviderId => LucyCloneAssetBridge.ProviderIdValue;

        public override void Provide(ProvideHandle provideHandle)
        {
            Type type = provideHandle.Type;
            if (type == null || typeof(GameObject).IsAssignableFrom(type))
            {
                AsyncOperationHandle<GameObject> handle = Addressables.LoadAssetAsync<GameObject>(GDEItemKeys.Character_LucyC);
                handle.Completed += (AsyncOperationHandle<GameObject> op) => CompleteFrom(op, provideHandle);
            }
            else
            {
                provideHandle.Complete<object>(null, false, new Exception("LucyClone bridge: unsupported request type " + (type == null ? "null" : type.FullName)));
            }
        }

        private static void CompleteFrom(AsyncOperationHandle<GameObject> op, ProvideHandle provideHandle)
        {
            try
            {
                GameObject prefab = op.Result;
                if (prefab != null) provideHandle.Complete(prefab, true, null);
                else provideHandle.Complete<object>(null, false, op.OperationException ?? new Exception("LucyClone bridge: LucyC prefab unavailable"));
            }
            catch (Exception ex)
            {
                provideHandle.Complete<object>(null, false, ex);
            }
        }
    }
}