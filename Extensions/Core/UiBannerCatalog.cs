using System.Text.Json;

namespace TSKHook;

public enum UiBannerKind { Unknown, Event, Gacha, Exchange }

/// <summary>Per-response associations for illustrated lists. Holds only
/// translation keys and source hashes, never a response, player data or artwork.</summary>
public sealed class UiBannerCatalog
{
    private readonly Dictionary<string,(string Key, string Hash)> entries = new(StringComparer.Ordinal);
    public UiBannerKind Kind { get; }
    private UiBannerCatalog(UiBannerKind kind) => Kind = kind;

    public static UiBannerCatalog Read(string api, JsonElement root)
    {
        var (kind,list,title) = api switch
        {
            "StoryEventList" => (UiBannerKind.Event,"event_list","quest_name"),
            "GachaList" => (UiBannerKind.Gacha,"gacha_list","gacha_name"),
            "ShopList" => (UiBannerKind.Exchange,"shop_list","shop_name"),
            _ => (UiBannerKind.Unknown,null,null)
        };
        if (kind == UiBannerKind.Unknown) return null;
        var catalog = new UiBannerCatalog(kind);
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
            // Store IDs do not correspond to artwork IDs. Only use the image
            // identifier actually supplied on the same row as the title.
            if (kind == UiBannerKind.Event) sprite = "m_event_" + sprite;
            if (Classify(sprite) != kind || duplicates.Contains(sprite)) continue;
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

    public static UiBannerKind Classify(string sprite)
    {
        if (string.IsNullOrEmpty(sprite) || sprite.Length > 40) return UiBannerKind.Unknown;
        var i = sprite.Length;
        while (i > 0 && sprite[i-1] is >= '0' and <= '9') i--;
        if (i == sprite.Length || sprite.Length - i > 10) return UiBannerKind.Unknown;
        var prefix = sprite.AsSpan(0,i);
        if (prefix.SequenceEqual("m_event_")) return UiBannerKind.Event;
        if (prefix.SequenceEqual("m_gacha_") || prefix.SequenceEqual("m_common_gacha_")) return UiBannerKind.Gacha;
        if (prefix.SequenceEqual("btn_exchange_event_") || prefix.SequenceEqual("btn_exchange_gacha_") ||
            prefix.SequenceEqual("btn_common_exchange_gacha_")) return UiBannerKind.Exchange;
        return UiBannerKind.Unknown;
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
