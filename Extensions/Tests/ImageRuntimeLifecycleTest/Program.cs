using TSKHook;
using UnityEngine;
using UnityEngine.UI;
using Spine.Unity;

var checks = 0;
void Check(bool condition,string message) { checks++; if (!condition) throw new Exception(message); }
var sourcePixels = new RgbaPixels(2,2,new byte[] {1,2,3,255, 4,5,6,255, 7,8,9,255, 10,11,12,255});
var translated = new RgbaPixels(2,2,Enumerable.Repeat((byte)120,16).ToArray());
var translatedB = new RgbaPixels(2,2,Enumerable.Repeat((byte)230,16).ToArray());
PreparedImagePackage Package(string version,RgbaPixels replacement) => new("fixture",new UiImageManifest
{
    Version=version,SchemaVersion=1,
    Sprites = new() { new() { Sprite="button",File="button.png",Width=2,Height=2,SourceRgbaSha256=sourcePixels.CanonicalHash(),Sha256=version } }
},new Dictionary<string,RgbaPixels> { ["button.png"] = replacement });
Sprite Source()
{
    var texture = new Texture2D(2,2,TextureFormat.RGBA32,false,false) { Pixels=sourcePixels };
    return new Sprite { name="button",texture=texture,rect=new(0,0,2,2),pivot=new(0,0),
        vertices=new[] {new Vector2(0,0),new Vector2(2,0),new Vector2(2,2),new Vector2(0,2)},
        uv=new[] {new Vector2(0,0),new Vector2(1,0),new Vector2(1,1),new Vector2(0,1)},triangles=new ushort[] {0,1,2,2,3,0} };
}
async Task Pump(Func<bool> finished)
{
    for (var i=0;i<1000;i++) { UiImageTranslationService.Update(); if (finished()) return; await Task.Delay(1); }
    throw new Exception("runtime work did not complete");
}
UiImageTranslationService.Install(Package("A",translated));
var source = Source(); var image = new Image { sprite=source };
UiRuntimeActivity.InBattle=true;
UiImageTranslationService.Notify(image); UiImageTranslationService.Update();
Check(!image.HasOverride && UiTextureReadback.Reads==0,"battle does not start uncached image jobs");
UiRuntimeActivity.InBattle=false;
await Pump(() => image.HasOverride);
Check(image.overrideSprite.texture.Pixels.Bytes.SequenceEqual(translated.Bytes),"source matched and prepared pixels uploaded");
var reads = UiTextureReadback.Reads;
var second = new Image { sprite=source };
UiRuntimeActivity.InBattle=true;
UiImageTranslationService.Notify(second);
Check(second.HasOverride,"warm OnEnable binds before the next Update");
Check(second.overrideSprite==image.overrideSprite && UiTextureReadback.Reads==reads,"warm replacement can bind during battle without readback");
UiRuntimeActivity.InBattle=false;
var changed = Source(); changed.name="untranslated";
image.sprite=changed;
UiImageTranslationService.BeforeRender();
Check(!image.HasOverride,"pooled image sheds the old translation before rendering");
await Pump(() => !image.HasOverride);
Check(image.overrideSprite==changed,"watcher detects pooled image base changes without setter notifications");
image.sprite=source; await Pump(() => image.HasOverride);
Check(image.overrideSprite==second.overrideSprite,"watcher restores cached cover after selected/unselected state changes");
var assignedLater=new Image();
UiImageTranslationService.Notify(assignedLater); UiImageTranslationService.Update();
assignedLater.sprite=source;
UiImageTranslationService.BeforeRender();
Check(assignedLater.overrideSprite==second.overrideSprite,"sprite set after OnEnable and Update can bind before the first draw");
await Pump(() => assignedLater.HasOverride);
Check(assignedLater.overrideSprite==second.overrideSprite,"sprite assigned after OnEnable is discovered without setter hook");
var delayedEnable = new Image();
UiImageTranslationService.Notify(delayedEnable);
UiImageTranslationService.BeforeRender();
delayedEnable.sprite=source;
UiImageTranslationService.BeforeRender();
Check(delayedEnable.overrideSprite==second.overrideSprite,"warm image assigned on next frame bypasses slow queue");
var placeholder=new Image {sprite=changed};
UiImageTranslationService.Notify(placeholder);
placeholder.sprite=source;
UiImageTranslationService.BeforeRender();
Check(placeholder.overrideSprite==second.overrideSprite,"button replaces a non-empty placeholder before the first draw");
var noLongerVisible = new Image();
UiImageTranslationService.Notify(noLongerVisible);
noLongerVisible.enabled=false;
noLongerVisible.sprite=source;
UiImageTranslationService.BeforeRender();
Check(!noLongerVisible.HasOverride,"late assignment cannot bind a disabled row");
TSKConfig.Settings.ImageTranslation.Value=false; UiImageTranslationService.Update();
Check(!second.HasOverride && second.sprite==source,"turning off images restores game sprite");
TSKConfig.Settings.ImageTranslation.Value=true; UiImageTranslationService.Notify(second);
Check(second.HasOverride,"warm re-enable can bind before Update");
TSKConfig.Settings.ImageTranslation.Value=false; UiImageTranslationService.Update();
Check(!second.HasOverride,"disable before the first Update also restores warm bindings");
TSKConfig.Settings.ImageTranslation.Value=true; UiImageTranslationService.Notify(second); await Pump(() => second.HasOverride);
var external=Source(); external.name="other-mod";
second.overrideSprite=external;
TSKConfig.Settings.ImageTranslation.Value=false; UiImageTranslationService.Update();
Check(second.overrideSprite==external,"disable preserves an override now owned by another mod");
TSKConfig.Settings.ImageTranslation.Value=true;

