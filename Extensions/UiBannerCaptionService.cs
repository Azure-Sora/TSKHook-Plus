using UnityEngine;
using UnityEngine.UI;
using UObject = UnityEngine.Object;

namespace TSKHook;

// Reused list images keep their art. Prefer the response title on story, recruit
// and exchange lists. Home and quest menus use separate verified image captions.
internal static class UiBannerCaptionService
{
    private const string PanelName = "TSKHook.BannerTitle";
    private static readonly UiCaptionSkin Skin = new();
    private static readonly Dictionary<int,Slot> Slots = new();
    private static readonly List<int> Removed = new();
    private static Dictionary<string,UiBannerArtRule> art = new(StringComparer.Ordinal);
    private sealed record Check(Texture2D Texture, string Hash, Task<bool> Ready);
    private static readonly Dictionary<int,Check> Checks = new();
    private static readonly HashSet<string> Mismatches = new(StringComparer.Ordinal);
    private static bool enabled, reported;
    internal static bool HasRule(string name) => enabled && UiBannerArtRule.IsBanner(name) && art.ContainsKey(name);
    internal static IEnumerable<string> WarmNames => enabled ? art.Keys.Where(UiBannerArtRule.IsBanner) : Array.Empty<string>();
    internal static UiBannerArtRule Offer(string name) =>
        enabled && UiBannerCatalog.IsGachaFront(name) ? art.GetValueOrDefault(name) : null;

    // A game-provided list of files can arrive before the first visible row.
    // Cache the same pixel check used by the live Image, without creating UI.
    internal static bool Prepare(Sprite source)
    {
        if (!enabled || !art.TryGetValue(source.name,out var rule)) return true;
        var texture = source.texture;
        var large = rule.Placement != null;
        if (texture == null || texture.name != source.name ||
            texture.width != (large ? UiBannerArtRule.FrontWidth : UiBannerArtRule.Width) ||
            texture.height != (large ? UiBannerArtRule.FrontHeight : UiBannerArtRule.Height) || source.rect.width != texture.width ||
            source.rect.height != texture.height) return true;
        var allowance = 1;
        var check = Verify(texture,rule,ref allowance);
        if (check == null || large && !check.IsCompleted) return false;
        if (large) UiTextureReadback.Forget(texture);
        return true;
    }
    private sealed class Slot
    {
        public Image Image;
        public Sprite Source;
        public GameObject Panel;
        public Text Label;
        public UiBannerKind Kind;
        public UiBannerArtRule Art;
        public Task<bool> Verified;
        public bool Home;
        public bool Logo;
        public bool Drawn;
        public string Name;
        public (int Text, int Banners, ChineseScript Script) Revision;
    }

    internal static void Install(IEnumerable<UiBannerArtRule> rules)
    {
        art = rules.ToDictionary(r => r.Sprite,StringComparer.Ordinal);
        Mismatches.Clear();
        foreach (var slot in Slots.Values)
        {
            if (slot.Art == null) continue;
            var next = art.GetValueOrDefault(slot.Art.Sprite);
            if (next == slot.Art) continue;
            if (next?.SourceRgbaSha256 == slot.Art.SourceRgbaSha256)
            {
                if (next.Placement != slot.Art.Placement) Remove(slot);
                slot.Art = next;
                slot.Drawn = false;
            }
            else
            {
                Remove(slot);
                slot.Source = null;
                slot.Verified = null;
                slot.Art = null;
            }
        }
    }

    internal static void Observe(Image image, string name)
    {
        if (!enabled || name == null || UiBannerCatalog.Classify(name) == UiBannerKind.Unknown && !art.ContainsKey(name)) return;
        var id = image.GetInstanceID();
        if (Slots.TryGetValue(id,out var old))
        {
            if (old.Image == image) return;
            Remove(old);
        }
        else if (Slots.Count >= 48) return;
        Slots[id] = new Slot { Image = image };
    }

    private static bool IsListItem(Transform node, params string[] parents)
    {
        foreach (var expected in parents)
        {
            node = node.parent;
            if (node == null || expected != null && node.gameObject.name != expected) return false;
        }
        return true;
    }

