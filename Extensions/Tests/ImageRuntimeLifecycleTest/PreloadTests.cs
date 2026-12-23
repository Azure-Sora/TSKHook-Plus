using System.Diagnostics;
using Spine.Unity;
using TSKHook;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.UI;

internal static class PreloadTests
{
    public static async Task<int> Run(Func<Sprite> makeSprite,RgbaPixels pixels,RgbaPixels translated)
    {
        var checks=0;
        void Check(bool ok,string what) { checks++; if (!ok) throw new Exception(what); }
        UiImageTranslationService.Shutdown();
        var now=Stopwatch.GetTimestamp();
        void Step(bool menu=true,bool idle=true) => UiMenuPreload.Update(menu,idle,++now);
        void Drive(int count=32,bool menu=true) { for (var i=0;i<count;i++) Step(menu); }
        const string card="btn_quest_main_SkeletonData";
        const string quest="Assets/Prefabs/View/Quest/QuestTopView.prefab";
        var manifest=new UiImageManifest {Version="menus",Spine=new() {new() {
            Asset=card,Texture="atlas",Regions=new() {new() {Name="title",File="title.png",Width=2,
                Height=2,OriginalWidth=2,OriginalHeight=2,SourceRgbaSha256=pixels.CanonicalHash()}}
        }}};
        var package=new PreparedImagePackage("fixture",manifest,new Dictionary<string,RgbaPixels> {["title.png"]=translated});
        UiImageTranslationService.Install(package);
        var texture=new Texture2D(2,2,TextureFormat.RGBA32,false,false) {name="atlas",Pixels=pixels};
        var material=new Material {mainTexture=texture};
        var atlas=new SpineAtlasAsset {materials=new[]{material}};
        atlas.Atlas.Regions["title"]=new() {page=new() {rendererObject=material},width=2,height=2,originalWidth=2,originalHeight=2};
        var data=new SkeletonDataAsset {name=card,atlasAssets=new object[] {atlas}};
        var prefab=new GameObject {activeInHierarchy=false};
        var graphic=prefab.AddComponent<SkeletonGraphic>();
        graphic.SkeletonDataAsset=data;
        var reads=UiTextureReadback.Reads;
        Addressables.Checks.Clear(); Addressables.Loads.Clear();
        Drive(40,false);
        for(var i=0;i<30;i++) Step(true,false);
        Check(Addressables.Checks.Count==0,"no requests before a menu or on busy frames");
        var missing=new AsyncOperationHandle<long> {Result=1024};
        Addressables.Check=_=>missing; Drive();
        Check(Addressables.Checks.SequenceEqual(new[]{quest}) && Addressables.Loads.Count==0 && missing.Releases==1,
            "skip unavailable bundles and rules, release only the size query");
        UiMenuPreload.Stop();
        var delay=new AsyncOperationHandle<long> {IsDone=false};
        Addressables.Check=_=>delay; Drive();
        Check(delay.Releases==0 && Addressables.Loads.Count==0,"no blocking on an unfinished size query");
        now+=11*Stopwatch.Frequency; Drive();
        Check(delay.Releases==1 && Addressables.Loads.Count==0,"expired query releases once without loading");
        UiMenuPreload.Stop();
        var size=new AsyncOperationHandle<long>();
        var pending=new AsyncOperationHandle<GameObject> {IsDone=false};
        Addressables.Check=_=>size; Addressables.Open=_=>pending; Drive();
        Check(size.Releases==1 && pending.Releases==0 && !UiMenuPreload.Holding,"query released while async load is pending");
        UiRuntimeActivity.InBattle=true;
        UiImageTranslationService.Update(); UiImageTranslationService.Update();
        Check(pending.Releases==1 && UiTextureReadback.Reads==reads,"battle cancels in-flight menu reservation without reading a texture");
        pending.Result=prefab; pending.IsDone=true;
        UiRuntimeActivity.InBattle=false;
        var loaded=new AsyncOperationHandle<GameObject> {Result=prefab};
        Addressables.Check=_=>new(); Addressables.Open=_=>loaded;
        UiTextureReadback.Busy=true; Drive();
        Check(UiMenuPreload.Holding && UiTextureReadback.Reads==reads,"preload waits for readback headroom");
        UiTextureReadback.Busy=false;
        for(var i=0;i<100;i++) { Step(); if(i>15 && UiTextureReadback.Reads>reads) break; await Task.Delay(2); }
        Check(!prefab.activeSelf && graphic.OverrideTexture==null && UiTextureReadback.Reads==reads+1,
            "read the uninstantiated prefab once without modifying or activating it");
        var live=new SkeletonGraphic {SkeletonDataAsset=data,baseTexture=texture};
        UiImageTranslationService.Notify(live); UiImageTranslationService.BeforeRender();
        Check(live.OverrideTexture!=null && live.OverrideTexture.Pixels.Bytes.SequenceEqual(translated.Bytes)
            && UiTextureReadback.Reads==reads+1,"first visit reuses the verified card in the same frame");
        var alpha=new SkeletonGraphic {SkeletonDataAsset=data,baseTexture=texture,material=new Material {StraightAlpha=0}};
        UiImageTranslationService.Notify(alpha); UiImageTranslationService.BeforeRender();
        Check(alpha.OverrideTexture==null,"check alpha mode on the actual renderer even after preloading");
        UiImageTranslationService.Install(package);
        Check(loaded.Releases==0,"same rules keep a valid lease");
        TSKConfig.Settings.PreloadMenus.Value=false;
        UiImageTranslationService.Update();
        Check(loaded.Releases==1 && pending.Releases==1 && live.OverrideTexture!=null && !UiMenuPreload.Holding,
            "turning off preloads releases only our handles and preserves active covers");
        TSKConfig.Settings.PreloadMenus.Value=true;
        var failed=new AsyncOperationHandle<GameObject> {Status=AsyncOperationStatus.Failed};
        Addressables.Open=_=>failed;
        Drive();
        Check(failed.Releases==1 && !UiMenuPreload.Holding,"failed request releases its handle");
        UiMenuPreload.Stop();
        var invalid=new AsyncOperationHandle<long> {Valid=false};
        Addressables.Check=_=>invalid; Drive();
        Check(invalid.Releases==0,"do not release an invalidated handle");

        UiImageTranslationService.Shutdown();
        const string button="m_gacha_0002";
        var sprite=makeSprite(); sprite.name=button;
        var banner=new UiImageManifest {Version="menu2",Sprites=new() {new() {Sprite=button,Width=2,Height=2,
            File="title.png",SourceRgbaSha256=pixels.CanonicalHash()}}};
        var load=new AsyncOperationHandle<Sprite> {Result=sprite};
        Addressables.Checks.Clear(); Addressables.Loads.Clear();
        Addressables.Check=_=>new(); Addressables.Open=_=>load;
        UiImageTranslationService.Install(package with {Manifest=banner});
        UiMenuPreload.TitleShown(); Drive(24,false);
        Check(Addressables.Checks.Count==0,"title only warms the home panel and navigation");
        var created=Sprite.Created;
        for(var i=0;i<200 && Sprite.Created==created;i++) { Step(); await Task.Delay(1); }
        var image=new Image {sprite=sprite};
        UiImageTranslationService.Notify(image);
        Check(image.HasOverride && Sprite.Created==created+1 && Addressables.Loads.Single().EndsWith("/S/m_gacha_0002.png"),
            "small recruit image prepared before it was displayed");
        now+=91*Stopwatch.Frequency; Step(false);
        Check(load.Releases==1 && !UiMenuPreload.Holding,"release after leaving menus");
        var stalled=new AsyncOperationHandle<long> {IsDone=false};
        Addressables.Check=_=>stalled; Drive();
        UiImageTranslationService.Install(package);
        Check(stalled.Releases==1,"changed image rules cancel the old request");
        UiImageTranslationService.Shutdown();
        Addressables.Checks.Clear(); Addressables.Loads.Clear();
        Addressables.Check=_=>new() {Result=1234};
        var title=new UiImageManifest {Version="menu3"};
        var hash=pixels.CanonicalHash();
        for (var i=0;i<26;i++) title.BannerCaptions.Add(new($"m_gacha_{1000+i}",hash,"招募"));
        title.BannerCaptions.Add(new("page_bg_9999_front",hash,"招募说明","middle"));
        foreach (var key in new[]{"page_bg_0157_logo","btn_pickup_ticket_0036028","item_0099001",
                     "../page_bg_0999_logo","btn_pickup_ticket_../0012","btn_pickup_ticket_12345678"})
            title.Sprites.Add(new() {Sprite=key,SourceRgbaSha256=hash,File="title.png",Width=2,Height=2});
        UiImageTranslationService.Install(package with {Manifest=title});
        UiBannerCaptionService.BeforeRender();
        UiMenuPreload.TitleShown(); now=Stopwatch.GetTimestamp(); Drive(90,false);
        Check(Addressables.Checks.Count==24 && Addressables.Checks.All(x=>x.Contains("/Banner/L/m_gacha_")) &&
            Addressables.Loads.Count==0,"title bounds small banner offers and never opens unavailable assets or background art");
        Drive(80);
        Check(Addressables.Checks.Count==27 && Addressables.Checks.Any(x=>x.EndsWith("/Item/L/item_0099001.png")) &&
            Addressables.Checks.Any(x=>x.EndsWith("/Bg/btn_pickup_ticket_0036028.png")) &&
            Addressables.Checks.Any(x=>x.EndsWith("/Bg/page_bg_0157_logo.png")),"bounded validated recruit addresses");
        var extra=new UiImageManifest {Version="menu4",Sprites=title.Sprites.ToList(),BannerCaptions=title.BannerCaptions};
        extra.Sprites.Add(new() {Sprite="page_bg_0158_logo",SourceRgbaSha256=hash,File="title.png",Width=2,Height=2});
        UiImageTranslationService.Install(package with {Manifest=extra}); Drive(80);
        Check(Addressables.Checks.Count==28 && Addressables.Checks.Last().EndsWith("/Bg/page_bg_0158_logo.png"),
            "new logo after hot reload, no duplicate leases");
        using var pools=System.Text.Json.JsonDocument.Parse("""
            {"result":{"gacha_list":[{"bg_id":"page_bg_9999","gacha_name":"招募"},
            {"bg_id":"page_bg_0000","gacha_name":"另一个招募"}]}}
            """);
        UiTranslationService.RecruitBanners=UiBannerCatalog.Read("GachaList",pools.RootElement);
        Drive();
        Check(Addressables.Checks.Count==28,"no large illustration checks until a recruit panel is actually open");
        // A different sprite in every footer has the same name as the
        // 76x72 recruit panel button. It must never schedule full artwork.
        var footerIcon=makeSprite(); footerIcon.name="icon_gacha"; footerIcon.rect=new(0,0,80,59);
        extra.Sprites.Add(new() {Sprite=footerIcon.name,SourceRgbaSha256=hash,Width=76,Height=72,File="title.png"});
        UiImageTranslationService.Install(package with {Manifest=extra});
        var footerImage=new Image {sprite=footerIcon};
        UiImageTranslationService.Notify(footerImage); UiImageTranslationService.Update(); Drive(45);
        Check(!footerImage.HasOverride && Addressables.Checks.Count==28,"unrelated footer icon cannot trigger recruit preloading");
        var probe=new Image {sprite=makeSprite()};
        UiMenuPreload.RecruitShown(probe);
        UiTextureReadback.IsAsynchronous=false; Drive();
        Check(Addressables.Checks.Count==28,"no speculative large reads on synchronous backends");
        UiTextureReadback.IsAsynchronous=true;
        var front=makeSprite(); front.name="page_bg_9999_front"; front.rect=new(0,0,1920,1080);
        front.texture=new Texture2D(1920,1080,TextureFormat.RGBA32,false,false) {name=front.name,Pixels=pixels};
        var illustration=new AsyncOperationHandle<Sprite> {Result=front};
        Addressables.Check=_=>new(); Addressables.Open=_=>illustration;
        reads=UiTextureReadback.Reads;
        Drive();
        Check(Addressables.Checks.Count==29 && Addressables.Loads.Single().EndsWith("/Bg/page_bg_9999_front.png")
            && illustration.Releases==0 && UiTextureReadback.Reads==reads+1,
            "only active foreground rules read, once, without a menu switch");
        probe.gameObject.activeInHierarchy=false;
        Drive();
        Check(illustration.Releases==1,"release large layers on leaving recruit");
        UiTranslationService.RecruitBanners=null;
        UiImageTranslationService.Shutdown();
        UiBannerCaptionService.Shutdown();
        Addressables.Checks.Clear(); Addressables.Loads.Clear();
        const string book="btn_1st_story_s_SkeletonData";
        var sub=new UiImageManifest {Version="sub",Spine=new() {new() {
            Asset=book,Texture="atlas",Regions=manifest.Spine.Single().Regions
        }}};
        foreach (var key in new[]{"btn_quest_plate_skip_A","btn_quest_plate_upper limit_flame","filter_on","icon_recommendation","btn_exchange_shop_2009",
                                  "btn_exchange_shop_../1","btn_exchange_shop_99999","btn_exchange_gacha_0007"})
            sub.Sprites.Add(new() {Sprite=key,SourceRgbaSha256=hash,File="title.png",Width=2,Height=2});
        UiImageTranslationService.Install(package with {Manifest=sub});
        Addressables.Check=_=>new() {Result=1024};
        UiImageTranslationService.Update();
        Drive(45);
        Check(Addressables.Checks.Count==0,"no secondary pages on boot");
        UiMenuPreload.MenuShown("btn_quest"); UiMenuPreload.MenuShown("btn_shop"); Drive();
        Check(Addressables.Checks.Count==0,"inactive tabs never reserve content");
        for (var i=0;i<2;i++)
        {
            UiMenuPreload.MenuShown("btn_quest_on"); UiMenuPreload.MenuShown("btn_shop_on");
            UiMenuPreload.MenuShown("btn_enhance_on"); Drive();
        }
        Check(Addressables.Checks.Count==5 && Addressables.Checks.Distinct().Count()==5 &&
            Addressables.Checks.Contains("Assets/Sprites/Quest/btn_quest_plate_skip_A.png") &&
            Addressables.Checks.Contains("Assets/Sprites/Common/filter_on.png") &&
            Addressables.Checks.Contains("Assets/Prefabs/View/Shop/ShopListView.prefab") &&
            Addressables.Checks.Contains("Assets/AssetBundles/Sprites/Banner/S/btn_exchange_shop_2009.png") &&
            Addressables.Checks.Contains("Assets/AssetBundles/Sprites/Banner/S/btn_exchange_gacha_0007.png"),
            "only recognized tab addresses, no duplicates or unsolicited loads");
        UiMenuPreload.MenuShown("btn_quest_plate_upper limit"); Drive();
        Check(Addressables.Checks.Count==6 && Addressables.Checks.Last()=="Assets/Sprites/Quest/btn_quest_plate_upper limit_flame.png",
            "wait for the material menu before preparing its individual elements");
        var chapterData=new SkeletonDataAsset {name=book,atlasAssets=new object[] {atlas}};
        var chapter=new AsyncOperationHandle<SkeletonDataAsset> {Result=chapterData};
        Addressables.Check=_=>new(); Addressables.Open=_=>chapter;
        UiMenuPreload.MenuShown("btn_story_on"); UiMenuPreload.MenuShown("btn_story_on");
        for (var i=0;i<60;i++) { Step(); await Task.Delay(1); }
        var chapterCard=new SkeletonGraphic {SkeletonDataAsset=chapterData,baseTexture=texture};
        UiImageTranslationService.Notify(chapterCard); UiImageTranslationService.BeforeRender();
        Check(Addressables.Loads.Single().EndsWith("/btn_1st_story_s/" + book + ".asset") &&
            chapterCard.OverrideTexture!=null && UiMenuPreload.Holding,"story selection reuses ready atlas");
        UiMenuPreload.Stop(); UiMenuPreload.Stop();
        Check(chapter.Releases==1 && !UiMenuPreload.Holding,"story lease released exactly once");
        var shopView=new GameObject {activeInHierarchy=false};
        var template=new GameObject {activeInHierarchy=false};
        var medal=makeSprite(); medal.name="icon_recommendation";
        var original=template.AddComponent<Image>(); original.sprite=medal;
        shopView.AddComponent<ShopListView>().productList=new ListView {itemPrefab=template};
        var templateLease=new AsyncOperationHandle<GameObject> {Result=shopView};
        Addressables.Check=path=>new() {Result=path.EndsWith("/ShopListView.prefab") ? 0 : 1024};
        Addressables.Open=_=>templateLease;
        UiMenuPreload.MenuShown("btn_shop_on");
        created=Sprite.Created;
        for (var i=0;i<160 && Sprite.Created==created;i++) { Step(); await Task.Delay(1); }
        var recommendation=new Image {sprite=medal};
        UiImageTranslationService.Notify(recommendation);
        Check(!template.activeSelf && !original.HasOverride && recommendation.HasOverride,
            "prepare a virtualized shop row without instantiating or modifying it");
        UiMenuPreload.Stop();
        Check(templateLease.Releases==1 && !UiMenuPreload.Holding,"release shop template through parent handle");
        var missionManifest=new UiImageManifest {Version="mission"};
        missionManifest.Sprites.Add(new() {Sprite="btn_season_pass",SourceRgbaSha256=hash,File="title.png",Width=2,Height=2});
        var mission=new GameObject {activeInHierarchy=false};
        var pass=makeSprite(); pass.name="btn_season_pass";
        var passTemplate=mission.AddComponent<Image>(); passTemplate.sprite=pass;
        var missionLease=new AsyncOperationHandle<GameObject> {Result=mission};
        Addressables.Loads.Clear();
        Addressables.Check=path=>new() {Result=path.EndsWith("/MissionTopView.prefab") ? 0 : 1024};
        Addressables.Open=_=>missionLease;
        UiImageTranslationService.Install(package with {Manifest=missionManifest});
        UiImageTranslationService.Update();
        created=Sprite.Created;
        for (var i=0;i<120 && Sprite.Created==created;i++) { Step(); await Task.Delay(1); }
        var livePass=new Image {sprite=pass};
        UiImageTranslationService.Notify(livePass);
        Check(Addressables.Loads.Single().EndsWith("/MissionTopView.prefab") &&
            !mission.activeSelf && !passTemplate.HasOverride && livePass.HasOverride,
            "prepare the Mission variant of the pass icon without touching the template");
        UiMenuPreload.Stop();
        Check(missionLease.Releases==1,"release mission template once");
        UiImageTranslationService.Shutdown();
        return checks;
    }
}