UiImageTranslationService.Install(Package("A",translated));
var delayed = new TaskCompletionSource<RgbaPixels>(TaskCreationOptions.RunContinuationsAsynchronously);
UiTextureReadback.Next=delayed.Task;
var stale = new Image { sprite=Source() };
UiImageTranslationService.Notify(stale); UiImageTranslationService.Update();
UiImageTranslationService.Install(Package("B",translatedB));
delayed.SetResult(sourcePixels);
UiImageTranslationService.Notify(stale); await Pump(() => stale.HasOverride);
Check(stale.overrideSprite.texture.Pixels.Bytes.SequenceEqual(translatedB.Bytes),"old completion cannot apply previous package after reload");
var retained=stale.overrideSprite;
UiImageTranslationService.Install(Package("B",translatedB));
Check(stale.overrideSprite==retained,"equivalent-package install retains live covers");
PreparedImagePackage Extended(string checksum,RgbaPixels replacement)
{
    var p = Package("B",translatedB);
    p.Manifest.Sprites.Add(p.Manifest.Sprites[0] with { Sprite="new",File="new.png",Sha256=checksum });
    return p with { Pixels = new Dictionary<string,RgbaPixels>(p.Pixels) { ["new.png"]=replacement } };
}
UiImageTranslationService.Install(Extended("v1",translated));
Check(stale.HasOverride && stale.overrideSprite==retained,"new rule does not unbind unchanged covers");
var added = new Image { sprite=Source() }; added.sprite.name = "new";
UiImageTranslationService.Notify(added); await Pump(() => added.HasOverride);
Check(added.overrideSprite.texture.Pixels.Bytes.SequenceEqual(translated.Bytes),"new rule applies alongside existing translations");
var obsolete = added.overrideSprite;
UiImageTranslationService.Install(Extended("v2",translatedB));
Check(obsolete==null && stale.overrideSprite==retained,"only obsolete translated sprite destroyed");
await Pump(() => added.HasOverride);
Check(added.overrideSprite.texture.Pixels.Bytes.SequenceEqual(translatedB.Bytes),"changed rule rebinds live component without scene change");
UiImageTranslationService.Install(Package("B",translatedB));
Check(!added.HasOverride && stale.HasOverride && stale.overrideSprite==retained,"removing a single rule restores only that sprite");

var root=new GameObject();
var bootstrap=new Image {gameObject=root,sprite=Source()};
root.Components[typeof(Image)]=bootstrap;
UnityEngine.SceneManagement.SceneManager.Roots=new[] {root};
var beforeDiscoveryWarnings=Plugin.Global.Log.Warnings.Count;
UiImageTranslationService.RequestDiscovery();
await Pump(() => bootstrap.HasOverride);
Check(UnityEngine.SceneManagement.SceneManager.RootEnumerations>0,"bootstrap uses working list overload even when parameterless wrapper throws");
Check(Plugin.Global.Log.Warnings.Count==beforeDiscoveryWarnings,"scene discovery completes without compatibility warning");
UnityEngine.SceneManagement.SceneManager.Roots=Array.Empty<GameObject>();

