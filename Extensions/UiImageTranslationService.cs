using System.Collections;
using System.Diagnostics;
using Il2CppInterop.Runtime;
using Spine;
using Spine.Unity;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UObject = UnityEngine.Object;
using NVector2 = System.Numerics.Vector2;

namespace TSKHook;

// Reuse verified sprites immediately. Cold preparation stays asynchronous and budgeted.
internal static class UiImageTranslationService
{
    private static PreparedImagePackage package;
    private static Dictionary<string, UiSpriteRule> spriteRules = new(StringComparer.Ordinal);
    private static Dictionary<string, UiSpineRule> spineRules = new(StringComparer.Ordinal);
    private static readonly Dictionary<int, SpriteAsset> sprites = new();
    private static readonly Dictionary<(int, string), AtlasAsset> atlases = new();
    private static readonly Dictionary<string, Texture2D> files = new(StringComparer.Ordinal);
    private static readonly Dictionary<int, ImageBinding> images = new();
    private static readonly Dictionary<int, SpineBinding> graphics = new();
    private static readonly BoundedWorkQueue<int, Component> Work = new(4096);
    private static readonly BoundedWorkQueue<int, ImageWatch> Watching = new(4096);
    private static readonly BoundedWorkQueue<int, Image> Bound = new(4096);
    private static readonly BoundedWorkQueue<int, (Image Image, int Attempts)> AwaitingSprite = new(256);
    private static readonly BoundedWorkQueue<int, Sprite> FooterSprites = new(24);
    private static Image footerProbe;
    private static long nextFooterCheck, preloaded, menuPreloaded;
    private static readonly HashSet<string> reported = new(StringComparer.Ordinal);
    private static CancellationTokenSource lifetime = new();
    private static IEnumerator discovery;
    private static bool discover = true, enabled, mutating;
    private static bool bannerTitles;
    private static int ruleRevision;
    private static long nextDiscovery, nextCleanup;
    private static int workers;
    private static long pendingAtlasBytes;
    private static long warmBindings, preparedAssets, preparationTicks, slowestTicks;
    internal static bool HasSpriteRule(string name) => spriteRules.ContainsKey(name);
    internal static bool HasSpineRule(string name) => spineRules.ContainsKey(name);
    internal static IEnumerable<string> RecruitLogos => spriteRules.Keys.Where(UiBannerCatalog.IsGachaLogo);
    internal static IEnumerable<string> RecruitTickets => spriteRules.Keys.Where(UiBannerCatalog.IsTicketButton);
    internal static IEnumerable<string> ExchangeButtons => spriteRules.Keys.Where(name =>
        UiBannerCatalog.Classify(name) == UiBannerKind.Exchange ||
        name.Length == "btn_exchange_shop_0000".Length && name.StartsWith("btn_exchange_shop_",StringComparison.Ordinal) &&
        name[^4..].All(c => c is >= '0' and <= '9'));
    private static bool Requested => package != null && TSKConfig.TranslationEnabled && TSKConfig.UiTranslationEnabled && TSKConfig.Settings.ImageTranslation.Value;

    internal static bool Reload(string directory)
    {
        try { Install(PreparedImagePackage.Load(directory)); return true; }
        catch (Exception e) { Warn("manifest", "Package unavailable; previous images retained: " + e.Message); return false; }
    }
    internal static void Install(PreparedImagePackage candidate)
    {
        var showBanners = TSKConfig.Settings.BannerTitles.Value;
        var nextSprites = SelectSprites(candidate.Manifest,showBanners);
        var nextSpine = candidate.Manifest.Spine.ToDictionary(x => x.Asset, StringComparer.Ordinal);
        if (package != null && (bannerTitles != showBanners || !candidate.Manifest.HasSameRules(package.Manifest)))
            RemoveObsolete(nextSprites, nextSpine);
        bannerTitles = showBanners;
        ruleRevision++;
        package = candidate;
        UiTutorialCaptionService.Install(candidate.Manifest.Tutorials);
        UiBannerCaptionService.Install(candidate.Manifest.BannerCaptions);
        spriteRules = nextSprites;
        spineRules = nextSpine;
        UiMenuPreload.RefreshRules();
        FooterSprites.Clear();
        nextFooterCheck = 0;
        reported.Clear();
        RequestDiscovery();
        Plugin.Global.Log.LogInfo($"[UI Images] Loaded {candidate.Manifest.Version}: {spriteRules.Count} sprites, {spineRules.Count} Spine cards, {candidate.Manifest.Tutorials.Count} tutorial pages, {candidate.Manifest.BannerCaptions.Count} banner captions.");
    }

    // The two original exchange entries are permanent navigation. New ticket
    // banners share the optional caption switch, so one toggle restores the art.
    private static Dictionary<string, UiSpriteRule> SelectSprites(UiImageManifest manifest, bool showBanners) =>
        manifest.Sprites.Where(x => showBanners || x.Sprite is "btn_exchange_event_0001" or "btn_exchange_gacha_0005" ||
            UiBannerCatalog.Classify(x.Sprite) != UiBannerKind.Exchange).ToDictionary(x => x.Sprite, StringComparer.Ordinal);

