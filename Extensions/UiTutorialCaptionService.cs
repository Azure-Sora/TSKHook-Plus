using UnityEngine;
using UnityEngine.UI;
using UObject = UnityEngine.Object;

namespace TSKHook;

/// <summary>Noninteractive localized captions on verified, single-page help diagrams.</summary>
internal static class UiTutorialCaptionService
{
    private static readonly UiCaptionSkin Skin = new();
    private sealed class Pages
    {
        internal readonly Dictionary<string,UiTutorialRule> ByHash;
        internal readonly string[] Hashes;
        internal Pages(IEnumerable<UiTutorialRule> variants)
        {
            ByHash = variants.ToDictionary(v => v.SourceRgbaSha256,StringComparer.Ordinal);
            Hashes = ByHash.Keys.OrderBy(h => h,StringComparer.Ordinal).ToArray();
        }
    }
    private static Dictionary<string,Pages> rules = new(StringComparer.Ordinal);
    private static readonly Dictionary<int,Slot> Slots = new();
    private static readonly List<int> Removed = new();
    private static readonly HashSet<string> Reported = new(StringComparer.Ordinal);
    // The popup reuses its Image between page turns. Retain the verification,
    // never an RGBA buffer, so the previous/next arrows work without a flash.
    private sealed record Verification(Texture2D Source, string[] Hashes, Task<string> Ready);
    private static readonly Dictionary<int,Verification> Checks = new();
    private const int CheckLimit = 16;
    private static bool enabled;

    private sealed class Slot
    {
        internal Image Image;
        internal Sprite Source;
        internal Texture2D Texture;
        internal UiTutorialRule Rule;
        internal Pages Candidates;
        internal Task<string> Verified;
        internal GameObject Panel;
        internal ChineseScript Script;
    }

    internal static void Install(IEnumerable<UiTutorialRule> pages)
    {
        rules = pages.GroupBy(p => p.Sprite,StringComparer.Ordinal)
            .ToDictionary(group => group.Key,group => new Pages(group),StringComparer.Ordinal);
        Reported.Clear();
        // An unrelated PNG or a version bump should not reset the open tutorial.
        foreach (var slot in Slots.Values)
        {
            if (slot.Rule != null && rules.TryGetValue(slot.Rule.Sprite,out var matches) &&
                matches.Hashes.SequenceEqual(slot.Candidates.Hashes) &&
                slot.Rule.SameAs(matches.ByHash.GetValueOrDefault(slot.Rule.SourceRgbaSha256))) continue;
            ClearPage(slot);
        }
    }

    private static Task<string> Verify(Texture2D texture, string[] hashes)
    {
        var id = texture.GetInstanceID();
        if (Checks.TryGetValue(id,out var hit) && hit.Source != null && hit.Source == texture && hit.Hashes.SequenceEqual(hashes))
            return hit.Ready;
        if (Checks.Count >= CheckLimit)
        {
            foreach (var key in Checks.Where(p => p.Value.Source == null).Select(p => p.Key).ToArray())
                Checks.Remove(key);
            if (Checks.Count >= CheckLimit) Checks.Remove(Checks.Keys.First());
        }
        var snapshot = UiTextureReadback.Get(texture);
        var result = Task.Run(async () =>
        {
            try { return UiTutorialRule.Identify(await snapshot.ConfigureAwait(false),hashes); }
            catch (Exception) { return null; }
        });
        Checks[id] = new Verification(texture,hashes,result);
        UiTextureReadback.SubmitPending();
        return result;
    }

