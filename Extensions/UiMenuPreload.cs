using System.Diagnostics;
using System.Collections;
using Il2CppInterop.Runtime;
using Spine.Unity;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.UI;

namespace TSKHook;

// The game unloads entire menu bundles between visits. A managed reference
// or a long timeout on the translated texture alone doesn't keep its original
// alive. Retain only our own Addressables handles while the player uses menus.
// No instantiation, synchronous waits, remote keys from packages, or scene edits.
internal static class UiMenuPreload
{
    private enum Kind { Cards, Buttons, Sprite, Footer, Header, Shop, ShopRows, Banner, Offer, Story }
    private sealed record Target(Kind Kind, string Path, string Rule, bool AtTitle = false);
    private static readonly Target[] Targets =
    {
        new(Kind.Footer, "prefab/view/footer/footerview", "btn_home",true),
        new(Kind.Header, "prefab/view/header/headerview", "btn_campaign_SkeletonData",true),
        new(Kind.Buttons, "Assets/Prefabs/Presenter/Home.prefab", "btn_information",true),
        new(Kind.Sprite, "Assets/AssetBundles/Home/Footer/gacha/free_gacha.png", "free_gacha",true),
        new(Kind.Cards, "Assets/Prefabs/View/Quest/QuestTopView.prefab", "btn_quest_main_SkeletonData"),
        // Header and Mission use separate atlases with an identically named
        // pass button. Verify both originals instead of trusting that name.
        new(Kind.Buttons, "Assets/Prefabs/View/Mission/MissionTopView.prefab", "btn_season_pass"),
        new(Kind.Cards, "Assets/Prefabs/View/Story/StoryTop.prefab", "btn_mainstory_SkeletonData"),
        new(Kind.Shop, "Assets/Prefabs/View/Shop/ShopTopView.prefab", "btn_purchase_SkeletonData"),
        // The misspelling is part of the game's asset address.
        new(Kind.Cards, "Assets/Prefabs/Presenter/Preaparation.prefab", "btn_team_SkeletonData"),
        new(Kind.Buttons, "Assets/Prefabs/View/Gacha/GachaTopView.prefab", "icon_gacha"),
        new(Kind.Sprite, "Assets/AssetBundles/Sprites/Item/L/item_0099001.png", "item_0099001"),
        new(Kind.Sprite, "Assets/AssetBundles/Sprites/Banner/S/m_gacha_0002.png", "m_gacha_0002"),
        new(Kind.Sprite, "Assets/AssetBundles/Sprites/Banner/S/m_gacha_0003.png", "m_gacha_0003"),
        new(Kind.Sprite, "Assets/AssetBundles/Sprites/Banner/S/m_gacha_0005.png", "m_gacha_0005"),
        new(Kind.Sprite, "Assets/AssetBundles/Sprites/Banner/S/m_gacha_0059.png", "m_gacha_0059")
    };
    private static readonly List<AsyncOperationHandle<GameObject>> Prefabs = new();
    private static readonly List<AsyncOperationHandle<Sprite>> Sprites = new();
    private static readonly List<AsyncOperationHandle<SkeletonDataAsset>> Stories = new();
    private static readonly Queue<Target> Secondary = new();
    private static readonly HashSet<string> QueuedNames = new(StringComparer.Ordinal);
    private static readonly Queue<SkeletonDataAsset> Cards = new();
    private static readonly Queue<Sprite> Buttons = new();
    private static readonly Queue<Target> Banners = new();
    private static readonly HashSet<string> Offered = new(StringComparer.Ordinal);
    private static readonly HashSet<string> RecruitOffered = new(StringComparer.Ordinal);
    private static readonly Queue<Target> Offers = new();
    private static readonly List<AsyncOperationHandle<Sprite>> Artwork = new();
    private static readonly HashSet<string> CheckedOffers = new(StringComparer.Ordinal);
    private static Image recruitProbe;
    private static Sprite recruitOverride;
    private static UiBannerCatalog recruit;
    private static UiBannerCatalog home;
    private static Target selected;
    private static Target[] logos;
    private static AsyncOperationHandle<long> size;
    private static AsyncOperationHandle<GameObject> prefab;
    private static AsyncOperationHandle<Sprite> sprite;
    private static AsyncOperationHandle<SkeletonDataAsset> story;
    private static ResourceRequest resource;
    private static IEnumerator collecting;
    private static int index;
    private static long lastMenu, timeout;
    private static bool reported, atTitle, offeredTitle;
    internal static bool Holding => Prefabs.Count != 0 || Sprites.Count != 0 || Stories.Count != 0;
    internal static void TitleShown()
    {
        if (atTitle || !TSKConfig.Settings.PreloadMenus.Value || UiRuntimeActivity.InBattle) return;
        Stop();
        atTitle = true;
        lastMenu = Stopwatch.GetTimestamp();
    }