    // An incremental pack (e.g. a new campaign) must not flash the whole UI back to
    // Japanese. Worker results are owned by their cache entry, never a component.
    private static void RemoveObsolete(Dictionary<string,UiSpriteRule> nextSprites, Dictionary<string,UiSpineRule> nextSpine)
    {
        var obsolete = spriteRules.Values.Where(r => r != nextSprites.GetValueOrDefault(r.Sprite))
            .Select(r => r.Sprite).ToHashSet(StringComparer.Ordinal);
        var oldCards = spineRules.Values.Where(r => !r.SameAs(nextSpine.GetValueOrDefault(r.Asset)))
            .Select(r => r.Asset).ToHashSet(StringComparer.Ordinal);
        if (obsolete.Count == 0 && oldCards.Count == 0) return;
        if (oldCards.Count != 0 || obsolete.Any(n => !n.StartsWith("btn_exchange_",StringComparison.Ordinal)))
            UiMenuPreload.Stop();
        var previous = mutating; mutating = true;
        try
        {
            foreach (var (key, item) in images.ToArray())
            {
                if (!obsolete.Contains(item.Rule)) continue;
                Restore(item);
                images.Remove(key);
                if (item.Image != null) Work.Enqueue(key,item.Image);
            }
            foreach (var (key, item) in graphics.ToArray())
            {
                if (!oldCards.Contains(item.Rule)) continue;
                Restore(item);
                graphics.Remove(key);
                if (item.Graphic != null) Work.Enqueue(key,item.Graphic);
            }
            foreach (var (key, asset) in sprites.ToArray())
            {
                if (!obsolete.Contains(asset.Rule)) continue;
                if (asset.Replacement != null) UObject.Destroy(asset.Replacement);
                sprites.Remove(key);
            }
            foreach (var (key, asset) in atlases.ToArray())
            {
                if (!oldCards.Contains(key.Item2)) continue;
                if (asset.Replacement != null) UObject.Destroy(asset.Replacement);
                atlases.Remove(key);
            }
            var keep = spriteRules.Values.Where(r => !obsolete.Contains(r.Sprite)).Select(r => r.File)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var (file, texture) in files.ToArray())
            {
                if (keep.Contains(file)) continue;
                if (texture != null) UObject.Destroy(texture);
                files.Remove(file);
            }
        }
        finally { mutating = previous; }
    }
    internal static void Notify(Component component, bool onEnable = true)
    {
        if (mutating || !Requested || component == null) return;
        var id = component.GetInstanceID();
        var image = component.TryCast<Image>();
        if (image != null)
        {
            if (!Watching.Enqueue(id,new ImageWatch(image))) discover = true;
            try
            {
                var source = image.overrideSprite ?? image.sprite;
                var name = source == null ? null : source.name;
                if (onEnable && name == "game_start" && image.gameObject.name == "StartImage")
                    UiMenuPreload.TitleShown();
                UiBannerCaptionService.Observe(image,name);
                UiTutorialCaptionService.Observe(image,name);
                if (!images.ContainsKey(id) && (name == null || !spriteRules.ContainsKey(name)))
                {
                    // Some prefabs start with a non-empty placeholder, then set
                    // the actual button after activation. Reserve half of the
                    // queue for asynchronous assignments and give a placeholder
                    // just one check before the regular watcher takes over.
                    if (onEnable && !UiRuntimeActivity.InBattle && (source == null || AwaitingSprite.Count < 128))
                        AwaitingSprite.Enqueue(id,(image,source == null ? 3 : 1));
                    return;
                }
                if (TryBindCached(image)) return;
                if (onEnable && !UiRuntimeActivity.InBattle && source != null &&
                    !sprites.ContainsKey(source.GetInstanceID()) && name != null &&
                    spriteRules.TryGetValue(name,out var rule) &&
                    Mathf.RoundToInt(source.rect.width) == rule.Width && Mathf.RoundToInt(source.rect.height) == rule.Height)
                    UiTextureReadback.Prime(source.texture);
            }
            catch (Exception e) { Warn("enable",e.Message); }
        }
        else if (onEnable && !UiRuntimeActivity.InBattle)
        {
            // Menu buttons are often initialized together. Do not make the
            // last card wait for every earlier mesh inspection to finish.
            try
            {
                var card = component.TryCast<SkeletonGraphic>();
                var asset = card == null ? null : card.SkeletonDataAsset;
                if (asset != null && spineRules.TryGetValue(asset.name,out var rule))
                {
                    var texture = card.baseTexture;
                    if (texture != null && texture.name == rule.Texture && !atlases.ContainsKey((texture.GetInstanceID(),rule.Asset)))
                        UiTextureReadback.Prime(texture);
                }
            }
            catch (Exception) { /* A partially initialized card is retried in Process. */ }
        }
        if (!Work.Enqueue(id,component)) discover = true;
    }

    // OnEnable may run before the next Update. Never read back, create or upload assets here.
    private static bool TryBindCached(Image image)
    {
        var key = image.GetInstanceID();
        var previous = mutating;
        mutating = true;
        try
        {
            if (images.TryGetValue(key,out var binding))
            {
                if (image == binding.Image && image.sprite == binding.Base && image.overrideSprite == binding.Replacement) return true;
                if (image.overrideSprite == binding.Replacement) image.overrideSprite = null;
                images.Remove(key);
            }
            var source = image.overrideSprite ?? image.sprite;
            if (source == null || !sprites.TryGetValue(source.GetInstanceID(),out var asset) ||
                asset.Source == null || asset.Source != source || asset.Rule != source.name || asset.Replacement == null) return false;
            return Process(image);
        }
        finally { mutating = previous; }
    }

    // Selected tabs and pooled rows often change after Update without another OnEnable.
    // Drop stale overrides before the canvas draws, even when the next sprite is untranslated.
    internal static void BeforeRender()
    {
        if (mutating || !enabled || !Requested || UiRuntimeActivity.InBattle) return;
        var count = Math.Min(32,Bound.Count);
        for (var i = 0; i < count && Bound.TryDequeue(out var image); i++)
        {
            if (image == null) continue;
            var id = image.GetInstanceID();
            if (!images.TryGetValue(id,out var binding) || binding.Image != image) continue;
            try
            {
                if (image.sprite != binding.Base || image.overrideSprite != binding.Replacement)
                {
                    if (!TryBindCached(image) && !Work.Enqueue(id,image)) discover = true;
                }
                else Bound.Enqueue(id,image);
            }
            catch (Exception e) { Warn("late",e.Message); }
        }
        // Addressable thumbnails are often assigned between OnEnable and the
        // first draw. Check the short-lived empty slots ahead of the slow watcher.
        if (AwaitingSprite.Count != 0) CheckNewImages();
        // Some menus activate after Update. Finish ready jobs and warm Spine
        // bindings before this draw, without submitting a second synchronous read.
        if (Work.Count == 0) return;
        try
        {
            RunPending(Stopwatch.GetTimestamp() + Stopwatch.Frequency/4000, 16);
            UiTextureReadback.SubmitPending();
        }
        catch (Exception e) { Warn("late-work",e.Message); }
    }

    private static void CheckNewImages()
    {
        var deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency/8000;
        var count = Math.Min(32,AwaitingSprite.Count);
        for (var i = 0; i < count && Stopwatch.GetTimestamp() < deadline; i++)
        {
            if (!AwaitingSprite.TryDequeue(out var entry)) break;
            try
            {
                var image = entry.Image;
                if (image == null || !image.enabled || !image.gameObject.activeInHierarchy) continue;
                var id = image.GetInstanceID();
                if (images.ContainsKey(id)) continue;
                var source = image.overrideSprite ?? image.sprite;
                if (source == null)
                {
                    if (entry.Attempts > 1) AwaitingSprite.Enqueue(id,(image,entry.Attempts-1));
                    continue;
                }
                var name = source.name;
                UiBannerCaptionService.Observe(image,name);
                UiTutorialCaptionService.Observe(image,name);
                if (name != null && spriteRules.ContainsKey(name) && !TryBindCached(image) && !Work.Enqueue(id,image))
                    discover = true;
            }
            catch (Exception e) { Warn("first-sprite",e.Message); }
        }
    }
    internal static void RequestDiscovery() => discover = true;

    internal static void Update()
    {
        try
        {
            var requested = Requested;
            if (!requested)
            {
                if (enabled || images.Count != 0 || graphics.Count != 0 || Work.Count != 0 || Watching.Count != 0 || AwaitingSprite.Count != 0)
                { Restore(); CancelWork(); }
                enabled = false;
                UiTextureReadback.Update(false);
                return;
            }
            if (!enabled) { enabled = true; RequestDiscovery(); }
            if (bannerTitles != TSKConfig.Settings.BannerTitles.Value && !UiRuntimeActivity.InBattle)
            {
                var show = TSKConfig.Settings.BannerTitles.Value;
                var next = SelectSprites(package.Manifest,show);
                RemoveObsolete(next,spineRules);
                spriteRules = next;
                bannerTitles = show;
                ruleRevision++;
                RequestDiscovery();
            }
            var deadline = Stopwatch.GetTimestamp() + (long)(Stopwatch.Frequency*.0008);
            RunPending(deadline,64);
            var battle = UiRuntimeActivity.InBattle;
            if (battle || !TSKConfig.Settings.PreloadMenus.Value)
            {
                if (FooterSprites.Count != 0) FooterSprites.Clear();
                nextFooterCheck = 0;
                UiMenuPreload.Stop();
            }
            else
            {
                if (Stopwatch.GetTimestamp() < deadline) PreloadFooter(deadline);
                var tick = Stopwatch.GetTimestamp();
                UiMenuPreload.Update(footerProbe != null && footerProbe.gameObject.activeInHierarchy,
                    tick < deadline && Work.Count == 0 && FooterSprites.Count == 0 && Volatile.Read(ref workers) < 2, tick);
            }
            // Work can enqueue the first atlas this frame. Submit it before yielding.
            UiTextureReadback.Update(!battle);
            if (battle) return;
            PollImages(deadline);
            var now = Stopwatch.GetTimestamp();
            if (now >= nextCleanup)
            {
                mutating = true;
                try { Cleanup(now); } finally { mutating = false; }
                nextCleanup = now + 10*Stopwatch.Frequency;
            }
            if (discovery == null && (discover || now >= nextDiscovery))
            {
                discovery = Discover(); discover = false;
                nextDiscovery = now + 30*Stopwatch.Frequency;
            }
            if (discovery != null && Stopwatch.GetTimestamp() < deadline)
            {
                for (var i = 0; i < 32 && Stopwatch.GetTimestamp() < deadline; i++)
                    if (!discovery.MoveNext()) { (discovery as IDisposable)?.Dispose(); discovery = null; break; }
            }
        }
        catch (Exception e) { Warn("queue",e.ToString()); (discovery as IDisposable)?.Dispose(); discovery = null; }
        finally { mutating = false; }
    }

    private static void RunPending(long deadline,int limit)
    {
        // Snapshot only the count. Never spin on one pending worker within a pass.
        var count = Math.Min(limit,Work.Count);
        var previous = mutating; mutating = true;
        try
        {
            for (var i = 0; i < count && Stopwatch.GetTimestamp() < deadline; i++)
            {
                if (!Work.TryDequeue(out var component)) break;
                if (component == null) continue;
                try
                {
                    var image = component.TryCast<Image>();
                    var complete = image != null ? Process(image) : Process(component.TryCast<SkeletonGraphic>());
                    if (!complete) Work.Enqueue(component.GetInstanceID(),component);
                }
                catch (Exception e) { Warn("object:" + component.GetInstanceID(),e.Message); }
            }
        }
        finally { mutating = previous; }
    }

    private static void PollImages(long frameDeadline)
    {
        // Only already discovered components, never a global search. Inactive objects re-register on OnEnable.
        var now = Stopwatch.GetTimestamp();
        var deadline = Math.Min(frameDeadline,now+Stopwatch.Frequency/5000);
        var count = Math.Min(32,Watching.Count);
        for (var i = 0; i < count && Stopwatch.GetTimestamp() < deadline; i++)
        {
            if (!Watching.TryDequeue(out var watch)) break;
            var image = watch.Image;
            if (image == null || !image.enabled || !image.gameObject.activeInHierarchy) continue;
            if (now >= watch.NextCheck || watch.Revision != ruleRevision)
            {
                var source = image.sprite;
                var overlay = image.overrideSprite;
                if (!watch.Initialized || watch.Revision != ruleRevision || source != watch.Source || overlay != watch.Overlay)
                {
                    var id = image.GetInstanceID();
                    var effective = overlay ?? source;
                    var name = effective == null ? null : effective.name;
                    UiBannerCaptionService.Observe(image,name);
                    UiTutorialCaptionService.Observe(image,name);
                    if ((images.ContainsKey(id) || name != null && spriteRules.ContainsKey(name)) &&
                        !TryBindCached(image) && !Work.Enqueue(id,image)) discover = true;
                    watch.Source = source; watch.Overlay = overlay; watch.Initialized = true; watch.Revision = ruleRevision;
                }
                watch.NextCheck = now+Stopwatch.Frequency/10;
            }
            Watching.Enqueue(image.GetInstanceID(),watch);
        }
    }

    // Incremental scene traversal replaces even the fallback global scan. Paused throughout battle.
    private static IEnumerator Discover()
    {
        var stack = new Stack<(Transform Node, int Child)>();
        for (var sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
        {
            var scene = SceneManager.GetSceneAt(sceneIndex);
            if (!scene.IsValid() || !scene.isLoaded) continue;
            // The parameterless overload in this game's interop DLL is an unstripping placeholder that throws.
            var roots = new Il2CppSystem.Collections.Generic.List<GameObject>();
            scene.GetRootGameObjects(roots);
            for (var rootIndex = 0; rootIndex < roots.Count; rootIndex++)
            {
                var root = roots[rootIndex];
                if (root == null) continue;
                stack.Push((root.transform,-1));
                while (stack.Count != 0)
                {
                    var (node,child) = stack.Pop();
                    if (node == null) continue;
                    if (child == -1)
                    {
                        if (!node.gameObject.activeInHierarchy) continue;
                        var image = node.GetComponent(Il2CppType.Of<Image>())?.TryCast<Image>(); if (image != null) Notify(image,false);
                        var graphic = node.GetComponent(Il2CppType.Of<SkeletonGraphic>())?.TryCast<SkeletonGraphic>(); if (graphic != null) Notify(graphic,false);
                        child = 0;
                        yield return null;
                    }
                    if (node != null && child < node.childCount)
                    { stack.Push((node,child+1)); stack.Push((node.GetChild(child),-1)); }
                }
                yield return null;
            }
        }
    }

    private static bool Process(Image image)
    {
        var key = image.GetInstanceID();
        if (images.TryGetValue(key,out var binding))
        {
            if (image == binding.Image && image.sprite == binding.Base && image.overrideSprite == binding.Replacement) return true;
            if (image.overrideSprite == binding.Replacement) image.overrideSprite = null;
            images.Remove(key);
        }
        if (!image.enabled || !image.gameObject.activeInHierarchy || !image.gameObject.scene.IsValid()) return true;
        var source = image.overrideSprite ?? image.sprite;
        if (source == null || source.texture == null || !spriteRules.TryGetValue(source.name,out var rule)) return true;
        if (IsFooter(rule.Sprite) && (footerProbe == null || !footerProbe.gameObject.activeInHierarchy))
        {
            footerProbe = image;
            nextFooterCheck = 0;
        }
        if (!PrepareSprite(source, rule, false, out var replacement)) return false;
        if (replacement == null) return true;
        images[key] = new(rule.Sprite,image,image.sprite,source == image.sprite ? null : source,replacement);
        image.overrideSprite = replacement;
        // The 80x59 footer icon also uses "icon_gacha". Only the verified
        // 76x72 in-panel button is evidence that a recruit panel is open.
        if (TSKConfig.Settings.PreloadMenus.Value && !UiRuntimeActivity.InBattle)
        {
            if (rule.Sprite == "icon_gacha" && rule.Width == 76 && rule.Height == 72)
                UiMenuPreload.RecruitShown(image);
            else if (IsFooter(rule.Sprite) || rule.Sprite == "btn_quest_plate_upper limit")
                UiMenuPreload.MenuShown(rule.Sprite);
        }
        Bound.Enqueue(key,image);
        return true;
    }

    private static bool IsFooter(string sprite) => sprite is "btn_home" or "btn_home_on" or
        "btn_quest" or "btn_quest_on" or "btn_enhance" or "btn_enhance_on" or
        "btn_story" or "btn_story_on" or "btn_shop" or "btn_shop_on" or "btn_gacha" or "btn_gacha_on";

    // The game already owns both states of these buttons. Prepare the hidden
    // alternatives on idle frames without selecting tabs or scanning all sprites.
    private static void QueueFooterStates(Image probe)
    {
        var parent = probe.gameObject.transform.parent;
        if (parent == null) return;
        QueueFooterStates(parent.GetComponent(Il2CppType.Of<FooterView>())?.TryCast<FooterView>());
    }

    internal static void QueueFooterStates(FooterView footer)
    {
        if (footer == null) return;
        var on = footer.btnOnSrcs;
        var off = footer.btnOffSrcs;
        if (on == null || off == null || on.Length == 0 || off.Length == 0)
        {
            nextFooterCheck = Stopwatch.GetTimestamp() + Stopwatch.Frequency;
            return;
        }
        void Offer(Sprite source)
        {
            if (source != null && IsFooter(source.name)) FooterSprites.Enqueue(source.GetInstanceID(), source);
        }
        for (var i = 0; i < Math.Min(12, on.Length); ++i) Offer(on[i]);
        for (var i = 0; i < Math.Min(12, off.Length); ++i) Offer(off[i]);
    }

    private static void PreloadFooter(long deadline)
    {
        var now = Stopwatch.GetTimestamp();
        if (now >= nextFooterCheck && footerProbe != null && footerProbe.gameObject.activeInHierarchy)
        {
            nextFooterCheck = now + 60 * Stopwatch.Frequency;
            // This optional view may change between game versions. Ordinary
            // per-image matching remains independent of its layout.
            try { QueueFooterStates(footerProbe); }
            catch (Exception e) { Warn("footer",e.Message); }
        }
        var count = Math.Min(3, FooterSprites.Count);
        for (var i = 0; i < count && Volatile.Read(ref workers) < 2 && Stopwatch.GetTimestamp() < deadline; i++)
        {
            if (!FooterSprites.TryDequeue(out var source)) break;
            try
            {
                if (source == null || source.texture == null || !spriteRules.TryGetValue(source.name,out var rule)) continue;
                if (!PrepareSprite(source,rule,true,out _)) FooterSprites.Enqueue(source.GetInstanceID(),source);
            }
            catch (Exception e) { Warn("preload",e.Message); }
        }
    }

    internal static bool PrepareMenuButton(Sprite source)
    {
        if (source.texture == null || !spriteRules.TryGetValue(source.name,out var rule)) return true;
        if (!sprites.ContainsKey(source.GetInstanceID()) && !UiTextureReadback.CanStartBackground(source.texture.width,source.texture.height))
            return false;
        return PrepareSprite(source,rule,true,out _);
    }

    private static bool PrepareSprite(Sprite source, UiSpriteRule rule, bool preload, out Sprite replacement)
    {
        replacement = null;
        if (Mathf.RoundToInt(source.rect.width) != rule.Width || Mathf.RoundToInt(source.rect.height) != rule.Height) return true;
        var id = source.GetInstanceID();
        if (!sprites.TryGetValue(id,out var asset) || asset.Source == null || asset.Source != source || asset.Rule != rule.Sprite)
        {
            // Several small icons share a single atlas task. Don't serialize an entire
            // footer two icons at a time while waiting for the same readback.
            var limit = rule.Width * rule.Height <= 256 * 128 ? 8 : 2;
            if (UiRuntimeActivity.InBattle || Volatile.Read(ref workers) >= limit) return false;
            var pixels = UiTextureReadback.Get(source.texture);
            var vertices = source.vertices.Select(x => new NVector2(x.x,x.y)).ToArray();
            var uv = source.uv.Select(x => new NVector2(x.x,x.y)).ToArray();
            var triangles = source.triangles.ToArray();
            var pivot = new NVector2(source.pivot.x,source.pivot.y); var scale = source.pixelsPerUnit;
            var token = lifetime.Token;
            Interlocked.Increment(ref workers);
            var ready = Task.Run(async () =>
            {
                try
                {
                    var atlas = await pixels.ConfigureAwait(false); token.ThrowIfCancellationRequested();
                    var actual = atlas.Sprite(rule.Width,rule.Height,vertices,uv,triangles,scale,pivot).CanonicalHash();
                    token.ThrowIfCancellationRequested();
                    if (actual != rule.SourceRgbaSha256 && atlas.Sprite(rule.Width,rule.Height,vertices,uv,triangles,scale,pivot,true).CanonicalHash() != rule.SourceRgbaSha256)
                        throw new InvalidDataException("Source sprite pixels changed; kept original artwork.");
                    return true;
                }
                finally { Interlocked.Decrement(ref workers); }
            });
            if (asset?.Replacement != null) Retire(asset.Replacement);
            sprites[id] = asset = new SpriteAsset(rule.Sprite,source,ready);
        }
        asset.LastUse = Stopwatch.GetTimestamp();
        if (preload && !IsFooter(rule.Sprite)) asset.Menu = true;
        if (asset.Rejected) return true;
        if (asset.Replacement == null)
        {
            if (!asset.Ready.IsCompleted || UiRuntimeActivity.InBattle) return false;
            if (asset.Ready.IsCanceled || asset.Ready.IsFaulted)
            { asset.Rejected = true; Warn(rule.Sprite,asset.Ready.Exception?.GetBaseException().Message ?? "Image preparation canceled."); return true; }
            var texture = GetFile(rule.File);
            texture.filterMode = source.texture.filterMode;
            var pivot = new Vector2(source.pivot.x/rule.Width,source.pivot.y/rule.Height);
            asset.Replacement = Sprite.Create(texture,new Rect(0,0,rule.Width,rule.Height),pivot,source.pixelsPerUnit,0,SpriteMeshType.FullRect,source.border);
            asset.Replacement.name = "TSKHook.zh." + source.name;
            asset.Replacement.hideFlags = HideFlags.DontUnloadUnusedAsset;
            if (source.texture.width == rule.Width && source.texture.height == rule.Height && source.texture.name == rule.Sprite)
                UiTextureReadback.Forget(source.texture);
            RecordPreparation(asset.Started);
            if (preload) { if (asset.Menu) menuPreloaded++; else preloaded++; }
        }
        else if (!preload) warmBindings++;
        replacement = asset.Replacement;
        return true;
    }

    private static bool Process(SkeletonGraphic graphic)
    {
        if (graphic == null) return true;
        var key = graphic.GetInstanceID();
        if (graphics.TryGetValue(key,out var binding))
        {
            if (graphic == binding.Graphic && graphic.SkeletonDataAsset == binding.Asset && Owns(binding)) return true;
            Restore(binding); graphics.Remove(key);
        }
        if (!graphic.enabled || !graphic.gameObject.activeInHierarchy || !graphic.gameObject.scene.IsValid() ||
            graphic.SkeletonDataAsset == null || !spineRules.TryGetValue(graphic.SkeletonDataAsset.name,out var rule)) return true;
        foreach (var atlasBase in graphic.SkeletonDataAsset.atlasAssets)
        {
            var atlas = atlasBase == null ? null : atlasBase.TryCast<SpineAtlasAsset>();
            if (atlas == null) continue;
            foreach (var material in atlas.materials)
            {
                var source = material?.mainTexture;
                if (source == null || source.name != rule.Texture) continue;
                var multiple = graphic.allowMultipleCanvasRenderers;
                if (!multiple && graphic.baseTexture != source) continue;
                var hadMapping = graphic.CustomTextureOverride.TryGetValue(source,out var mapping);
                if (multiple && hadMapping && mapping == null) { graphic.CustomTextureOverride.Remove(source); hadMapping = false; }
                if (multiple && hadMapping || !multiple && graphic.OverrideTexture != null) continue;
                // Also check the live material for a precomputed atlas. Different
                // instances may use different alpha modes on the same texture.
                var shader = graphic.material;
                if (shader == null || !shader.HasProperty("_StraightAlphaInput") || shader.GetFloat("_StraightAlphaInput") < .5f)
                { Warn(rule.Asset,"Unsupported Spine alpha mode."); return true; }
                if (!PrepareAtlas(atlas,source,rule,false,out var replacement)) return false;
                if (replacement == null) return true;
                graphics[key] = new(rule.Asset,graphic,graphic.SkeletonDataAsset,source,replacement,multiple);
                if (multiple) graphic.CustomTextureOverride[source] = replacement;
                else graphic.OverrideTexture = replacement;
                graphic.UpdateMesh(true);
                return true;
            }
        }
        return true;
    }

    internal static bool PrepareMenuCard(SkeletonDataAsset data)
    {
        if (!spineRules.TryGetValue(data.name,out var rule)) return true;
        foreach (var item in data.atlasAssets)
        {
            var atlas = item == null ? null : item.TryCast<SpineAtlasAsset>();
            if (atlas == null) continue;
            foreach (var material in atlas.materials)
            {
                var source = material?.mainTexture;
                if (source != null && source.name == rule.Texture)
                    return PrepareAtlas(atlas,source,rule,true,out _);
            }
        }
        return true;
    }

    private static bool PrepareAtlas(SpineAtlasAsset atlas,Texture source,UiSpineRule rule,bool preload,out Texture2D replacement)
    {
        replacement = null;
        var id = (source.GetInstanceID(),rule.Asset);
        if (!atlases.TryGetValue(id,out var asset) || asset.Source == null || asset.Source != source || !asset.Rejected && asset.Replacement == null && asset.Ready == null)
        {
            var bytes = (long)source.width * source.height * 4;
            var queued = Interlocked.Read(ref pendingAtlasBytes);
            if (preload && !UiTextureReadback.CanStartBackground(source.width,source.height)) return false;
            if (UiRuntimeActivity.InBattle || Volatile.Read(ref workers) >= 6 ||
                queued > 0 && queued + bytes > 20L * 1024 * 1024) return false;
            var regions = new List<(PixelRegion Geometry, UiSpineRegionRule Rule)>();
            foreach (var item in rule.Regions)
            {
                var r = atlas.GetAtlas().FindRegion(item.Name);
                if (r == null || r.page?.rendererObject?.TryCast<Material>()?.mainTexture != source ||
                    r.width != item.Width || r.height != item.Height || r.degrees != item.Degrees ||
                    r.originalWidth != item.OriginalWidth || r.originalHeight != item.OriginalHeight ||
                    Math.Abs(r.offsetX-item.OffsetX) > .01f || Math.Abs(r.offsetY-item.OffsetY) > .01f ||
                    r.x < 0 || r.y < 0 || r.x+(r.degrees == 90 ? r.height : r.width) > source.width ||
                    r.y+(r.degrees == 90 ? r.width : r.height) > source.height)
                { Warn(rule.Asset,"Source title geometry changed; kept original artwork."); return true; }
                regions.Add((new(r.x,r.y,r.width,r.height,r.degrees),item));
            }
            var pixels = UiTextureReadback.Get(source);
            var prepared = package; var token = lifetime.Token;
            Interlocked.Increment(ref workers);
            Interlocked.Add(ref pendingAtlasBytes, bytes);
            var ready = Task.Run(async () =>
            {
                try
                {
                    var original = await pixels.ConfigureAwait(false); token.ThrowIfCancellationRequested();
                    // GPU backends can expose opposite row origins. Accept an orientation only after every region's hash verifies.
                    var first = regions[0];
                    var flip = original.Region(first.Geometry).CanonicalHash() != first.Rule.SourceRgbaSha256;
                    for (var i = flip ? 0 : 1; i < regions.Count; i++)
                    {
                        var item = regions[i];
                        if (original.Region(item.Geometry,flip).CanonicalHash() != item.Rule.SourceRgbaSha256)
                            throw new InvalidDataException("Source title pixels changed; kept original artwork: " + item.Rule.Name);
                    }
                    var result = original.Copy(flip);
                    foreach (var item in regions) { token.ThrowIfCancellationRequested(); result.Patch(item.Geometry,prepared.Pixels[item.Rule.File]); }
                    return result;
                }
                finally
                {
                    Interlocked.Add(ref pendingAtlasBytes, -bytes);
                    Interlocked.Decrement(ref workers);
                }
            });
            if (asset?.Replacement != null) Retire(asset.Replacement);
            atlases[id] = asset = new AtlasAsset(source,ready);
        }
        if (preload) asset.Menu = true;
        asset.LastUse = Stopwatch.GetTimestamp();
        if (asset.Rejected) return true;
        if (asset.Replacement == null)
        {
            if (!asset.Ready.IsCompleted || UiRuntimeActivity.InBattle) return false;
            if (asset.Ready.IsCanceled || asset.Ready.IsFaulted)
            { asset.Rejected = true; Warn(rule.Asset,asset.Ready.Exception?.GetBaseException().Message ?? "Atlas preparation canceled."); return true; }
            asset.Replacement = Upload(asset.Ready.Result,"TSKHook.zh."+source.name);
            asset.Bytes = asset.Ready.Result.Bytes.LongLength;
            asset.Replacement.filterMode = source.filterMode; asset.Replacement.wrapMode = source.wrapMode;
            asset.Ready = null;
            UiTextureReadback.Forget(source);
            RecordPreparation(asset.Started);
            if (preload) menuPreloaded++;
        }
        else if (!preload) warmBindings++;
        replacement = asset.Replacement;
        return true;
    }

    private static Texture2D GetFile(string file)
    {
        if (!files.TryGetValue(file,out var texture) || texture == null)
            files[file] = texture = Upload(package.Pixels[file],"TSKHook.zh."+Path.GetFileNameWithoutExtension(file));
        return texture;
    }
    internal static unsafe Texture2D Upload(RgbaPixels pixels,string name)
    {
        var texture = new Texture2D(pixels.Width,pixels.Height,TextureFormat.RGBA32,false,false);
        try
        {
            fixed (byte* pointer = pixels.Bytes) texture.LoadRawTextureData((IntPtr)pointer,pixels.Bytes.Length);
            texture.Apply(false,true);
            texture.name = name; texture.wrapMode = TextureWrapMode.Clamp;
            texture.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return texture;
        }
        catch { UObject.Destroy(texture); throw; }
    }
    // Unity can reuse a released source ID before the next cleanup pass.
    // Detach only bindings we still own before replacing its cache entry.
    private static void Retire(Sprite old)
    {
        foreach (var (id,item) in images.Where(p => p.Value.Replacement == old).ToArray())
        {
            Restore(item); images.Remove(id);
            if (item.Image != null) Work.Enqueue(id,item.Image);
        }
        UObject.Destroy(old);
    }
    private static void Retire(Texture2D old)
    {
        foreach (var (id,item) in graphics.Where(p => p.Value.Replacement == old).ToArray())
        {
            Restore(item); graphics.Remove(id);
            if (item.Graphic != null) Work.Enqueue(id,item.Graphic);
        }
        UObject.Destroy(old);
    }
    private static bool Owns(SpineBinding item) => item.Graphic != null &&
        (item.Multiple ? item.Source != null && item.Graphic.CustomTextureOverride.TryGetValue(item.Source,out var mapped) && mapped == item.Replacement : item.Graphic.OverrideTexture == item.Replacement);
    private static void Restore(SpineBinding item)
    {
        if (!Owns(item)) return;
        if (item.Multiple) item.Graphic.CustomTextureOverride.Remove(item.Source);
        else item.Graphic.OverrideTexture = null;
        item.Graphic.UpdateMesh(true);
    }
    private static void Restore(ImageBinding item)
    {
        if (item.Image != null && item.Image.overrideSprite == item.Replacement)
            item.Image.overrideSprite = item.Image.sprite == item.Base ? item.OriginalOverride : null;
    }
    private static void Restore()
    {
        var previous = mutating; mutating = true;
        try
        {
            foreach (var item in images.Values) Restore(item);
            images.Clear();
            foreach (var item in graphics.Values) Restore(item);
            graphics.Clear();
        }
        finally { mutating = previous; }
    }
    // Start idle time when a screen is left, not when it was first shown.
    // Keep only recently used detached Spine textures, in recency order.
    internal static void Cleanup(long now,long maxIdleBytes = 64L * 1024 * 1024)
    {
        var cutoff = now-120*Stopwatch.Frequency;
        var recent = new HashSet<int>();
        foreach (var pair in images.ToArray())
        {
            var item = pair.Value;
            if (item.Replacement != null) recent.Add(item.Replacement.GetInstanceID());
            if (item.Image == null) { images.Remove(pair.Key); continue; }
            if (!item.Image.enabled || !item.Image.gameObject.activeInHierarchy)
            {
                Restore(item);
                images.Remove(pair.Key);
            }
        }
        foreach (var pair in graphics.ToArray())
        {
            if (pair.Value.Replacement != null) recent.Add(pair.Value.Replacement.GetInstanceID());
            if (pair.Value.Graphic == null || !pair.Value.Graphic.enabled || !pair.Value.Graphic.gameObject.activeInHierarchy)
            { Restore(pair.Value); graphics.Remove(pair.Key); }
        }
        foreach (var pair in sprites.ToArray())
        {
            var asset = pair.Value;
            if (asset.Replacement != null && (recent.Contains(asset.Replacement.GetInstanceID()) || asset.Menu && UiMenuPreload.Holding)) asset.LastUse = now;
            if ((asset.Source == null || asset.LastUse < cutoff) && !images.Values.Any(x => x.Replacement == asset.Replacement))
            { if (asset.Replacement != null) UObject.Destroy(asset.Replacement); sprites.Remove(pair.Key); }
        }
        foreach (var asset in atlases.Values)
            if (asset.Replacement != null && (recent.Contains(asset.Replacement.GetInstanceID()) || asset.Menu && UiMenuPreload.Holding)) asset.LastUse = now;
        foreach (var pair in atlases.OrderByDescending(item => item.Value.LastUse).ToArray())
        {
            var asset = pair.Value;
            if (asset.Replacement != null && graphics.Values.Any(x => x.Replacement == asset.Replacement)) continue;
            if (asset.Source != null && asset.LastUse >= cutoff && asset.Bytes <= maxIdleBytes)
            { maxIdleBytes -= asset.Bytes; continue; }
            if (asset.Replacement != null) UObject.Destroy(asset.Replacement);
            atlases.Remove(pair.Key);
        }
    }
    private static void CancelWork()
    {
        lifetime.Cancel(); lifetime.Dispose(); lifetime = new();
        Work.Clear(); Watching.Clear(); Bound.Clear(); AwaitingSprite.Clear();
        FooterSprites.Clear(); footerProbe = null; nextFooterCheck = 0;
        UiMenuPreload.Stop();
        (discovery as IDisposable)?.Dispose(); discovery = null;
        UiTextureReadback.Clear();
        foreach (var key in sprites.Where(x => x.Value.Replacement == null).Select(x => x.Key).ToArray()) sprites.Remove(key);
        foreach (var key in atlases.Where(x => x.Value.Replacement == null).Select(x => x.Key).ToArray()) atlases.Remove(key);
    }
    internal static void Shutdown()
    {
        if (preparedAssets > 0)
            Plugin.Global.Log.LogInfo($"[UI Images] Prepared {preparedAssets} assets (mean {preparationTicks * 1000d / Stopwatch.Frequency / preparedAssets:F1} ms, max {slowestTicks * 1000d / Stopwatch.Frequency:F1} ms), preloaded {preloaded} footer sprites and {menuPreloaded} menu images, reused {warmBindings} bindings.");
        warmBindings = preparedAssets = preparationTicks = slowestTicks = preloaded = menuPreloaded = 0;
        Restore(); CancelWork(); enabled = false;
        foreach (var item in sprites.Values) if (item.Replacement != null) UObject.Destroy(item.Replacement);
        foreach (var item in atlases.Values) if (item.Replacement != null) UObject.Destroy(item.Replacement);
        foreach (var texture in files.Values) if (texture != null) UObject.Destroy(texture);
        sprites.Clear(); atlases.Clear(); files.Clear();
    }
    private static void RecordPreparation(long started)
    {
        var ticks = Stopwatch.GetTimestamp() - started;
        preparedAssets++; preparationTicks += ticks;
        slowestTicks = Math.Max(slowestTicks,ticks);
    }
    private static void Warn(string key,string message)
    { if (reported.Add(key)) Plugin.Global.Log.LogWarning("[UI Images] " + key + ": " + message); }
    private sealed class SpriteAsset
    {
        internal readonly long Started = Stopwatch.GetTimestamp();
        internal readonly Sprite Source; internal readonly Task<bool> Ready; internal Sprite Replacement; internal bool Rejected; internal long LastUse;
        internal readonly string Rule;
        internal bool Menu;
        internal SpriteAsset(string rule,Sprite source,Task<bool> ready) { Rule = rule; Source = source; Ready = ready; }
    }
    private sealed class ImageWatch
    {
        internal readonly Image Image;
        internal Sprite Source, Overlay;
        internal bool Initialized;
        internal int Revision;
        internal long NextCheck;
        internal ImageWatch(Image image) => Image = image;
    }
    private sealed class AtlasAsset
    {
        internal readonly long Started = Stopwatch.GetTimestamp();
        internal readonly Texture Source; internal Task<RgbaPixels> Ready; internal Texture2D Replacement; internal bool Rejected; internal long LastUse, Bytes;
        internal AtlasAsset(Texture source,Task<RgbaPixels> ready) { Source = source; Ready = ready; }
        internal bool Menu;
    }
    private sealed record ImageBinding(string Rule,Image Image,Sprite Base,Sprite OriginalOverride,Sprite Replacement);
    private sealed record SpineBinding(string Rule,SkeletonGraphic Graphic,SkeletonDataAsset Asset,Texture Source,Texture2D Replacement,bool Multiple);
}
