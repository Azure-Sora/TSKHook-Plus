using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BepInEx;

namespace TSKHook;

internal static class UiTextCaptureService
{
    private readonly record struct Key(ulong A, ulong B, ulong C, ulong D);
    // The history is immutable once published. Observations during startup
    // are rechecked against it at flush time, before opening the file for append.
    private static Task<HashSet<Key>> history;
    private static readonly HashSet<Key> Seen = new(); // under LifecycleLock
    private static readonly ArrayBufferWriter<byte> LiveKey = new(512);
    private static readonly ConcurrentQueue<(Key Key,CaptureRecord Record)> Pending = new();
    private static readonly object FlushLock = new();
    private static readonly object LifecycleLock = new();
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static Timer flushTimer;
    private static string outputDirectory;
    private static string outputFile;
    private static int initialized;
    private static int shuttingDown;
    private static int parseErrorCount;
    private static long observedResponses;
    private static long capturedTexts;

    internal static void Initialize() => Configure();

    internal static void Configure()
    {
        lock (LifecycleLock)
        {
            if (Volatile.Read(ref shuttingDown) != 0) return;
            flushTimer?.Dispose();
            flushTimer = null;
            if (!TSKConfig.UiCaptureEnabled)
            {
                Flush(waitForHistory:true);
                return;
            }
            if (Volatile.Read(ref initialized) == 0)
            {
                outputDirectory = Path.Combine(Paths.PluginPath, "TSKHook", "ui_capture");
                outputFile = Path.Combine(outputDirectory, "ui_texts_v2.jsonl");
                Directory.CreateDirectory(outputDirectory);
                RepairIncompleteTail();
                history = Task.Run(LoadExistingKeys);
                Volatile.Write(ref initialized, 1);
            }
            var period = TimeSpan.FromSeconds(Math.Max(1, TSKConfig.UiCaptureFlushSeconds));
            flushTimer = new Timer(_ => Flush(), null, period, period);
        }
    }

    internal static void Observe(string apiName, string formattedResponse)
    {
        lock (LifecycleLock) ObserveCore(apiName, formattedResponse);
    }

    // When translations are active the translator is already visiting the
    // original fields. Do not parse a second document or keep the response.
    internal static UiSourceObserver BeginResponse()
    {
        if (!TSKConfig.UiCaptureEnabled || Volatile.Read(ref initialized) == 0 ||
            Volatile.Read(ref shuttingDown) != 0) return null;
        Interlocked.Increment(ref observedResponses);
        return RecordOriginal;
    }
    private static void RecordOriginal(string apiName,string path,string source,
        IReadOnlyDictionary<string,string> context,string hash)
    {
        try
        {
            lock (LifecycleLock)
                if (TSKConfig.UiCaptureEnabled && shuttingDown == 0) AddRecord(apiName,path,source,context,hash);
        }
        catch (Exception exception)
        {
            if (Interlocked.Increment(ref parseErrorCount) <= 5)
                Plugin.Global.Log.LogWarning($"[UI Capture] Could not record a label from {apiName}: {exception.Message}");
        }
    }

    private static void ObserveCore(string apiName, string formattedResponse)
    {
        if (!TSKConfig.UiCaptureEnabled || Volatile.Read(ref initialized) == 0 ||
            Volatile.Read(ref shuttingDown) != 0 || string.IsNullOrWhiteSpace(formattedResponse))
        {
            return;
        }

        // FormatData is also called for non-JSON intermediate payloads. Match
        // the translation path's object/array gate instead of warning on them.
        var trimmed = formattedResponse.AsSpan().TrimStart();
        if (trimmed.Length == 0 || trimmed[0] is not ('{' or '[')) return;

        Interlocked.Increment(ref observedResponses);

        try
        {
            using var document = JsonDocument.Parse(formattedResponse);
            ExtractStrings(apiName, "$", document.RootElement,
                new Dictionary<string, string>(StringComparer.Ordinal));
        }
        catch (JsonException exception)
        {
            var errorNumber = Interlocked.Increment(ref parseErrorCount);
            if (errorNumber <= 5)
            {
                Plugin.Global.Log.LogWarning(
                    $"[UI Capture] FormatData result for {apiName} was not JSON: {exception.Message}");
            }
        }
        catch (Exception exception)
        {
            Plugin.Global.Log.LogWarning($"[UI Capture] Failed to inspect {apiName}: {exception}");
        }
    }

