public sealed class ShopListView : UnityEngine.Component
{
    public ListView productList;
}

public sealed class ListView : UnityEngine.Component
{
    public UnityEngine.GameObject itemPrefab;
}

namespace UnityEngine
{
    public sealed class ResourceRequest
    {
        public bool isDone;
        public Object asset;
    }

    public static class Resources
    {
        public static readonly List<string> Calls = new();
        public static Func<string,ResourceRequest> Request = _ => new() { isDone=true };
        public static ResourceRequest LoadAsync(string path,Type type)
        {
            if (type!=typeof(GameObject)) throw new InvalidOperationException();
            Calls.Add(path);
            return Request(path);
        }
    }
}

namespace UnityEngine.ResourceManagement.AsyncOperations
{
    public enum AsyncOperationStatus { None, Failed, Succeeded }
    public sealed class AsyncOperationHandle<T>
    {
        public int Releases;
        public bool Valid = true;
        public bool IsValid() => Valid && Releases == 0;
        public bool IsDone = true;
        public AsyncOperationStatus Status = AsyncOperationStatus.Succeeded;
        public T Result;
        public void Release() { Releases++; }
    }
}

namespace UnityEngine.AddressableAssets
{
    using UnityEngine.ResourceManagement.AsyncOperations;
    public static class Addressables
    {
        public static readonly List<string> Checks = new();
        public static readonly List<string> Loads = new();
        public static Func<string,AsyncOperationHandle<long>> Check = _ => new() {Result=1234};
        public static Func<string,object> Open = _ => throw new InvalidOperationException("Uncached load requested");
        public static AsyncOperationHandle<long> GetDownloadSizeAsync(string path)
        {
            Checks.Add(path);
            return Check(path);
        }
        public static AsyncOperationHandle<T> LoadAssetAsync<T>(Il2CppSystem.Object address)
        {
            Loads.Add(address.Key);
            return (AsyncOperationHandle<T>)Open(address.Key);
        }
    }
}
