using System.Diagnostics;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UObject = UnityEngine.Object;

namespace TSKHook;

/// <summary>Main-thread GPU submission/polling, shared immutable CPU atlas snapshots, no synchronous waits.</summary>
internal static class UiTextureReadback
{
    private const long CacheBytes = 128L * 1024 * 1024;
    private static readonly Dictionary<int, Entry> Entries = new();
    private static readonly Queue<Entry> Waiting = new();
    // The six quest cards fit within the same byte budget as two large
    // readbacks. Count every live target, including cancelled requests that
    // still own GPU memory. An oversized atlas can only run by itself.
    private const int MaxInFlight = 6;
    private const long InFlightBytes = 20L * 1024 * 1024;
    private static readonly List<Entry> InFlight = new(MaxInFlight);
    private static long retained;
    private static long nextTrim;
    private static bool checkedApi, asynchronous;
    internal static bool IsAsynchronous => asynchronous;
    private static RequestTexture requestTexture;
    private static RequestBool done, failed;
    private static RequestInt dataSize;
    private static RequestData data;

    // ABI from Unity 2021.3's public reference source. The game strips the C# request wrapper,
    // but retains these engine icalls. Resolve all of them before submitting anything.
    [StructLayout(LayoutKind.Sequential)]
    private struct Request { public IntPtr Pointer; public int Version; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void RequestTexture(IntPtr texture, int mip, GraphicsFormat format, IntPtr destination, out Request request);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)] private delegate bool RequestBool(ref Request request);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int RequestInt(ref Request request);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr RequestData(ref Request request, int layer);

    private sealed class Entry
    {
        internal Texture Source;
        internal int Width, Height;
        internal RenderTexture Target;
        internal Request Request;
        internal readonly TaskCompletionSource<RgbaPixels> Result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal long LastUse, Bytes;
        internal bool Discard;
    }

    internal static Task<RgbaPixels> Get(Texture source)
    {
        var id = source.GetInstanceID();
        if (Entries.TryGetValue(id, out var entry))
        {
            if (entry.Source != null && entry.Source == source)
            { entry.LastUse = Stopwatch.GetTimestamp(); return entry.Result.Task; }
            // Unity can recycle an instance ID after an atlas is unloaded.
            entry.Discard = true;
            retained -= entry.Bytes;
            Entries.Remove(id);
            if (!InFlight.Contains(entry)) entry.Result.TrySetCanceled();
        }
        var width = source.width; var height = source.height;
        if (width <= 0 || height <= 0 || width > 8192 || height > 8192) throw new InvalidDataException("Unsupported atlas dimensions.");
        entry = new Entry { Source = source, Width = width, Height = height, LastUse = Stopwatch.GetTimestamp() };
        Entries[id] = entry;
        Waiting.Enqueue(entry);
        return entry.Result.Task;
    }

    internal static void SubmitPending()
    {
        if (asynchronous && Waiting.Count != 0) Submit();
    }

    // During a burst of OnEnable calls, offer the source texture before
    // walking the atlas geometry. This only queues a shared async snapshot,
    // never touches the renderer, and cannot upload an unverified texture.
    internal static void Prime(Texture source)
    {
        if (!asynchronous || source == null || Waiting.Count + InFlight.Count >= MaxInFlight) return;
        if (Entries.ContainsKey(source.GetInstanceID())) return;
        if ((long)source.width * source.height * 4 > InFlightBytes) return;
        _ = Get(source);
    }

    private static bool Fits(int width, int height)
    {
        if (InFlight.Count == 0) return true;
        long bytes = (long)width * height * 4;
        foreach (var item in InFlight) bytes += (long)item.Width * item.Height * 4;
        return bytes <= InFlightBytes;
    }

    // Keep two slots for foreground artwork. The compatibility path admits
    // at most one queued read and never reads synchronously from LateUpdate.
    internal static bool CanStartBackground(int width, int height) =>
        Waiting.Count == 0 && InFlight.Count < MaxInFlight - 2 && Fits(width,height);

    internal static void Update(bool allowNewWork)
    {
        if (allowNewWork && Entries.Count > 0 && Stopwatch.GetTimestamp() >= nextTrim)
        {
            nextTrim = Stopwatch.GetTimestamp() + 5 * Stopwatch.Frequency;
            Trim();
        }
        // Unity may complete requests out of order. Poll each request every
        // frame, including when settings change or a battle has begun.
        for (var i = InFlight.Count - 1; i >= 0; i--)
        {
            var active = InFlight[i];
            try
            {
                if (!done(ref active.Request)) continue;
                if (active.Discard) { active.Result.TrySetCanceled(); continue; }
                if (failed(ref active.Request)) throw new InvalidDataException("GPU readback failed; keeping original artwork.");
                var length = checked(active.Width*active.Height*4);
                if (dataSize(ref active.Request) != length) throw new InvalidDataException("Unexpected GPU readback size.");
                var bytes = new byte[length];
                var pointer = data(ref active.Request, 0);
                if (pointer == IntPtr.Zero) throw new InvalidDataException("GPU readback returned no pixels.");
                Marshal.Copy(pointer, bytes, 0, bytes.Length);
                Complete(active, new(active.Width, active.Height, bytes));
            }
            catch (Exception e) { active.Result.TrySetException(e); }
            finally
            {
                // A request still in flight must retain its render target until Unity reports done.
                if (active.Result.Task.IsCompleted)
                {
                    InFlight.RemoveAt(i);
                    RenderTexture.ReleaseTemporary(active.Target);
                    active.Target = null;
                }
            }
        }
        if (!allowNewWork || Waiting.Count == 0) return;
        CheckApi();
        Submit();
    }

    private static void Submit()
    {
        while (InFlight.Count < MaxInFlight && Waiting.TryPeek(out var next))
        {
            if (next.Discard || next.Source == null)
            {
                Waiting.Dequeue();
                next.Result.TrySetCanceled();
                continue;
            }
            if (!Fits(next.Width,next.Height)) break;
            Waiting.Dequeue();
            Begin(next);
            if (!asynchronous) break; // One compatibility read per Update, never from LateUpdate.
        }
    }

    private static void Begin(Entry next)
    {
        try
        {
            if (asynchronous)
            {
                next.Target = RenderTexture.GetTemporary(next.Width,next.Height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
                Graphics.Blit(next.Source,next.Target);
                requestTexture(IL2CPP.Il2CppObjectBaseToPtr(next.Target),0,GraphicsFormat.R8G8B8A8_SRGB,IntPtr.Zero,out next.Request);
                InFlight.Add(next);
            }
            else
            {
                // Compatibility path only runs outside battle, one atlas per frame, and shares its result.
                var texture = UiImagePixels.Read(next.Source);
                try
                {
                    var raw = texture.GetRawTextureData();
                    var bytes = new byte[checked(next.Width*next.Height*4)];
                    if (raw.Length != bytes.Length) throw new InvalidDataException("Unexpected CPU atlas size.");
                    // Bulk copy avoids millions of IL2CPP indexer calls.
                    Marshal.Copy(IntPtr.Add(raw.Pointer, IntPtr.Size*4),bytes,0,bytes.Length);
                    Complete(next,new(next.Width,next.Height,bytes));
                }
                finally { UObject.Destroy(texture); }
            }
        }
        catch (Exception e)
        {
            if (next.Target != null) RenderTexture.ReleaseTemporary(next.Target);
            next.Result.TrySetException(e);
        }
    }

    private static void Complete(Entry entry, RgbaPixels pixels)
    {
        entry.Bytes = pixels.Bytes.LongLength; retained += entry.Bytes;
        entry.Result.TrySetResult(pixels);
        if (retained > CacheBytes) Trim();
    }
    // A finished standalone artwork no longer needs its original CPU copy.
    // Other consumers still hold the task. Never cancel a pending read or
    // evict a new Unity object that happens to have the same instance ID.
    internal static void Forget(Texture source)
    {
        if (source == null || !Entries.TryGetValue(source.GetInstanceID(),out var entry) ||
            entry.Source == null || entry.Source != source || !entry.Result.Task.IsCompletedSuccessfully) return;
        retained -= entry.Bytes;
        Entries.Remove(source.GetInstanceID());
    }
    private static void Trim()
    {
        // Only completed CPU snapshots are evicted. Workers retain their own Task/result lease.
        var now = Stopwatch.GetTimestamp();
        foreach (var pair in Entries.ToArray())
            if (pair.Value.Result.Task.IsCompleted && (retained > CacheBytes || pair.Value.Source == null ||
                now-pair.Value.LastUse > 15*Stopwatch.Frequency))
            { retained -= pair.Value.Bytes; Entries.Remove(pair.Key); }
    }
    internal static void Clear()
    {
        foreach (var entry in Entries.Values)
        {
            entry.Discard = true;
            if (!InFlight.Contains(entry)) entry.Result.TrySetCanceled();
        }
        Entries.Clear(); Waiting.Clear(); retained = 0;
        // No waits. Update drains pending requests even while images are off.
    }
    private static T Resolve<T>(string name) where T : Delegate
    {
        var pointer = IL2CPP.il2cpp_resolve_icall(name);
        if (pointer == IntPtr.Zero) throw new NotSupportedException(name);
        return Marshal.GetDelegateForFunctionPointer<T>(pointer);
    }
    private static void CheckApi()
    {
        if (checkedApi) return;
        checkedApi = true;
        try
        {
            if (IntPtr.Size != 8 || !Application.unityVersion.StartsWith("2021.3.",StringComparison.Ordinal) || !SystemInfo.supportsAsyncGPUReadback)
                throw new NotSupportedException("Unity version or graphics backend");
            requestTexture = Resolve<RequestTexture>("UnityEngine.Rendering.AsyncGPUReadback::Request_Internal_Texture_2_Injected");
            done = Resolve<RequestBool>("UnityEngine.Rendering.AsyncGPUReadbackRequest::IsDone_Injected");
            failed = Resolve<RequestBool>("UnityEngine.Rendering.AsyncGPUReadbackRequest::HasError_Injected");
            dataSize = Resolve<RequestInt>("UnityEngine.Rendering.AsyncGPUReadbackRequest::GetLayerDataSize_Injected");
            data = Resolve<RequestData>("UnityEngine.Rendering.AsyncGPUReadbackRequest::GetDataRaw_Injected");
            asynchronous = true;
            Plugin.Global.Log.LogInfo("[UI Images] Shared asynchronous GPU readback enabled (Unity 2021.3).");
        }
        catch (Exception e)
        {
            Plugin.Global.Log.LogInfo("[UI Images] Async readback unavailable; shared compatibility readbacks are deferred until outside battle: " + e.Message);
        }
    }
}
