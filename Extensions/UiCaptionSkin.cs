using UnityEngine;
using UnityEngine.UI;
using UObject = UnityEngine.Object;

namespace TSKHook;

// Shared nine-slice UI backgrounds. Each service owns its small set of
// tiles so turning off banners never invalidates another layer's sprites.
internal sealed class UiCaptionSkin
{
    private const int Size = 64;
    private readonly Dictionary<string,Sprite> Tiles = new(StringComparer.Ordinal);
    private bool unavailable;

    internal void Apply(Image image, string style, Color fallback)
    {
        image.color = fallback;
        if (unavailable || style is not ("focus" or "tag" or "note" or "tip" or "offer" or "shelf" or "caption")) return;
        try
        {
            if (!Tiles.TryGetValue(style,out var tile) || tile == null)
            {
                var name = "TSKHook.Caption." + style;
                var texture = UiImageTranslationService.Upload(Tile(style),name);
                try
                {
                    tile = Sprite.Create(texture,new Rect(0,0,Size,Size),new Vector2(.5f,.5f),100,0,
                        SpriteMeshType.FullRect,new Vector4(30,30,30,30));
                    tile.name = name;
                    tile.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    Tiles[style] = tile;
                }
                catch { UObject.Destroy(texture); throw; }
            }
            image.type = Image.Type.Sliced;
            image.sprite = tile;
            image.color = Color.white;
        }
        catch (Exception e)
        {
            unavailable = true;
            Plugin.Global.Log.LogWarning("[UI Captions] Using solid backgrounds. " + e.Message);
        }
    }

    private static RgbaPixels Tile(string style)
    {
        // Light bubbles keep the existing tails. Darker captions use a fine
        // rim and a pair of opposing glints, clear of the central text area.
        var (top,bottom,radius) = style switch
        {
            "focus" => (0x386DE1,0x193790,14),
            "tag" => (0xE13176,0xAB144E,12),
            "tip" => (0x284992,0x142856,8),
            "offer" => (0x315EA2,0x132B62,18),
            "shelf" => (0xCB3370,0x871547,10),
            "caption" => (0x263C6F,0x101C40,9),
            _ => (0xF4FAFF,0xEAF2FF,18)
        };
        var compact = style is "offer" or "shelf" or "caption";
        var data = new byte[Size*Size*4];
        for (var y=0;y<Size;y++)
        for (var x=0;x<Size;x++)
        {
            var dx = Math.Min(x,Size-1-x) + .5f;
            var dy = Math.Min(y,Size-1-y) + .5f;
            var ex = Math.Max(0,radius-dx);
            var ey = Math.Max(0,radius-dy);
            var edge = radius - MathF.Sqrt(ex*ex+ey*ey);
            var shade = y / (Size-1f);
            var highlight = compact ? Math.Clamp(1.6f-edge,0,1)*.78f : Math.Clamp(2f-edge,0,1);
            if (style == "offer" && y >= Size-13 && edge > 2) highlight += .1f;
            if (style is "tag" or "focus")
            {
                var sx = x < Size/2 ? x : Size-1-x;
                var sy = x < Size/2 ? y : Size-1-y;
                var a = Math.Abs(sx-16);
                var b = Math.Abs(sy-15);
                var star = Math.Min(a,b)*3 + Math.Max(a,b);
                highlight = Math.Max(highlight,Math.Clamp(8f-star,0,1) * .76f);
                if (edge > 3 && edge < 5) highlight += .14f * (1-Math.Abs(edge-4));
            }
            var offset=(y*Size+x)*4;
            for (var c=0;c<3;c++)
            {
                var shift=(2-c)*8;
                var fill=((bottom >> shift)&255)*(1-shade) + ((top >> shift)&255)*shade;
                data[offset+c]=(byte)(fill+(255-fill)*highlight);
            }
            var opacity = style == "caption" ? 222 : compact ? 242 : 255;
            data[offset+3]=(byte)(Math.Clamp(edge+.5f,0,1)*opacity);
        }
        return new(Size,Size,data);
    }

    internal void Clear()
    {
        foreach (var tile in Tiles.Values)
        {
            if (tile == null) continue;
            var texture=tile.texture;
            UObject.Destroy(tile);
            if (texture != null) UObject.Destroy(texture);
        }
        Tiles.Clear();
    }
}
