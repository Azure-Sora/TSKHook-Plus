namespace TSKHook;

/// <summary>Positive and negative results belong to one immutable translation index.</summary>
public sealed class RenderedTextCache
{
    private readonly UiTranslationIndex index;
    private readonly UiLocalLabels labels;
    private readonly int capacity;
    private readonly object gate = new();
    private readonly Dictionary<(string, ChineseScript), string> results = new();
    private readonly Queue<(string, ChineseScript)> order = new();
    public RenderedTextCache(UiTranslationIndex index, int capacity = 4096, UiLocalLabels labels = null)
    { this.index = index; this.capacity = Math.Max(1, capacity); this.labels = labels ?? UiLocalLabels.Empty; }
    public int Count { get { lock (gate) return results.Count; } }
    public bool TryTranslate(string source, ChineseScript script, out string translated, out bool cached)
    {
        translated = null;
        cached = false;
        if (string.IsNullOrEmpty(source) || source.Length > 4096 || !CaptureTextFilter.ShouldCapture("$.rendered_text",source)) return false;
        lock (gate)
        {
            var key = (source, script);
            if (results.TryGetValue(key, out translated)) { cached = true; return translated != null; }
            // Prefer the exact Japanese source, then the package's displayed
            // Chinese. Never feed a local correction into another correction.
            var direct = labels.TryGet(source, out var value);
            if (direct || UiRenderedTextTranslator.TryTranslate(source, index, out value))
            {
                value = ChineseTextConverter.Convert(value, script);
                if (!direct && labels.TryGet(value, out var corrected))
                    value = ChineseTextConverter.Convert(corrected, script);
                if (!string.Equals(value, source, StringComparison.Ordinal)) translated = value;
            }
            if (results.Count >= capacity) results.Remove(order.Dequeue());
            results.Add(key, translated);
            order.Enqueue(key);
            return translated != null;
        }
    }
}