    private static bool Select(Slot slot, Sprite source)
    {
        var name = source.name;
        var obj = slot.Image.gameObject.name;
        var rect = source.rect;
        var kind = UiBannerCatalog.Classify(name);
        var home = obj == "Banner" && rect.width == UiBannerArtRule.Width;
        var logo = UiBannerCatalog.IsGachaLogo(name);
        UiBannerArtRule rule = null;
        if (kind == UiBannerKind.Product)
        {
            // Only the padded recommendation shelf on the shop landing page
            // has space for this caption. Never cover a price or buy button.
            if (obj != "ProductImage" || rect.width != 260 || rect.height != 170 ||
                source.texture == null || source.texture.name != name ||
                !IsListItem(slot.Image.transform,"Background","ProductListProductView(Clone)","ProductRoot",
                    "ShopSuggestionProductRoot","Canvas","ShopTopView(Clone)")) return false;
        }
        else if (logo)
        {
            // A newly released pool can still use its translated list title
            // until a verified replacement wordmark becomes available.
            if (obj != "logo" || UiImageTranslationService.HasSpriteRule(name) ||
                !(rect.width == 534 && rect.height == 246 || rect.width == 600 && rect.height == 250) ||
                source.texture == null || source.texture.name != name ||
                !IsListItem(slot.Image.transform,"EventLogoView","BackUICanvas","GachaTopView(Clone)")) return false;
        }
        else if (obj == "Background_Front")
        {
            // Never infer promotion conditions from a pool number. The original
            // offer stays visible, and only this exact foreground can carry it.
            var texture = source.texture;
            if (texture == null || texture.name != name || rect.width != UiBannerArtRule.FrontWidth ||
                rect.height != UiBannerArtRule.FrontHeight || texture.width != rect.width ||
                texture.height != rect.height || !art.TryGetValue(name,out rule) || rule.Placement == null ||
                !IsListItem(slot.Image.transform,"BackgroundRoot","BackgroundCanvas","View","Gacha(Clone)")) return false;
        }
        else if (home || obj == "banner")
        {
            var texture = source.texture;
            if (texture == null || rect.width != UiBannerArtRule.Width || rect.height != UiBannerArtRule.Height ||
                texture.width != rect.width || texture.height != rect.height || texture.name != name ||
                !art.TryGetValue(name,out rule)) return false;
            if (home
                ? !IsListItem(slot.Image.transform,null,"Content","Viewport","ListView","BannerView","UICanvas","View","Home(Clone)")
                : !IsListItem(slot.Image.transform,"trigger",null,"Content","Viewport","ListView","ListRoot","ListCanvas","QuestEventListView(Clone)"))
                return false;
        }
        else
        {
            var expected = kind switch
            {
                UiBannerKind.Event => "ButtonWrapper",
                UiBannerKind.Gacha => "Banner",
                UiBannerKind.Exchange => "SpriteView",
                _ => null
            };
            var events = kind == UiBannerKind.Event;
            if (expected == null || obj != expected || rect.width != (events ? 300 : 240) ||
                rect.height != (events ? 110 : 90) || UiImageTranslationService.HasSpriteRule(name)) return false;
        }
        // On a pooled row, never display the old title while checking another texture.
        if (slot.Panel != null && (slot.Home != home || slot.Kind != kind || slot.Logo != logo ||
            slot.Art?.Placement != rule?.Placement)) Remove(slot);
        if (slot.Panel != null) slot.Panel.SetActive(false);
        slot.Source = source; slot.Name = name; slot.Kind = kind; slot.Home = home; slot.Logo = logo;
        slot.Art = rule; slot.Verified = null; slot.Drawn = false;
        return true;
    }