    internal static void RefreshRules()
    {
        home = null;
        ReleaseOffers();
        offeredTitle = false;
        if (logos == null) return;
        logos = null;
        index = Math.Min(index,Targets.Length);
    }

    internal static void RecruitShown(Image image)
    {
        recruitProbe = image;
        recruitOverride = image.overrideSprite;
    }

    // The second-level pages create their rows after the fade has ended.
    // Only reserve these when their parent tab actually becomes selected.
    internal static void MenuShown(string name)
    {
        void Add(Target target)
        {
            if (QueuedNames.Count < 37 && HasRule(target) && QueuedNames.Add(target.Rule))
                Secondary.Enqueue(target);
        }
        switch (name)
        {
            case "btn_story_on":
                const string root = "Assets/AssetBundles/Sprites/Story/MainParts/";
                foreach (var id in new[] { "btn_1st_story_s", "btn_2nd_story_s" })
                    Add(new(Kind.Story,root + id + "/" + id + "_SkeletonData.asset",id + "_SkeletonData"));
                break;
            case "btn_quest_on":
                // The animated campaign badge has different atlas instances
                // in the shared header and in the Quest presenter.
                Add(new(Kind.Cards,"Assets/Prefabs/Presenter/Quest.prefab","btn_campaign_SkeletonData"));
                foreach (var suffix in new[] { "skip_A","exp_point","tellus","skip_B","upper limit","skill","equipment","enchantment" })
                {
                    var key = "btn_quest_plate_" + suffix;
                    Add(new(Kind.Sprite,"Assets/Sprites/Quest/" + key + ".png",key));
                }
                break;
            case "btn_enhance_on":
                foreach (var key in new[] { "filter_off","filter_on" })
                    Add(new(Kind.Sprite,"Assets/Sprites/Common/" + key + ".png",key));
                break;
            case "btn_quest_plate_upper limit":
                // The five attribute filters only exist inside joint practice.
                foreach (var suffix in new[] { "flame","water","thunder","light","darkness" })
                {
                    var key = "btn_quest_plate_upper limit_" + suffix;
                    Add(new(Kind.Sprite,"Assets/Sprites/Quest/" + key + ".png",key));
                }
                break;
            case "btn_shop_on":
                Add(new(Kind.ShopRows,"Assets/Prefabs/View/Shop/ShopListView.prefab","icon_recommendation"));
                foreach (var key in UiImageTranslationService.ExchangeButtons.Take(18))
                    Add(new(Kind.Sprite,"Assets/AssetBundles/Sprites/Banner/S/" + key + ".png",key));
                break;
        }
    }

    // These layers are much larger than the logos. Only inspect files in
    // the actual list, while its view is open, with asynchronous GPU support.
    // At most six local layers, released again when the player leaves.
    private static void OfferRecruit(UiBannerCatalog catalog)
    {
        if (catalog == recruit) return;
        recruit = catalog;
        if (catalog == null) return;
        foreach (var key in catalog.Sprites)
        {
            if (CheckedOffers.Count >= 6) break;
            if (!UiBannerCatalog.IsGachaLogo(key)) continue;
            var name = key[..^5] + "_front";
            var rule = UiBannerCaptionService.Offer(name);
            if (rule == null || !CheckedOffers.Add(name)) continue;
            var path = "Assets/AssetBundles/Sprites/Gacha/Bg/" + (rule.VariantFolder ? "adult/" : "") + name + ".png";
            Offers.Enqueue(new(Kind.Offer,path,name));
        }
    }