    internal static void Shutdown()
    {
        lock (LifecycleLock) ShutdownCore();
    }

    private static void ShutdownCore()
    {
        if (Interlocked.Exchange(ref shuttingDown, 1) != 0)
        {
            return;
        }

        flushTimer?.Dispose();
        flushTimer = null;
        Flush(waitForHistory:true);

        if (Volatile.Read(ref initialized) != 0 && TSKConfig.UiCaptureEnabled)
        {
            Plugin.Global.Log.LogInfo(
                $"[UI Capture] Stopped. Responses: {Interlocked.Read(ref observedResponses)}, " +
                $"unique texts: {Interlocked.Read(ref capturedTexts)}, pending: {Pending.Count}.");
        }
    }

    private static void ExtractStrings(string apiName, string path, JsonElement element,
        IReadOnlyDictionary<string, string> inheritedContext)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var objectContext = UiJsonContext.Extend(inheritedContext, element);
                foreach (var property in element.EnumerateObject())
                {
                    ExtractStrings(apiName, path + "." + property.Name, property.Value, objectContext);
                }
                break;

            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    ExtractStrings(apiName, path + "[]", item, inheritedContext);
                }
                break;

            case JsonValueKind.String:
                var source = element.GetString();
                if (CaptureTextFilter.ShouldCapture(path, source))
                {
                    AddRecord(apiName, path, source, inheritedContext,UiJsonTranslator.Sha256(source));
                }
                break;
        }
    }

    private static void AddRecord(string apiName, string path, string source,
        IReadOnlyDictionary<string, string> context,string sourceHash)
    {
        var sorted = context.Count == 0 ? null : ToSortedDictionary(context);
        var key = BuildKey(apiName, path, sourceHash, sorted, LiveKey);
        if (history.IsCompletedSuccessfully && history.Result.Contains(key) || !Seen.Add(key))
        {
            return;
        }

        Pending.Enqueue((key,new CaptureRecord
        {
            SchemaVersion = 2,
            ApiName = apiName,
            Path = path,
            Context = sorted,
            Source = source,
            SourceHash = sourceHash,
            FirstSeenUtc = DateTime.UtcNow.ToString("O")
        }));
    }

    // Fields have explicit lengths and context keys use ordinal order. The
    // historical file may have a different JSON property order or escaping.
    private static Key BuildKey(string apiName, string path, string sourceHash,
        SortedDictionary<string,string> context, ArrayBufferWriter<byte> buffer)
    {
        static void Add(ArrayBufferWriter<byte> writer,string value)
        {
            value ??= "";
            var span = writer.GetSpan(checked(4 + Encoding.UTF8.GetMaxByteCount(value.Length)));
            int count = Encoding.UTF8.GetBytes(value.AsSpan(),span[4..]);
            BinaryPrimitives.WriteInt32LittleEndian(span,count);
            writer.Advance(count + 4);
        }
        buffer.Clear();
        Add(buffer,apiName);
        Add(buffer,path);
        Add(buffer,sourceHash);
        if (context != null)
            foreach (var pair in context) { Add(buffer,pair.Key); Add(buffer,pair.Value); }
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(buffer.WrittenSpan,hash);
        return new(BinaryPrimitives.ReadUInt64LittleEndian(hash),BinaryPrimitives.ReadUInt64LittleEndian(hash[8..]),
            BinaryPrimitives.ReadUInt64LittleEndian(hash[16..]),BinaryPrimitives.ReadUInt64LittleEndian(hash[24..]));
    }

    private static SortedDictionary<string, string> ToSortedDictionary(
        IReadOnlyDictionary<string, string> source)
    {
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in source)
        {
            result[pair.Key] = pair.Value;
        }

        return result;
    }

    private static void Flush(bool waitForHistory = false)
    {
        if (Pending.IsEmpty || string.IsNullOrEmpty(outputFile))
        {
            return;
        }

        lock (FlushLock)
        {
            if (Pending.IsEmpty)
            {
                return;
            }

            if (!waitForHistory && !history.IsCompleted) return;
            var records = new List<(Key Key,CaptureRecord Record)>();
            try
            {
                var previous = history.GetAwaiter().GetResult();
                Directory.CreateDirectory(outputDirectory);
                while (Pending.TryDequeue(out var record))
                {
                    if (!previous.Contains(record.Key)) records.Add(record);
                }

                if (records.Count > 0)
                {
                    var lines = new List<string>(records.Count);
                    foreach (var record in records)
                    {
                        lines.Add(JsonSerializer.Serialize(record.Record, JsonOptions));
                    }

                    using var file = new FileStream(outputFile, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
                    var originalLength = file.Length;
                    file.Position = originalLength;
                    try
                    {
                        var bytes = new UTF8Encoding(false).GetBytes(string.Join(Environment.NewLine, lines) + Environment.NewLine);
                        file.Write(bytes, 0, bytes.Length);
                        file.Flush(true);
                    }
                    catch
                    {
                        file.SetLength(originalLength);
                        throw;
                    }
                    Interlocked.Add(ref capturedTexts,lines.Count);
                    Plugin.Global.Log.LogInfo($"[UI Capture] Saved {lines.Count} new texts.");
                }
            }
            catch (Exception exception)
            {
                foreach (var record in records)
                {
                    Pending.Enqueue(record);
                }

                Plugin.Global.Log.LogError($"[UI Capture] Failed to write capture file: {exception}");
            }
        }
    }

    private sealed class HistoryRecord
    {
        public string ApiName { get; set; }
        public string Path { get; set; }
        public Dictionary<string,string> Context { get; set; }
        public string SourceHash { get; set; }
    }

    private static HashSet<Key> LoadExistingKeys()
    {
        var keys = new HashSet<Key>();
        if (!File.Exists(outputFile)) return keys;
        var watch = Stopwatch.StartNew();
        var buffer = new ArrayBufferWriter<byte>(512);
        int invalid = 0;
        try
        {
            keys.EnsureCapacity((int)Math.Min(262144,new FileInfo(outputFile).Length / 560));
            foreach (var line in File.ReadLines(outputFile))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    // No need to materialize previous source texts, dates or extra metadata.
                    var record = JsonSerializer.Deserialize<HistoryRecord>(line,JsonOptions);
                    if (record == null || string.IsNullOrEmpty(record.ApiName) || string.IsNullOrEmpty(record.Path) ||
                        string.IsNullOrEmpty(record.SourceHash))
                    { invalid++; continue; }
                    var sorted = record.Context?.Count > 0 ? ToSortedDictionary(record.Context) : null;
                    keys.Add(BuildKey(record.ApiName,record.Path,record.SourceHash,sorted,buffer));
                }
                catch (JsonException) { invalid++; }
            }
            if (invalid > 0) Plugin.Global.Log.LogWarning($"[UI Capture] Skipped {invalid} invalid historical records.");
            Plugin.Global.Log.LogInfo($"[UI Capture] Loaded {keys.Count} existing capture keys in background ({watch.ElapsedMilliseconds} ms).");
        }
        catch (Exception exception)
        {
            Plugin.Global.Log.LogWarning($"[UI Capture] Could not read existing capture file: {exception.Message}");
        }
        return keys;
    }

    private static void RepairIncompleteTail()
    {
        if (!File.Exists(outputFile)) return;
        using var file = new FileStream(outputFile, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        if (file.Length == 0) return;
        file.Position = file.Length - 1;
        if (file.ReadByte() == '\n') return;
        var buffer = new byte[65536];
        var position = file.Length;
        long completeLength = 0;
        while (position > 0)
        {
            var count = (int)Math.Min(buffer.Length, position);
            position -= count;
            file.Position = position;
            var read = file.Read(buffer, 0, count);
            var newline = Array.LastIndexOf(buffer, (byte)'\n', read - 1, read);
            if (newline < 0) continue;
            completeLength = position + newline + 1;
            break;
        }
        // Preserve the interrupted fragment before truncating it; future appends remain valid JSONL.
        file.Position = completeLength;
        var backupPath = outputFile + ".incomplete-" + Guid.NewGuid().ToString("N");
        using (var backup = File.Create(backupPath)) { file.CopyTo(backup); backup.Flush(true); }
        file.SetLength(completeLength);
        Plugin.Global.Log.LogWarning("[UI Capture] Preserved an incomplete trailing record before resuming capture.");
    }

    private sealed class CaptureRecord
    {
        public int SchemaVersion { get; set; }
        public string ApiName { get; set; }
        public string Path { get; set; }
        public SortedDictionary<string, string> Context { get; set; }
        public string Source { get; set; }
        public string SourceHash { get; set; }
        public string FirstSeenUtc { get; set; }
    }
}