    private static Task<bool> Verify(Texture2D texture, UiBannerArtRule rule, ref int reads)
    {
        var id = texture.GetInstanceID();
        if (Checks.TryGetValue(id,out var cached) && cached.Texture != null && cached.Texture == texture && cached.Hash == rule.SourceRgbaSha256)
            return cached.Ready;
        if (reads == 0 || !UiTextureReadback.CanStartBackground(texture.width, texture.height)) return null;
        reads--;
        var read = UiTextureReadback.Get(texture);
        UiTextureReadback.SubmitPending();
        var result = Task.Run(async () =>
        {
            try { return rule.Matches(await read.ConfigureAwait(false)); }
            catch (Exception) { return false; }
        });
        // Retain only the result for this Unity object. A new object with a
        // recycled ID or an updated source hash must be checked again.
        if (Checks.Count >= 48) Checks.Remove(Checks.Keys.First());
        Checks[id] = new(texture,rule.SourceRgbaSha256,result);
        return result;
    }

    internal static void BeforeRender()
    {
        var requested = TSKConfig.TranslationEnabled && TSKConfig.UiTranslationEnabled &&
            TSKConfig.Settings.ImageTranslation.Value && TSKConfig.Settings.BannerTitles.Value;
        if (!requested)
        {
            if (enabled) Shutdown();
            return;
        }
        if (!enabled) { enabled = true; UiImageTranslationService.RequestDiscovery(); }
        if (Slots.Count == 0 || UiRuntimeActivity.InBattle) return;
        var revision = (UiTranslationService.RenderedRevision,UiTranslationService.BannerRevision,TSKConfig.Settings.Script.Value);
        var reads = 4;
        Removed.Clear();
        foreach (var (id,slot) in Slots)
        {
            try
            {
                var image = slot.Image;
                if (image == null || !image.enabled || !image.gameObject.activeInHierarchy)
                { Removed.Add(id); continue; }
                var source = image.overrideSprite ?? image.sprite;
                if (source == null || (slot.Source == null || slot.Source != source) && !Select(slot,source))
                { Removed.Add(id); continue; }
                if (slot.Drawn && revision == slot.Revision) continue;
                string title;
                if (slot.Art != null)
                {
                    slot.Verified ??= Verify(source.texture,slot.Art,ref reads);
                    if (slot.Verified == null || !slot.Verified.IsCompleted) continue;
                    if (slot.Art.Placement != null) UiTextureReadback.Forget(source.texture);
                    var match = slot.Verified.IsCompletedSuccessfully && slot.Verified.Result;
                    if (!match && Mismatches.Add(slot.Name))
                        Plugin.Global.Log.LogWarning("[UI Banners] Unverified illustration, keeping original: " + slot.Name);
                    title = match ? UiTranslationService.ConvertText(slot.Art.Title) : null;
                }
                else title = UiTranslationService.BannerTitle(slot.Name,slot.Kind,revision.Item3);
                if (string.IsNullOrWhiteSpace(title))
                {
                    if (slot.Panel != null) slot.Panel.SetActive(false);
                }
                else
                {
                    if (Patch.TranslateFont == null) continue;
                    if (slot.Panel == null || slot.Label == null) Create(slot);
                    // Measure in the actual font, including punctuation and digits.
                    // Use a single line so the bottom part of a logo stays visible.
                    var label = slot.Label;
                    var wide = slot.Art != null || slot.Kind == UiBannerKind.Event;
                    var product = slot.Kind == UiBannerKind.Product;
                    var placement = slot.Art?.Placement;
                    var width = placement != null ? placement == "lower" ? 490 : 382 :
                        product || slot.Logo ? 232 : wide ? 270 : 204;
                    label.fontSize = placement != null ? 20 : product ? 18 : wide || slot.Logo ? 16 : 15;
                    label.text = title;
                    if (!slot.Panel.activeSelf) slot.Panel.SetActive(true);
                    if (label.preferredWidth > width)
                    {
                        label.fontSize = Math.Max(placement != null || product ? 15 : 11,(int)(label.fontSize * width / label.preferredWidth));
                        var length = title.Length;
                        while (length > 1 && label.preferredWidth > width)
                        {
                            length--;
                            if (char.IsLowSurrogate(title[length])) length--;
                            label.text = title[..length] + "…";
                        }
                    }
                    if (placement != null) PositionOffer(slot,placement,Math.Min(label.preferredWidth,width));
                }
                slot.Revision = revision;
                slot.Drawn = true;
            }
            catch (Exception e)
            {
                Removed.Add(id);
                if (!reported) Plugin.Global.Log.LogWarning("[UI Banners] " + e.Message);
                reported = true;
            }
        }
        foreach (var id in Removed)
            if (Slots.Remove(id,out var slot)) Remove(slot);
    }