var bad=Source(); bad.texture.Pixels=new(2,2,new byte[16]);
var rejected = new Image { sprite=bad };
var warnings=Plugin.Global.Log.Warnings.Count;
UiImageTranslationService.Notify(rejected); await Pump(() => Plugin.Global.Log.Warnings.Count>warnings);
Check(!rejected.HasOverride,"pixel mismatch never overrides game artwork");
reads=UiTextureReadback.Reads;
for(var i=0;i<10;i++) { UiImageTranslationService.Notify(rejected); UiImageTranslationService.Update(); }
Check(UiTextureReadback.Reads==reads,"rejected source does not restart expensive work");

var nav = Extended("footer",translated);
nav.Manifest.Sprites[0].Sprite="btn_home";
nav.Manifest.Sprites[1].Sprite="btn_home_on";
UiImageTranslationService.Install(nav);
var normal=Source(); normal.name="btn_home";
var selected=Source(); selected.name="btn_home_on";
var unused=Source(); unused.name="untranslated";
var footer=new FooterView {btnOffSrcs=new[] {normal,normal},btnOnSrcs=new[] {selected,unused}};
footer.gameObject.Components[typeof(FooterView)]=footer;
var tab=new Image {sprite=normal};
tab.gameObject.transform.parent=footer.gameObject.transform;
var created=Sprite.Created; reads=UiTextureReadback.Reads;
UiRuntimeActivity.InBattle=true;
UiImageTranslationService.Notify(tab); UiImageTranslationService.Update();
Check(UiTextureReadback.Reads==reads,"no speculative work during battle");
UiRuntimeActivity.InBattle=false;
TSKConfig.Settings.PreloadMenus.Value=false;
await Pump(() => tab.HasOverride);
for (var i=0;i<5;i++) UiImageTranslationService.Update();
Check(UiTextureReadback.Reads==reads+1 && Sprite.Created==created+1,"opt out skips unselected navigation states");
TSKConfig.Settings.PreloadMenus.Value=true;
await Pump(() => tab.HasOverride && Sprite.Created>=created+2);
Check(tab.sprite==normal && tab.overrideSprite.name=="TSKHook.zh.btn_home" && UiTextureReadback.Reads==reads+2,
    "only validated footer states prepared, no tab or unrelated sprite changed");
tab.sprite=selected; UiImageTranslationService.BeforeRender();
Check(tab.overrideSprite.name=="TSKHook.zh.btn_home_on" && UiTextureReadback.Reads==reads+2,
    "first selection reuses the verified alternative without another frame or readback");
tab.sprite=normal; UiImageTranslationService.BeforeRender();
Check(tab.overrideSprite.name=="TSKHook.zh.btn_home","return to normal before drawing");

var exchange = Extended("exchange", translated);
exchange.Manifest.Sprites[0].Sprite = "btn_exchange_gacha_0005";
exchange.Manifest.Sprites[1].Sprite = "btn_common_exchange_gacha_0027";
UiImageTranslationService.Install(exchange);
var fixedTab = new Image {sprite=Source()}; fixedTab.sprite.name="btn_exchange_gacha_0005";
var ticket = new Image {sprite=Source()}; ticket.sprite.name="btn_common_exchange_gacha_0027";
UiImageTranslationService.Notify(fixedTab);
UiImageTranslationService.Notify(ticket);
await Pump(() => fixedTab.HasOverride && ticket.HasOverride);
var kept = fixedTab.overrideSprite;
TSKConfig.Settings.BannerTitles.Value=false;
UiImageTranslationService.Update();
Check(!ticket.HasOverride && fixedTab.overrideSprite==kept,"banner opt-out preserves permanent exchange art");
TSKConfig.Settings.BannerTitles.Value=true;
await Pump(() => ticket.HasOverride);
Check(fixedTab.overrideSprite==kept,"changing banner rules rechecks a visible unmodified sprite without reopening");