    private static void ReleaseOffers()
    {
        if (selected?.Kind == Kind.Offer) Next();
        foreach (var handle in Artwork) Release(handle);
        Artwork.Clear(); CheckedOffers.Clear(); Offers.Clear(); recruit = null;
    }

    private static void OfferBanners(IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            if (Offered.Count >= 24) break;
            if (UiBannerCaptionService.HasRule(name) && Offered.Add(name))
                Banners.Enqueue(new(Kind.Banner,"Assets/AssetBundles/Sprites/Banner/L/" + name + ".png",name,true));
        }
    }

    internal static void Update(bool menuVisible, bool idle, long now)
    {
        if (menuVisible) { lastMenu = now; atTitle = false; }
        else if (lastMenu == 0 || now - lastMenu > 90 * Stopwatch.Frequency)
        {
            if (lastMenu != 0) Stop();
            return;
        }
        try
        {
            var recruiting = recruitProbe != null && recruitProbe.enabled && recruitProbe.gameObject.activeInHierarchy &&
                recruitProbe.overrideSprite == recruitOverride &&
                UiTextureReadback.IsAsynchronous && TSKConfig.Settings.BannerTitles.Value;
            if (!recruiting && (recruit != null || CheckedOffers.Count > 0)) ReleaseOffers();
            if (!idle || !menuVisible && !atTitle && !recruiting) return;
            if (recruiting) OfferRecruit(UiTranslationService.RecruitBanners);
            if (home != UiTranslationService.HomeBanners)
            {
                home = UiTranslationService.HomeBanners;
                if (home != null) OfferBanners(home.Sprites);
            }
            if (atTitle && !offeredTitle && index < Targets.Length && !Targets[index].AtTitle)
            {
                // During sign-in the carousel list may not have arrived yet.
                // Only small banners qualify at the title screen.
                OfferBanners(UiBannerCaptionService.WarmNames);
                offeredTitle = true;
            }
            // At most one preparation step per idle frame. Foreground components
            // have priority and use the same verified result if they arrive first.
            if (collecting != null)
            {
                if (collecting.MoveNext()) return;
                if (prefab != null && (Cards.Count != 0 || Buttons.Count != 0))
                {
                    Prefabs.Add(prefab);
                    prefab = null;
                }
                Next();
                return;
            }
            if (Cards.TryPeek(out var card))
            {
                if (card == null || UiImageTranslationService.PrepareMenuCard(card)) Cards.Dequeue();
                return;
            }
            if (Buttons.TryPeek(out var button))
            {
                if (button == null || UiImageTranslationService.PrepareMenuButton(button)) Buttons.Dequeue();
                return;
            }
            if (selected == null)
            {
                if (Offers.TryDequeue(out var offer)) selected = offer;
                else if (index < Targets.Length && Targets[index].AtTitle) selected = Targets[index++];
                else if (!atTitle && Secondary.TryDequeue(out var secondary)) selected = secondary;
                else if (Banners.TryDequeue(out var banner)) selected = banner;
                else if (atTitle) return;
                else if (index < Targets.Length) selected = Targets[index++];
                else
                {
                    // Strictly validated filenames, never a path from a package.
                    logos ??= UiImageTranslationService.RecruitLogos.Take(16)
                        .Concat(UiImageTranslationService.RecruitTickets.Take(6))
                        .Where(name => !RecruitOffered.Contains(name)).Take(22-RecruitOffered.Count)
                        .Select(name => new Target(Kind.Sprite,"Assets/AssetBundles/Sprites/Gacha/Bg/" + name + ".png",name)).ToArray();
                    if (index - Targets.Length >= logos.Length) return;
                    selected = logos[index++ - Targets.Length];
                    RecruitOffered.Add(selected.Rule);
                }
            }
            var target = selected;
            if (target.Kind is Kind.Footer or Kind.Header)
            {
                // These two assets ship in the installed player. Unity owns
                // the shared prefab. Never call UnloadAsset on it.
                if (resource == null)
                {
                    if (!HasRule(target)) { Next(); return; }
                    resource = Resources.LoadAsync(target.Path,Il2CppType.Of<GameObject>());
                    timeout = now + 10 * Stopwatch.Frequency;
                    if (resource == null) Next();
                    return;
                }
                if (now >= timeout) { Next(); return; }
                if (!resource.isDone) return;
                var root = resource.asset?.TryCast<GameObject>();
                if (root != null && target.Kind == Kind.Header)
                {
                    collecting = Collect(root,Kind.Header);
                    return;
                }
                if (root != null && target.Kind == Kind.Footer)
                    UiImageTranslationService.QueueFooterStates(root.GetComponent<FooterView>());
                Next();
                return;
            }
            if (size == null && prefab == null && sprite == null && story == null)
            {
                if (!HasRule(target)) { Next(); return; }
                size = Addressables.GetDownloadSizeAsync(target.Path);
                timeout = now + 10 * Stopwatch.Frequency;
                return;
            }
            if (now >= timeout) { Next(); return; }
            if (size != null)
            {
                if (!size.IsValid()) { Next(); return; }
                if (!size.IsDone) return;
                if (size.Status != AsyncOperationStatus.Succeeded || size.Result != 0) { Next(); return; }
                Release(size);
                size = null;
                if (target.Kind is Kind.Sprite or Kind.Banner or Kind.Offer)
                    sprite = Addressables.LoadAssetAsync<Sprite>((Il2CppSystem.Object)target.Path);
                else if (target.Kind == Kind.Story)
                    story = Addressables.LoadAssetAsync<SkeletonDataAsset>((Il2CppSystem.Object)target.Path);
                else
                    prefab = Addressables.LoadAssetAsync<GameObject>((Il2CppSystem.Object)target.Path);
                return;
            }
            if (story != null)
            {
                if (!story.IsValid()) { Next(); return; }
                if (!story.IsDone) return;
                if (story.Status == AsyncOperationStatus.Succeeded && story.Result != null && story.Result.name == target.Rule)
                {
                    Cards.Enqueue(story.Result);
                    Stories.Add(story);
                    story = null;
                }
            }
            else if (sprite != null)
            {
                if (!sprite.IsValid()) { Next(); return; }
                if (!sprite.IsDone) return;
                if (sprite.Status == AsyncOperationStatus.Succeeded && sprite.Result != null && sprite.Result.name == target.Rule)
                {
                    if (target.Kind is Kind.Banner or Kind.Offer)
                    {
                        if (!UiBannerCaptionService.Prepare(sprite.Result)) return;
                    }
                    else Buttons.Enqueue(sprite.Result);
                    if (target.Kind == Kind.Offer) Artwork.Add(sprite);
                    else Sprites.Add(sprite);
                    sprite = null;
                }
            }
            else
            {
                if (!prefab.IsValid()) { Next(); return; }
                if (!prefab.IsDone) return;
                if (prefab.Status == AsyncOperationStatus.Succeeded && prefab.Result != null)
                {
                    collecting = Collect(prefab.Result, target.Kind);
                    return;
                }
            }
            Next();
        }
        catch (Exception e)
        {
            // Optional functionality. A missing interop method must not break
            // live translations or keep a failed job at the head of the queue.
            Report(e);
            Stop();
            index = Targets.Length;
            logos = Array.Empty<Target>();
            home = UiTranslationService.HomeBanners;
        }
    }

    private static bool HasRule(Target target) => target.Kind switch
    {
        Kind.Cards or Kind.Story => UiImageTranslationService.HasSpineRule(target.Rule),
        Kind.Header => UiImageTranslationService.HasSpineRule(target.Rule) ||
            UiImageTranslationService.HasSpriteRule("btn_beginner_mission") || UiImageTranslationService.HasSpriteRule("btn_season_pass"),
        Kind.Shop => UiImageTranslationService.HasSpineRule(target.Rule) || UiImageTranslationService.HasSpriteRule("recommended_window"),
        Kind.Banner => UiBannerCaptionService.HasRule(target.Rule),
        Kind.Offer => UiBannerCaptionService.Offer(target.Rule) != null,
        _ => UiImageTranslationService.HasSpriteRule(target.Rule)
    };

    private static IEnumerator Collect(GameObject root, Kind kind)
    {
        if (kind == Kind.ShopRows)
        {
            // The virtual list points to a separate item prefab. The list's
            // child hierarchy contains only the empty viewport at this point.
            try { root = ProductTemplate(root); }
            catch (Exception e) { Report(e); root = null; }
            if (root == null) yield break;
        }
        if (kind is Kind.Shop or Kind.Header)
        {
            foreach (var part in new[] {Kind.Cards,Kind.Buttons})
            {
                var scanner = Collect(root,part);
                while (scanner.MoveNext()) yield return null;
                yield return null;
            }
            yield break;
        }
        var cards = kind == Kind.Cards;
        var components = root.GetComponentsInChildren(cards ? Il2CppType.Of<SkeletonGraphic>() : Il2CppType.Of<Image>(), true);
        var seen = new HashSet<int>();
        var end = Math.Min(1024,components.Length);
        for (var i = 0; i < end; i++)
        {
            if (i > 0 && i % 16 == 0) yield return null;
            var component = components[i];
            if (component == null) continue;
            if (cards)
            {
                var data = component.TryCast<SkeletonGraphic>()?.SkeletonDataAsset;
                if (data != null && UiImageTranslationService.HasSpineRule(data.name) && seen.Add(data.GetInstanceID()))
                    Cards.Enqueue(data);
            }
            else
            {
                var image = component.TryCast<Image>();
                if (image == null) continue;
                var source = image.overrideSprite ?? image.sprite;
                if (source != null && UiImageTranslationService.HasSpriteRule(source.name) && seen.Add(source.GetInstanceID()))
                    Buttons.Enqueue(source);
            }
        }
    }

    private static GameObject ProductTemplate(GameObject view)
    {
        var shop = view.GetComponent<ShopListView>();
        var list = shop == null ? null : shop.productList;
        return list == null ? null : list.itemPrefab;
    }

    private static void Report(Exception e)
    {
        if (reported) return;
        reported = true;
        Plugin.Global.Log.LogWarning("[UI Images] Menu preload unavailable. Using on-demand images: " + e.Message);
    }
    private static void Release<T>(AsyncOperationHandle<T> handle)
    {
        try { if (handle != null && handle.IsValid()) handle.Release(); }
        catch (Exception e) { Report(e); }
    }

    private static void Next()
    {
        (collecting as IDisposable)?.Dispose(); collecting = null;
        resource = null;
        Release(size); size = null;
        Release(prefab); prefab = null;
        Release(sprite); sprite = null;
        Release(story); story = null;
        selected = null;
    }

    internal static void Stop()
    {
        if (lastMenu == 0 && index == 0 && !Holding && recruitProbe is null && Secondary.Count == 0) return;
        Cards.Clear(); Buttons.Clear(); Secondary.Clear(); QueuedNames.Clear();
        ReleaseOffers(); recruitProbe = null; recruitOverride = null;
        Next();
        foreach (var item in Prefabs) Release(item);
        foreach (var item in Sprites) Release(item);
        foreach (var item in Stories) Release(item);
        Prefabs.Clear(); Sprites.Clear(); Stories.Clear();
        Banners.Clear(); Offered.Clear(); RecruitOffered.Clear(); home = null; logos = null; offeredTitle = false;
        index = 0; lastMenu = 0; atTitle = false;
    }
}
