namespace TSKHook;

/// <summary>Chinese labels in the page's own 1024 x 1024 coordinate space, measured from the top left.</summary>
public sealed class UiTutorialRule
{
    public string Sprite { get; set; }
    public string SourceRgbaSha256 { get; set; }
    public string Title { get; set; }
    public string Summary { get; set; }
    public int PosterTop { get; set; }
    public List<UiTutorialLabel> Labels { get; set; } = new();

    private static readonly PixelRegion Interior = new(16,232,992,560,0);

    // Tight sprite meshes can omit a few almost-transparent pixels at the very edge.
    // Check the entire interior, including the printed title and diagram, on a worker.
    public bool Matches(RgbaPixels image) => Identify(image,new[] { SourceRgbaSha256 }) != null;

    public static string Identify(RgbaPixels image, IReadOnlyCollection<string> hashes)
    {
        if (image is not { Width: 1024, Height: 1024 } || hashes.Count == 0) return null;
        var front = image.Region(Interior).CanonicalHash();
        var matches = hashes.Contains(front);
        if (matches && hashes.Count == 1) return front;
        var flipped = image.Region(Interior,true).CanonicalHash();
        if (!hashes.Contains(flipped)) return matches ? front : null;
        // If both orientations would select different captions, use neither.
        return matches && flipped != front ? null : flipped;
    }

    public bool SameAs(UiTutorialRule other) => other != null && Sprite == other.Sprite &&
        SourceRgbaSha256 == other.SourceRgbaSha256 && Title == other.Title &&
        Summary == other.Summary && PosterTop == other.PosterTop && Labels.SequenceEqual(other.Labels);

    internal void Validate()
    {
        static bool Valid(string value, int length, int lines = 1) => !string.IsNullOrWhiteSpace(value) &&
            value.Length <= length && !value.Any(c => c is '<' or '>' || char.IsControl(c) && c != '\n') &&
            value.Count(c => c == '\n') < lines && value.Split('\n').All(line => !string.IsNullOrWhiteSpace(line));
        if (Sprite is not { Length: 6 } || Sprite[3] != '_' ||
            !Sprite.Where((_,i) => i != 3).All(c => c is >= '0' and <= '9') ||
            !Valid(Title,16) || !Valid(Summary,56) || Labels == null || Labels.Count > 16 ||
            PosterTop != 0 && (PosterTop is < 570 or > 716 || Labels.Count != 0))
            throw new InvalidDataException("Invalid tutorial title or sprite: " + Sprite);
        for (var i = 0; i < Labels.Count; i++)
        {
            var item = Labels[i];
            // A label must stay inside the artwork, clear of the title bar, pager and dismiss button.
            if (item == null || item.X < 6 || item.Y < 262 || item.Width is < 25 or > 1012 ||
                item.Height is < 16 or > 360 || item.X > 1018 - item.Width || item.Y > 798 - item.Height ||
                item.Style is not ("note" or "tag" or "focus" or "tip") || !Valid(item.Text,132,7))
                throw new InvalidDataException("Invalid tutorial label: " + Sprite);
            for (var j = 0; j < i; j++)
            {
                var other = Labels[j];
                if (item.X < other.X + other.Width && other.X < item.X + item.Width &&
                    item.Y < other.Y + other.Height && other.Y < item.Y + item.Height)
                    throw new InvalidDataException("Overlapping tutorial labels: " + Sprite);
            }
        }
    }
}

public sealed record UiTutorialLabel(int X, int Y, int Width, int Height, string Text, string Style = "note");
