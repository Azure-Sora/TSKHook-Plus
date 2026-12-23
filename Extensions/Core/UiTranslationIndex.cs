using System;
using System.Collections.Generic;

namespace TSKHook;

public sealed class UiTranslationIndex
{
    public const int MaximumTemplateCount = 128;
    public const string HandbookPrefix = "handbook:";
    public static readonly UiTranslationIndex Empty =
        new(new Dictionary<string, UiRuntimeTranslation>(StringComparer.Ordinal));

    private readonly IReadOnlyDictionary<string, UiRuntimeTranslation> exact;
    private readonly IReadOnlyDictionary<string, UiRuntimeTranslation> uniqueBySourceHash;
    private readonly IReadOnlyDictionary<string, UiRuntimeTranslation> renderedBySourceHash;
    private readonly HashSet<string> ambiguousRendered;
    private readonly Dictionary<char, List<UiTextFormatPattern>> renderedPatterns = new();

    public UiTranslationIndex(IReadOnlyDictionary<string, UiRuntimeTranslation> translations)
    {
        exact = translations ?? new Dictionary<string, UiRuntimeTranslation>(StringComparer.Ordinal);

        var general = exact.Where(x => !x.Key.StartsWith(HandbookPrefix,StringComparison.Ordinal)).Select(x => x.Value);
        uniqueBySourceHash = BuildUnique(general, false, out var ambiguous);
        renderedBySourceHash = BuildUnique(general, true, out ambiguousRendered);
        int patternCount = 0;
        foreach (var (key,row) in exact)
        {
            if (key.StartsWith(HandbookPrefix,StringComparison.Ordinal))
            {
                HandbookCount++;
                if (!row.RenderedOnly || row.SourceTemplate != null || key != HandbookPrefix + row.SourceHash ||
                    !RuntimeAsset.IsSha256(row.SourceHash) || row.Translation is not { Length: > 0 and <= UiHandbook.MaxBody } ||
                    row.Translation.Contains('\0') || HandbookCount > 5000)
                    throw new InvalidDataException("Invalid handbook entry.");
                continue;
            }
            if (row.SourceTemplate == null) continue;
            if (!row.RenderedOnly) throw new ArgumentException("Text templates must be rendered-only.");
            if (++patternCount > MaximumTemplateCount)
                throw new ArgumentException($"At most {MaximumTemplateCount} rendered templates are supported.");
            var pattern = new UiTextFormatPattern(row.SourceTemplate, row.Translation);
            if (!renderedPatterns.TryGetValue(pattern.First, out var group))
                renderedPatterns.Add(pattern.First, group = new());
            group.Add(pattern);
        }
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

    public int HandbookCount { get; }

    // The same words can be menu labels, control keys, or fragments of a
    // sentence in the handbook. No fallback is shared between those scopes.
    public bool TryGetHandbookText(string source,out string translation)
    {
        translation = null;
        if (HandbookCount == 0 || string.IsNullOrWhiteSpace(source) || source.Length > 4096) return false;
        var hash = UiJsonTranslator.Sha256(source);
        if (!exact.TryGetValue(HandbookPrefix + hash,out var entry)) return false;
        translation = entry.Translation;
        return true;
    }

    public int UniqueSourceHashCount => uniqueBySourceHash.Count;

    public int AmbiguousSourceHashCount { get; }

    internal bool CanRecoverRenderedSource(string hash, string translation) =>
        renderedBySourceHash.TryGetValue(hash,out var entry) && entry.Translation == translation &&
        !TranslationProtection.IsProtectedSourceHash(hash);

    public bool TryGetRenderedText(string source, out string translation)
    {
        translation = null;
        if (string.IsNullOrWhiteSpace(source)) return false;
        var label = source.Trim();
        if (TranslationProtection.IsProtectedSource(label)) return false;
        if (TryGetLabel(source, out translation, out var blocked)) return true;
        // TMP sometimes pads a title or countdown. Keep authored spaces and line
        // breaks intact. Never retry ambiguous text against a less specific key.
        if (blocked || label.Length == source.Length || !TryGetLabel(label, out translation, out _))
            return false;
        var start = source.Length - source.TrimStart().Length;
        translation = source[..start] + translation + source[(start + label.Length)..];
        return true;
    }

    private bool TryGetLabel(string source, out string translation, out bool blocked)
    {
        translation = null;
        var hash = UiJsonTranslator.Sha256(source);
        blocked = ambiguousRendered.Contains(hash);
        if (blocked) return false;
        if (renderedBySourceHash.TryGetValue(hash, out var exactRow))
        {
            translation = exactRow.Translation;
            return !string.IsNullOrWhiteSpace(translation);
        }
        if (!renderedPatterns.TryGetValue(UiTextFormatPattern.Bucket(source[0]), out var candidates))
            return false;
        foreach (var pattern in candidates)
        {
            if (!pattern.TryTranslate(source, out var candidate)) continue;
            if (translation != null && translation != candidate) { blocked = true; translation = null; return false; }
            translation = candidate;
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
