namespace TSKHook;

// HomeData and QuestEventList provide no title to associate with these
// illustrations. Use a localized caption only on verified 300x110 assets.
public sealed record UiBannerArtRule(string Sprite, string SourceRgbaSha256, string Title)
{
    public const int Width = 300, Height = 110;
    private static readonly PixelRegion Interior = new(10,10,280,90,0);

    internal void Validate()
    {
        var end = Sprite?.LastIndexOf('_') ?? -1;
        if (end < 0 || Sprite[..end] is not ("m_event" or "m_gacha" or "m_common_event" or
            "m_common_gacha" or "m_mission" or "m_other") ||
            Sprite.Length - end - 1 is < 4 or > 8 || !Sprite[(end+1)..].All(c => c is >= '0' and <= '9') ||
            string.IsNullOrWhiteSpace(Title) || Title.Length > 36 ||
            Title.Any(c => char.IsControl(c) || c is '<' or '>' or '\u2028' or '\u2029'))
            throw new InvalidDataException("Invalid banner caption: " + Sprite);
    }

    public bool Matches(RgbaPixels pixels) => pixels is { Width: Width, Height: Height } &&
        (pixels.Region(Interior).CanonicalHash() == SourceRgbaSha256 ||
         pixels.Region(Interior,true).CanonicalHash() == SourceRgbaSha256);
}