    private static void PositionOffer(Slot slot,string placement,float width)
    {
        // Local coordinates relative to the center of the 1920x1080 art.
        // Keep away from the draw row, arrows, pool switches and ticket counts.
        var (x,y) = placement switch
        {
            "left" => (-419,-233),
            "left-high" => (-419,-194),
            "middle" => (-96,-53),
            _ => (95,-102)
        };
        var panel = slot.Panel.GetComponent<RectTransform>();
        panel.anchorMin = panel.anchorMax = new Vector2(.5f,.5f);
        var radius = (float)Math.Ceiling(width/2) + 14;
        panel.offsetMin = new Vector2(x-radius,y-15);
        panel.offsetMax = new Vector2(x+radius,y+15);
    }

    private static void Create(Slot slot)
    {
        var go = new GameObject(PanelName,new Il2CppSystem.Type[] { Il2CppInterop.Runtime.Il2CppType.Of<RectTransform>() });
        slot.Panel = go;
        go.SetActive(false);
        var panel = go.GetComponent<RectTransform>();
        panel.SetParent(slot.Image.transform,false);
        // Exchange rows and the home carousel reserve their bottom edge for live expiry information.
        var top = slot.Home || slot.Kind == UiBannerKind.Exchange;
        panel.anchorMin = new Vector2(0,top ? 1 : 0); panel.anchorMax = new Vector2(1,top ? 1 : 0);
        panel.offsetMin = new Vector2(10,top ? slot.Home ? -29 : -26 : 5);
        panel.offsetMax = new Vector2(-10,top ? -6 : slot.Kind == UiBannerKind.Event ? 26 : 25);
        if (slot.Kind == UiBannerKind.Product)
        {
            panel.anchorMin = new Vector2(0,1); panel.anchorMax = new Vector2(1,1);
            panel.offsetMin = new Vector2(6,2); panel.offsetMax = new Vector2(-6,29);
        }
        else if (slot.Logo)
        {
            // Under the date, to the left of the optional ticket/stamp buttons.
            panel.anchorMin = panel.anchorMax = Vector2.zero;
            panel.offsetMin = new Vector2(16,0); panel.offsetMax = new Vector2(262,25);
        }
        var background = go.AddComponent<Image>();
        background.raycastTarget = false;
        var product = slot.Kind == UiBannerKind.Product;
        Skin.Apply(background,product ? "shelf" : slot.Art?.Placement != null ? "offer" : "caption",
            product ? new Color(.52f,.08f,.31f,.94f) : new Color(0.055f,0.085f,0.21f,0.86f));
        var text = new GameObject("Title",new Il2CppSystem.Type[] { Il2CppInterop.Runtime.Il2CppType.Of<RectTransform>() });
        var rect = text.GetComponent<RectTransform>();
        rect.SetParent(panel,false);
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(4,0); rect.offsetMax = new Vector2(-4,0);
        var label = slot.Label = text.AddComponent<Text>();
        label.font = Patch.TranslateFont;
        label.raycastTarget = false;
        label.supportRichText = false;
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        label.verticalOverflow = VerticalWrapMode.Overflow;
        label.alignment = TextAnchor.MiddleCenter;
        label.color = Color.white;
    }

    private static void Remove(Slot slot)
    {
        if (slot.Panel == null) return;
        slot.Panel.SetActive(false);
        UObject.Destroy(slot.Panel);
        slot.Panel = null;
        slot.Label = null;
    }
    internal static void Shutdown()
    {
        enabled = false;
        foreach (var slot in Slots.Values) Remove(slot);
        Slots.Clear();
        Skin.Clear();
        Checks.Clear();
        Mismatches.Clear();
    }
}