    internal static void Observe(Image image, string name)
    {
        if (!enabled || name is not { Length: 6 } || !rules.ContainsKey(name)) return;
        var id = image.GetInstanceID();
        if (Slots.TryGetValue(id,out var previous))
        {
            if (previous.Image == image) return;
            ClearPage(previous);
            Slots.Remove(id);
        }
        if (Slots.Count >= 4 || image.gameObject.name != "tutorialImage") return;
        var parent = image.transform.parent;
        if (parent == null || parent.gameObject.name != "Body") return;
        parent = parent.parent;
        if (parent == null || parent.gameObject.name != "Window") return;
        parent = parent.parent;
        if (parent == null || parent.gameObject.name != "PopupSubTutorialView(Clone)") return;
        Slots.Add(id,new Slot { Image = image });
    }

    internal static void BeforeRender()
    {
        var requested = rules.Count > 0 && TSKConfig.TranslationEnabled && TSKConfig.UiTranslationEnabled &&
            TSKConfig.Settings.ImageTranslation.Value && TSKConfig.Settings.TutorialLabels.Value;
        if (!requested)
        {
            if (enabled) Shutdown();
            return;
        }
        if (!enabled) { enabled = true; UiImageTranslationService.RequestDiscovery(); }
        if (Slots.Count == 0) return;
        Removed.Clear();
        foreach (var (id,slot) in Slots)
        {
            try
            {
                var image = slot.Image;
                if (image == null || !image.enabled || !image.gameObject.activeInHierarchy)
                { Removed.Add(id); continue; }
                var source = image.overrideSprite ?? image.sprite;
                var texture = source == null ? null : source.texture;
                // A page turn reuses the Image. A late GPU read for page N must
                // never display over page N+1, even when that page has no rule.
                if (source == null || texture == null || source != slot.Source || texture != slot.Texture)
                    ClearPage(slot);
                if (source == null || texture == null || UiRuntimeActivity.InBattle) continue;
                // An opening animation may not have resolved the layout yet.
                // Never stretch captions over a differently sized diagram.
                var layout = image.GetComponent<RectTransform>().rect;
                if (Math.Abs(layout.width - 1024) > 1 || Math.Abs(layout.height - 1024) > 1)
                { if (slot.Source != null) ClearPage(slot); continue; }
                if (slot.Source == null)
                {
                    slot.Source = source;
                    slot.Texture = texture;
                    var rect = source.rect;
                    if (rect.width != 1024 || rect.height != 1024 || texture.width != 1024 || texture.height != 1024 ||
                        !rules.TryGetValue(source.name, out var pages) || texture.name != source.name) continue;
                    slot.Candidates = pages;
                    slot.Verified = Verify(texture,pages.Hashes);
                }
                if (slot.Rule == null)
                {
                    if (slot.Verified == null || !slot.Verified.IsCompleted) continue;
                    var hash = slot.Verified.IsCompletedSuccessfully ? slot.Verified.Result : null;
                    slot.Verified = null;
                    if (hash == null || !slot.Candidates.ByHash.TryGetValue(hash,out slot.Rule))
                    {
                        Warn(source.name,"Image unverified, keeping original.");
                        continue;
                    }
                }
                var script = TSKConfig.Settings.Script.Value;
                if (slot.Panel != null && slot.Script == script || Patch.TranslateFont == null) continue;
                Hide(slot);
                slot.Script = script;
                Draw(slot);
            }
            catch (Exception e)
            {
                Removed.Add(id);
                Warn("panel",e.Message);
            }
        }
        foreach (var id in Removed)
            if (Slots.Remove(id,out var slot)) ClearPage(slot);
    }

    private static void Warn(string key,string detail)
    {
        if (Reported.Add(key)) Plugin.Global.Log.LogWarning("[UI Tutorials] " + key + " " + detail);
    }

    private static void Hide(Slot slot)
    {
        if (slot.Panel == null) return;
        slot.Panel.SetActive(false);
        UObject.Destroy(slot.Panel);
        slot.Panel = null;
    }

    private static void ClearPage(Slot slot)
    {
        Hide(slot);
        slot.Source = null;
        slot.Texture = null;
        slot.Verified = null;
        slot.Rule = null;
        slot.Candidates = null;
    }

