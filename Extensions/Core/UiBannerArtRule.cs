namespace TSKHook;

// A caption is tied to a verified illustration, independent of the current
// pool or event ID. Large layered backgrounds only admit fixed text slots.
public sealed record UiBannerArtRule(string Sprite, string SourceRgbaSha256, string Title, string Placement = null)
{
    // Offline cache auditing only. BC3 rounding can differ between decoders.
    // The renderer compares exclusively against the actual game capture.
    public string CacheRgbaSha256 { get; init; }
    public bool VariantFolder { get; init; }
    public const int Width = 300, Height = 110;
    public const int FrontWidth = 1920, FrontHeight = 1080;
    private static readonly PixelRegion Interior = new(10,10,280,90,0);
    private static readonly PixelRegion Offer = new(336,425,1184,370,0);

    public static bool IsBanner(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 32) return false;
        var end = name.LastIndexOf('_');
        return end >= 0 && name[..end] is ("m_event" or "m_gacha" or "m_common_event" or
            "m_common_gacha" or "m_mission" or "m_other") &&
            name.Length - end - 1 is >= 4 and <= 8 && name[(end+1)..].All(c => c is >= '0' and <= '9');
    }

    internal void Validate()
    {
        if (!(Placement == null ? !VariantFolder && IsBanner(Sprite) :
              UiBannerCatalog.IsGachaFront(Sprite) && Placement is "left" or "left-high" or "middle" or "lower") ||
            string.IsNullOrWhiteSpace(Title) || Title.Length > 36 ||
            Title.Any(c => char.IsControl(c) || c is '<' or '>' or '\u2028' or '\u2029'))
            throw new InvalidDataException("Invalid banner caption: " + Sprite);
    }

    public bool Matches(RgbaPixels pixels)
    {
        var region = Placement == null ? Interior : Offer;
        if (pixels == null || pixels.Width != (Placement == null ? Width : FrontWidth) ||
            pixels.Height != (Placement == null ? Height : FrontHeight)) return false;
        return pixels.Region(region).CanonicalHash() == SourceRgbaSha256 ||
               pixels.Region(region,true).CanonicalHash() == SourceRgbaSha256;
    }
}