foreach(var multiple in new[] {false,true})
{
    var texture = new Texture2D(2,2,TextureFormat.RGBA32,false,false) {name="atlas",Pixels=sourcePixels};
    var material = new Material {mainTexture=texture};
    var atlas = new SpineAtlasAsset {materials=new[] {material}};
    atlas.Atlas.Regions["title"]=new() {page=new() {rendererObject=material},width=2,height=2,originalWidth=2,originalHeight=2};
    var asset = new SkeletonDataAsset {name="card",atlasAssets=new object[] {atlas}};
    var graphic=new SkeletonGraphic {SkeletonDataAsset=asset,baseTexture=texture,allowMultipleCanvasRenderers=multiple};
    var manifest=new UiImageManifest {Version="spine",Spine=new() {new() {Asset="card",Texture="atlas",Regions=new() {
        new() {Name="title",File="title.png",Width=2,Height=2,OriginalWidth=2,OriginalHeight=2,SourceRgbaSha256=sourcePixels.CanonicalHash()}
    }}}};
    UiImageTranslationService.Install(new("fixture",manifest,new Dictionary<string,RgbaPixels> { ["title.png"]=translated }));
    UiImageTranslationService.Notify(graphic);
    await Pump(() => multiple ? graphic.CustomTextureOverride.ContainsKey(texture) : graphic.OverrideTexture!=null);
    var replacement=multiple ? graphic.CustomTextureOverride[texture] : graphic.OverrideTexture;
    Check(replacement.Pixels.Bytes.SequenceEqual(translated.Bytes),$"Spine pixels applied, multiple={multiple}");
    var late = new SkeletonGraphic {SkeletonDataAsset=asset,baseTexture=texture,allowMultipleCanvasRenderers=multiple};
    var warmReads = UiTextureReadback.Reads;
    UiImageTranslationService.Notify(late);
    UiImageTranslationService.BeforeRender();
    Check((multiple ? late.CustomTextureOverride.GetValueOrDefault(texture) : late.OverrideTexture) == replacement &&
        UiTextureReadback.Reads == warmReads, "a warm Spine card enabled after Update binds before rendering");
    var expanded = Package("C",translated);
    expanded.Manifest.Spine.Add(manifest.Spine[0]);
    UiImageTranslationService.Install(expanded with { Pixels = new Dictionary<string,RgbaPixels>(expanded.Pixels) { ["title.png"]=translated } });
    Check(replacement != null && (multiple ? graphic.CustomTextureOverride[texture] : graphic.OverrideTexture) == replacement,
        "adding a sprite does not unbind an unchanged Spine card");
    var future=System.Diagnostics.Stopwatch.GetTimestamp()+300L*System.Diagnostics.Stopwatch.Frequency;
    UiImageTranslationService.Cleanup(future,0);
    Check(replacement!=null,"active Spine cards are independent of the idle budget");
    graphic.enabled=late.enabled=false;
    UiImageTranslationService.Cleanup(future+300L*System.Diagnostics.Stopwatch.Frequency);
    Check(replacement!=null,"five minutes on screen do not count against the warm retention period");
    graphic.enabled=true;
    UiImageTranslationService.Notify(graphic);
    UiImageTranslationService.BeforeRender();
    Check(replacement!=null && (multiple ? graphic.CustomTextureOverride[texture] : graphic.OverrideTexture)==replacement &&
        UiTextureReadback.Reads==warmReads,"returning to a long-open menu reuses its checked texture");
    TSKConfig.Settings.ImageTranslation.Value=false; UiImageTranslationService.Update();
    Check(multiple ? !graphic.CustomTextureOverride.ContainsKey(texture) : graphic.OverrideTexture==null,"Spine disable restores only our texture mapping");
    UiImageTranslationService.Cleanup(multiple ? future+450L*System.Diagnostics.Stopwatch.Frequency : future, multiple ? 64L : 0L);
    Check(replacement==null,multiple ? "idle timeout releases textures" : "memory limit releases idle textures");
    TSKConfig.Settings.ImageTranslation.Value=true;
}
checks += await PreloadTests.Run(Source,sourcePixels,translated);
checks += await TutorialTests.Run(args);
checks += await BannerTests.Run(args);
UiImageTranslationService.Shutdown();
Console.WriteLine($"PASS: {checks} image-service lifecycle assertions (Unity substitutes; game integration remains manual)");