    internal static void Shutdown()
    {
        enabled = false;
        foreach (var slot in Slots.Values) ClearPage(slot);
        Slots.Clear();
        Checks.Clear();
        Skin.Clear();
    }

    private static RectTransform Child(Transform parent,string name,int x,int y,int width,int height)
    {
        var go = new GameObject(name,new Il2CppSystem.Type[] { Il2CppInterop.Runtime.Il2CppType.Of<RectTransform>() });
        var rect = go.GetComponent<RectTransform>();
        rect.SetParent(parent,false);
        rect.anchorMin = rect.anchorMax = new Vector2(0,1);
        rect.offsetMin = new Vector2(x,-y-height);
        rect.offsetMax = new Vector2(x+width,-y);
        return rect;
    }

    private static void Draw(Slot slot)
    {
        var rule = slot.Rule;
        var panel = Child(slot.Image.transform,"TSKHook.Tutorial." + rule.Sprite,0,0,1024,1024);
        slot.Panel = panel.gameObject;
        if (rule.PosterTop != 0)
        {
            // These posters have a logo in place of the standard header.
            var y = rule.PosterTop;
            var split = y + (798-y)*2/5;
            Label(panel,"Heading",6,y,1012,split-y,rule.Title,21,new Color(.30f,.12f,.46f),Color.white);
            Label(panel,"Summary",6,split,1012,798-split,rule.Summary,28,new Color(.58f,.07f,.34f),Color.white);
            return;
        }
        var width = Math.Clamp(rule.Title.Length * 23 + 36,156,280);
        Label(panel,"Heading",6,226,width,36,rule.Title,22,new Color(.10f,.21f,.54f),Color.white);
        Label(panel,"Summary",6+width,226,1012-width,36,rule.Summary,20,new Color(.25f,.41f,.82f),Color.white);
        foreach (var item in rule.Labels)
        {
            var (size,background,ink) = item.Style switch {
                "tag" => (20,new Color(.77f,.07f,.33f),Color.white),
                "focus" => (Math.Clamp(item.Height / 3,25,34),new Color(.13f,.27f,.64f),new Color(1,.94f,.65f)),
                "tip" => (19,new Color(.10f,.18f,.39f),Color.white),
                _ => (21,new Color(.965f,.98f,1f),new Color(.09f,.19f,.41f))
            };
            Label(panel,item.Style,item.X,item.Y,item.Width,item.Height,item.Text,size,background,ink);
        }
    }

    private static void Label(RectTransform panel,string key,int x,int y,int w,int h,
        string message,int size,Color background,Color ink)
    {
        var box = Child(panel,key,x,y,w,h);
        var backing = box.gameObject.AddComponent<Image>();
        backing.raycastTarget = false;
        Skin.Apply(backing,key,background);
        var text = Child(box,"Caption",0,0,w,h).gameObject.AddComponent<Text>();
        text.font = Patch.TranslateFont;
        text.supportRichText = false;
        text.raycastTarget = false;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = ink;
        text.fontSize = size;
        text.text = UiTranslationService.ConvertText(message);
        // Unity's font metrics include punctuation, mixed Latin and CJK glyphs.
        // Preserve explicit line breaks while fitting the exact source callout.
        var padding = key is "focus" or "tag" ? Math.Min(44,w/9) : 8;
        for (var i = 0; i < 3; i++)
        {
            var scale = Math.Min((w - padding) / Math.Max(1f,text.preferredWidth),(h - 4) / Math.Max(1f,text.preferredHeight));
            if (scale >= 1 || text.fontSize <= 10) break;
            text.fontSize = Math.Max(10,(int)(text.fontSize * scale));
        }
        if (text.preferredWidth > w + 1 || text.preferredHeight > h + 1)
        {
            // A single unexpected font metric must not remove the whole guide.
            box.gameObject.SetActive(false);
            Warn(panel.gameObject.name + "/" + key,"Caption does not fit. Kept the original callout.");
        }
    }
}
