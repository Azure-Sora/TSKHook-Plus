using System;
using System.Collections.Generic;

namespace TSKHook;

public sealed class UiTranslationIndex
{
    public static readonly UiTranslationIndex Empty =
        new(new Dictionary<string, UiRuntimeTranslation>(StringComparer.Ordinal));

    private readonly IReadOnlyDictionary<string, UiRuntimeTranslation> exact;
    private readonly IReadOnlyDictionary<string, UiRuntimeTranslation> uniqueBySourceHash;
    private readonly IReadOnlyDictionary<string, UiRuntimeTranslation> renderedBySourceHash;
    private readonly HashSet<string> ambiguousRendered;
    private readonly UiTextFormatPattern[] renderedPatterns;

    public UiTranslationIndex(IReadOnlyDictionary<string, UiRuntimeTranslation> translations)
    {
        exact = translations ?? new Dictionary<string, UiRuntimeTranslation>(StringComparer.Ordinal);

        uniqueBySourceHash = BuildUnique(exact.Values, false, out var ambiguous);
        renderedBySourceHash = BuildUnique(exact.Values, true, out ambiguousRendered);
        var patterns = new List<UiTextFormatPattern>();
        foreach (var row in exact.Values)
        {
            if (row.SourceTemplate == null) continue;
            if (!row.RenderedOnly) throw new ArgumentException("Text templates must be rendered-only.");
            patterns.Add(new UiTextFormatPattern(row.SourceTemplate, row.Translation));
            if (patterns.Count > 64) throw new ArgumentException("At most 64 rendered templates are supported.");
        }
        renderedPatterns = patterns.ToArray();
        AmbiguousSourceHashCount = ambiguous.Count;
    }

    private static Dictionary<string, UiRuntimeTranslation> BuildUnique(
        IEnumerable<UiRuntimeTranslation> rows, bool rendered, out HashSet<string> ambiguous)
    {
        var unique = new Dictionary<string, UiRuntimeTranslation>(StringComparer.Ordinal);
        ambiguous = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in rows)
        {
            if (entry.SourceTemplate != null || (!rendered && entry.RenderedOnly) ||
                string.IsNullOrEmpty(entry.SourceHash) || ambiguous.Contains(entry.SourceHash))
            {
                continue;
            }

            if (!unique.TryGetValue(entry.SourceHash, out var existing))
            {
                unique[entry.SourceHash] = entry;
                continue;
            }

            if (!string.Equals(existing.Translation, entry.Translation, StringComparison.Ordinal))
            {
                unique.Remove(entry.SourceHash);
                ambiguous.Add(entry.SourceHash);
            }
        }

        return unique;
    }

    public int ExactCount => exact.Count;

    public int UniqueSourceHashCount => uniqueBySourceHash.Count;

    public int AmbiguousSourceHashCount { get; }

    public bool TryGetRenderedText(string source, out string translation)
    {
        translation = null;
        if (string.IsNullOrWhiteSpace(source)) return false;
        var label = source.Trim();
        if (TranslationProtection.IsProtectedSource(label)) return false;
        var hash = UiJsonTranslator.Sha256(source);
        if (ambiguousRendered.Contains(hash)) return false;
        if (renderedBySourceHash.TryGetValue(hash, out var exactRow))
        {
            translation = exactRow.Translation;
            return !string.IsNullOrWhiteSpace(translation);
        }
        foreach (var pattern in renderedPatterns)
        {
            if (!pattern.TryTranslate(source, out var candidate)) continue;
            if (translation != null && translation != candidate) { translation = null; return false; }
            translation = candidate;
        }
        // Some TMP buttons pad the same label with a trailing line break in the
        // sort dialog. Only fall back to a unique complete label, never substrings.
        if (translation == null && label.Length != source.Length &&
            renderedBySourceHash.TryGetValue(UiJsonTranslator.Sha256(label), out var row) &&
            !string.IsNullOrWhiteSpace(row.Translation))
        {
            var start = source.Length - source.TrimStart().Length;
            translation = source[..start] + row.Translation + source[(start + label.Length)..];
        }
        return translation != null;
    }

    public bool TryGetUniqueBySourceHash(string sourceHash, out string translation)
    {
        translation = null;
        if (TranslationProtection.IsProtectedSourceHash(sourceHash)) return false;
        if (!uniqueBySourceHash.TryGetValue(sourceHash, out var entry) ||
            string.IsNullOrWhiteSpace(entry.Translation))
        {
            return false;
        }

        translation = entry.Translation;
        return true;
    }

    public bool TryGet(string key, string sourceHash, out string translation, out bool usedHashFallback)
    {
        usedHashFallback = false;
        translation = null;

        if (TranslationProtection.IsProtectedSourceHash(sourceHash)) return false;

        if (exact.TryGetValue(key, out var exactEntry) && !exactEntry.RenderedOnly &&
            string.Equals(exactEntry.SourceHash, sourceHash, StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(exactEntry.Translation))
        {
            translation = exactEntry.Translation;
            return true;
        }

        // Packages compiled before variant migration can still disambiguate by parent key
        // and full source hash, even when other contexts use a different translation.
        const string suffix = ":source_hash=";
        var offset = key.Length - suffix.Length - sourceHash.Length;
        if (offset > 0 && key.AsSpan(offset).StartsWith(suffix, StringComparison.Ordinal) &&
            key.EndsWith(sourceHash, StringComparison.Ordinal) &&
            exact.TryGetValue(key[..offset], out var legacy) && !legacy.RenderedOnly &&
            legacy.SourceHash == sourceHash && !string.IsNullOrWhiteSpace(legacy.Translation))
        {
            translation = legacy.Translation;
            return true;
        }

        if (!TryGetUniqueBySourceHash(sourceHash, out translation))
        {
            return false;
        }

        usedHashFallback = true;
        return true;
    }
}
