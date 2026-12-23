using System.Text.Json;

namespace TSKHook;

public enum UiBannerKind { Unknown, Event, Gacha, Exchange, Product, Home }

/// <summary>Per-response associations for illustrated lists. Holds only
/// sprite names, translation keys and source hashes, never a response or player data.</summary>
public sealed class UiBannerCatalog
{
    private readonly Dictionary<string,(string Key, string Hash)> entries = new(StringComparer.Ordinal);
    public UiBannerKind Kind { get; }
    public IEnumerable<string> Sprites => entries.Keys;
    private UiBannerCatalog(UiBannerKind kind) => Kind = kind;

    public static UiBannerCatalog Read(string api, JsonElement root)
    {
        var (kind,list,title) = api switch
        {
            "StoryEventList" => (UiBannerKind.Event,"event_list","quest_name"),
            "GachaList" => (UiBannerKind.Gacha,"gacha_list","gacha_name"),
            "ShopList" => (UiBannerKind.Exchange,"shop_list","shop_name"),
            "ShopTop" => (UiBannerKind.Product,"suggestion_product_list","product_name"),
            "HomeData" => (UiBannerKind.Home,"banner_list",""),
            _ => (UiBannerKind.Unknown,null,null)
        };
        if (kind == UiBannerKind.Unknown) return null;
        var catalog = new UiBannerCatalog(kind);
        var path = "$.result." + list + "[]." + title;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("result", out var result) ||
            result.ValueKind != JsonValueKind.Object || !result.TryGetProperty(list, out var rows) ||
            rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() > 512)
            return kind == UiBannerKind.Home ? null : catalog;
        if (kind == UiBannerKind.Home)
        {
            // A carousel row contains only artwork and navigation. Retain no
            // links and use the file identifier solely to schedule local checks.
            foreach (var row in rows.EnumerateArray())
                if (row.ValueKind == JsonValueKind.Object && Id(row,"file_name") is { } file && UiBannerArtRule.IsBanner(file))
                    catalog.entries.TryAdd(file,default);
            return catalog;
        }
        var duplicates = new HashSet<string>(StringComparer.Ordinal);
        var parent = UiJsonContext.Extend(UiJsonContext.Extend(new Dictionary<string,string>(),root),result);
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty(title, out var name) ||
                name.ValueKind != JsonValueKind.String) continue;
            var source = name.GetString();
            if (string.IsNullOrWhiteSpace(source) || source.Length > 256) continue;
            var hash = UiJsonTranslator.Sha256(source);
            var key = UiTextKeyBuilder.Build(api,path,source,hash,UiJsonContext.Extend(parent,row)).Key;
            void Add(string sprite)
            {
                if (Classify(sprite) != kind || duplicates.Contains(sprite)) return;
                if (catalog.entries.TryGetValue(sprite,out var old) && old != (key,hash))
                {
                    catalog.entries.Remove(sprite);
                    duplicates.Add(sprite);
                }
                else catalog.entries[sprite] = (key,hash);
            }
            // Shop and product IDs need not equal their artwork IDs. Likewise
            // the banner and large title in a recruit pool have separate keys.
            if (kind == UiBannerKind.Product)
            {
                if (Id(row,"illust_id") is { } art) Add(art.StartsWith("product_",StringComparison.Ordinal) ? art : "product_" + art);
                continue;
            }
            if (Id(row,"banner_id") is { } banner && !IsGachaLogo(banner))
                Add(kind == UiBannerKind.Event ? "m_event_" + banner : banner);
            if (kind == UiBannerKind.Gacha && Id(row,"bg_id") is { } bg)
            {
                var logo = bg + "_logo";
                if (IsGachaLogo(logo)) Add(logo);
            }
        }
        return catalog;
    }

    private static string Id(JsonElement row,string field) =>
        row.TryGetProperty(field,out var id) && id.ValueKind is JsonValueKind.String or JsonValueKind.Number &&
        id.ToString() is {Length: > 0 and <= 40} value ? value : null;

    public static bool IsGachaLogo(string name) => IsGachaLayer(name,"_logo");
    public static bool IsGachaFront(string name) => IsGachaLayer(name,"_front");
    public static bool IsTicketButton(string name)
    {
        const string prefix = "btn_pickup_ticket_";
        if (name == null || name.Length != prefix.Length + 7 || !name.StartsWith(prefix,StringComparison.Ordinal)) return false;
        for (var i = prefix.Length; i < name.Length; i++) if (name[i] is < '0' or > '9') return false;
        return true;
    }
    private static bool IsGachaLayer(string name, string suffix)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 32 || !name.EndsWith(suffix,StringComparison.Ordinal)) return false;
        int prefix = name.StartsWith("page_bg_",StringComparison.Ordinal) ? 8 :
            name.StartsWith("page_common_bg_",StringComparison.Ordinal) ? 15 : 0;
        var end = name.Length - suffix.Length;
        if (prefix == 0 || end - prefix is < 4 or > 8) return false;
        for (var i=prefix; i<end; i++) if (name[i] is < '0' or > '9') return false;
        return true;
    }

    public static UiBannerKind Classify(string sprite)
    {
        if (string.IsNullOrEmpty(sprite) || sprite.Length > 40) return UiBannerKind.Unknown;
        if (IsGachaLogo(sprite)) return UiBannerKind.Gacha;
        var i = sprite.Length;
        while (i > 0 && sprite[i-1] is >= '0' and <= '9') i--;
        if (i == sprite.Length || sprite.Length - i > 10) return UiBannerKind.Unknown;
        var prefix = sprite.AsSpan(0,i);
        if (prefix.SequenceEqual("product_") && sprite.Length - i is >= 5 and <= 8) return UiBannerKind.Product;
        if (prefix.SequenceEqual("m_event_")) return UiBannerKind.Event;
        if (prefix.SequenceEqual("m_gacha_") || prefix.SequenceEqual("m_common_gacha_")) return UiBannerKind.Gacha;
        if (prefix.SequenceEqual("btn_exchange_event_") || prefix.SequenceEqual("btn_exchange_gacha_") ||
            prefix.SequenceEqual("btn_common_exchange_gacha_")) return UiBannerKind.Exchange;
        return UiBannerKind.Unknown;
    }

    public string Resolve(string sprite, UiTranslationIndex index, ChineseScript script)
    {
        if (Kind == UiBannerKind.Home || sprite == null || !entries.TryGetValue(sprite,out var entry) ||
            !index.TryGet(entry.Key,entry.Hash,out var text,out _) ||
            text.Length > 80 || text.Contains('<') || text.Contains('>') ||
            text.Any(c => c is >= '\u3041' and <= '\u3096' or >= '\u30a1' and <= '\u30fa')) return null;
        text = text.Replace('\n',' ').Replace('\r',' ').Trim();
        // Keep the full translated offer name in the shop and its details.
        // The smaller recommendation shelf needs only the variant and pack.
        if (Kind == UiBannerKind.Product && text.Length > 15 && text.EndsWith('】'))
        {
            var tag = text.LastIndexOf('【');
            if (tag >= 8 && tag < text.Length - 2 && text[(tag-8)..tag] is "Sister礼包" or "Sister禮包")
                text = text[(tag+1)..^1].Replace("Xmas","圣诞") + "·" + text[(tag-8)..tag];
        }
        return ChineseTextConverter.Convert(text,script);
    }
}
