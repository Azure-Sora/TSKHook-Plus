using System.Text.Json;

namespace TSKHook;

/// <summary>Per-response associations for the two illustrated lists. Holds only
/// translation keys and source hashes, never a response, player data or artwork.</summary>
public sealed class UiBannerCatalog
{
    private readonly Dictionary<string,(string Key, string Hash)> entries = new(StringComparer.Ordinal);
    public bool Events { get; }
    private UiBannerCatalog(bool events) => Events = events;

    public static UiBannerCatalog Read(string api, JsonElement root)
    {
        if (api is not ("StoryEventList" or "GachaList")) return null;
        var events = api == "StoryEventList";
        var catalog = new UiBannerCatalog(events);
        var list = events ? "event_list" : "gacha_list";
        var title = events ? "quest_name" : "gacha_name";
        var path = "$.result." + list + "[]." + title;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("result", out var result) ||
            result.ValueKind != JsonValueKind.Object || !result.TryGetProperty(list, out var rows) ||
            rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() > 512) return catalog;
        var duplicates = new HashSet<string>(StringComparer.Ordinal);
        var parent = UiJsonContext.Extend(UiJsonContext.Extend(new Dictionary<string,string>(),root),result);
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty(title, out var name) ||
                name.ValueKind != JsonValueKind.String || !row.TryGetProperty("banner_id", out var banner) ||
                banner.ValueKind is not (JsonValueKind.Number or JsonValueKind.String)) continue;
            var source = name.GetString();
            if (string.IsNullOrWhiteSpace(source) || source.Length > 256) continue;
            var sprite = banner.ToString();
            if (events) sprite = "m_event_" + sprite;
            if (!Accepts(sprite,events) || duplicates.Contains(sprite)) continue;
            var hash = UiJsonTranslator.Sha256(source);
            var key = UiTextKeyBuilder.Build(api,path,source,hash,UiJsonContext.Extend(parent,row)).Key;
            if (catalog.entries.TryGetValue(sprite,out var old) && old != (key,hash))
            {
                // Reused banner art is not an identity when two titles disagree.
                catalog.entries.Remove(sprite);
                duplicates.Add(sprite);
            }
            else catalog.entries[sprite] = (key,hash);
        }
        return catalog;
    }

    public static bool Accepts(string sprite, bool events)
    {
        if (string.IsNullOrEmpty(sprite)) return false;
        var prefix = events ? "m_event_" : sprite.StartsWith("m_common_gacha_",StringComparison.Ordinal)
            ? "m_common_gacha_" : "m_gacha_";
        if (!sprite.StartsWith(prefix,StringComparison.Ordinal) || sprite.Length <= prefix.Length ||
            sprite.Length > prefix.Length + 10) return false;
        for (var i = prefix.Length; i < sprite.Length; i++)
            if (sprite[i] is < '0' or > '9') return false;
        return true;
    }

    public string Resolve(string sprite, UiTranslationIndex index, ChineseScript script)
    {
        if (sprite == null || !entries.TryGetValue(sprite,out var entry) ||
            !index.TryGet(entry.Key,entry.Hash,out var text,out _) ||
            text.Length > 80 || text.Contains('<') || text.Contains('>') ||
            text.Any(c => c is >= '\u3041' and <= '\u3096' or >= '\u30a1' and <= '\u30fa')) return null;
        return ChineseTextConverter.Convert(text.Replace('\n',' ').Replace('\r',' ').Trim(),script);
    }
}
