namespace TSKHook;

/// <summary>Story dictionaries have a separate origin from the UI packs. A slow
/// or unavailable community service must not prevent game patches from loading.</summary>
internal sealed class Translation
{
    internal static Translation Stories { get; set; }
    private readonly string root;
    private readonly Func<string,CancellationToken,Task<byte[]>> download;
    private readonly Action<string> log;
    private readonly CancellationToken lifetime;
    private readonly Dictionary<string,Section> chapters = new(StringComparer.Ordinal);
    private readonly Section names = new("tsk_name","names");
    private readonly Section extraNames = new("tsk_subname",null);
    private volatile Section current;
    private bool preview;
    private readonly object gate = new();

    // Each task only updates its own section. In particular, a late response
    // from the preceding chapter cannot replace the active chapter.
    private sealed class Section
    {
        internal readonly string Id, LocalName;
        internal volatile Dictionary<string,string> Local, Community;
        internal readonly TaskCompletionSource<bool> FirstRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task Request = Task.CompletedTask;
        internal Task Preview = Task.CompletedTask;
        internal long Stamp, Generation;
        internal long LastUse;
        internal int Waited;
        internal Section(string id,string localName) { Id = id; LocalName = localName; }
        internal bool Lookup(string source,out string value)
        {
            value = null;
            return !string.IsNullOrEmpty(source) && (Local?.TryGetValue(source,out value) == true ||
                Community?.TryGetValue(source,out value) == true);
        }
    }

    internal Translation(string directory, Func<string,CancellationToken,Task<byte[]>> download,
        Action<string> log, CancellationToken lifetime)
    {
        root = directory;
        this.download = download;
        this.log = log;
        this.lifetime = lifetime;
    }

    internal Task Configure(bool usePreview, bool force = false)
    {
        lock (gate)
        {
            preview = usePreview;
            if (force || !usePreview)
                foreach (var pair in chapters.ToArray())
                    if (pair.Value != current && pair.Value.Request.IsCompleted) chapters.Remove(pair.Key);
            var a = Start(names,force);
            var b = Start(extraNames,force);
            var c = current == null ? Task.CompletedTask : Start(current,force);
            return Task.WhenAll(a,b,c);
        }
    }

    internal Task OpenChapter(string label)
    {
        lock (gate)
        {
            if (string.IsNullOrWhiteSpace(label) || label.Length > 96 ||
                label.Any(c => c is not (>= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-')))
            { current = null; return Task.CompletedTask; }
            var id = label.ToLowerInvariant();
            if (id is "tsk_name" or "tsk_subname" or "names" or "con" or "prn" or "aux" or "nul" ||
                (id.Length == 4 && (id.StartsWith("lpt") || id.StartsWith("com")) && char.IsDigit(id[3])))
            { current = null; return Task.CompletedTask; }
            if (!chapters.TryGetValue(id,out var section))
            {
                if (chapters.Count >= 16)
                    chapters.Remove(chapters.Values.MinBy(x => x.LastUse).Id);
                chapters[id] = section = new Section(id,id);
            }
            section.LastUse = Environment.TickCount64;
            var task = Start(section,false);
            current = section;
            return task;
        }
    }

    internal Task CheckPreviews()
    {
        lock (gate)
        {
            if (!preview) return Task.CompletedTask;
            var a = RefreshLocal(names,false);
            var b = current == null ? Task.CompletedTask : RefreshLocal(current,false);
            return a.IsCompleted && b.IsCompleted ? Task.CompletedTask : Task.WhenAll(a,b);
        }
    }

    internal bool TryName(string source,out string value) =>
        names.Lookup(source,out value) || extraNames.Lookup(source,out value);

    internal bool TryChapter(string source,out string value)
    {
        value = null;
        var chapter = current;
        if (chapter == null || string.IsNullOrEmpty(source)) return false;
        // Utage sometimes parses all cells together. Give the first cold chapter
        // a single bounded head start. Cached and subsequent lookups never wait
        // for a remote refresh, even if the endpoint is down.
        if (Interlocked.Exchange(ref chapter.Waited,1) == 0)
        {
            if (!chapter.Preview.IsCompleted) chapter.Preview.Wait(100);
            if (chapter.Community == null && chapter.Local == null)
                chapter.FirstRead.Task.Wait(750);
        }
        return current == chapter && chapter.Lookup(source,out value);
    }

    private Task Start(Section section,bool force)
    {
        var local = RefreshLocal(section,force);
        if (section.Request.IsCompleted && (force || section.Community == null) && !lifetime.IsCancellationRequested)
        {
            section.Request = Task.Run(async () =>
            {
                try { await RefreshCommunity(section,force).ConfigureAwait(false); }
                finally { section.FirstRead.TrySetResult(true); }
            });
        }
        return Task.WhenAll(local,section.Request);
    }

    private Task RefreshLocal(Section section,bool force)
    {
        if (section.LocalName == null) return Task.CompletedTask;
        var path = Path.Combine(root,"story_preview",section.LocalName+".json");
        long stamp;
        try { stamp = preview && File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks : 0; }
        catch (Exception e) { log($"Cannot check story preview ({e.GetType().Name})."); return Task.CompletedTask; }
        if (section.Stamp == stamp && !force) return section.Preview;
        section.Stamp = stamp;
        var generation = ++section.Generation;
        if (stamp == 0)
        {
            section.Local = null;
            return section.Preview = Task.CompletedTask;
        }
        return section.Preview = Task.Run(() =>
        {
            try
            {
                var translations = StoryDictionary.ReadFile(path,local:true);
                lock (gate)
                    if (generation == section.Generation && !lifetime.IsCancellationRequested)
                        section.Local = translations;
            }
            catch (Exception e) { log($"Invalid local {section.LocalName}.json, kept previous translations ({e.GetType().Name})."); }
        });
    }

    private async Task RefreshCommunity(Section section,bool force)
    {
        var path = Path.Combine(root,"story_cache",section.Id+".json");
        if (section.Community == null && File.Exists(path))
        {
            try
            {
                section.Community = StoryDictionary.ReadFile(path);
                section.FirstRead.TrySetResult(true);
                if (!force && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < TimeSpan.FromHours(24)) return;
            }
            catch (Exception e) { log($"Ignored invalid {section.Id} cache ({e.GetType().Name})."); }
        }
        try
        {
            var data = await download(section.Id,lifetime).ConfigureAwait(false);
            var translations = StoryDictionary.Parse(data);
            lifetime.ThrowIfCancellationRequested();
            section.Community = translations;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try { File.WriteAllBytes(tmp,data); File.Move(tmp,path,true); }
                finally { if (File.Exists(tmp)) File.Delete(tmp); }
            }
            catch (Exception e) { log($"Could not cache {section.Id} ({e.GetType().Name})."); }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception e) { log($"Community dictionary {section.Id} unavailable, kept existing text ({e.GetType().Name})."); }
    }

}
