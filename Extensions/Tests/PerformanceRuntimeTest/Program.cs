using System.Diagnostics;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using TSKHook;

var checks = 0;
void Check(bool value,string message) { checks++; if (!value) throw new Exception(message); }
int skipped = 0, fallbackLoads = 0;
string Broken() => throw new InvalidDataException();
string Bundled() { fallbackLoads++; return "bundled"; }
void Skipped(Exception _) => skipped++;
Check(UiResourceLoader.Select<string>(() => "preview",Broken,Bundled,true,Skipped) == "preview" &&
    skipped == 0 && fallbackLoads == 0,"startup does not load other channels before preview");
Check(UiResourceLoader.Select<string>(Broken,() => "installed",Bundled,true,Skipped) == "installed" &&
    skipped == 1 && fallbackLoads == 0,"broken preview falls back to installed package at startup");
Check(UiResourceLoader.Select<string>(Broken,Broken,Bundled,true,Skipped) == "bundled" &&
    skipped == 3 && fallbackLoads == 1,"bundled resource is the last startup fallback");
Check(UiResourceLoader.Select<string>(null,() => null,Bundled,false,Skipped) == "bundled",
    "without a managed package the local resource is still valid");
try { UiResourceLoader.Select<string>(Broken,() => "installed",Bundled,false,Skipped); Check(false,"broken hot reload accepted"); }
catch (InvalidDataException) { Check(skipped == 3 && fallbackLoads == 2,"broken hot reload cannot publish a fallback"); }

var titleHash = UiJsonTranslator.Sha256("星の物語");
var banners = new UiTranslationIndex(new Dictionary<string,UiRuntimeTranslation>
{
    ["misc:StoryEventList:quest_id=12:quest_name"] = new(titleHash,"星之物语"),
    ["unrelated"] = new(titleHash,"其他名字"),
    ["gacha"] = new(UiJsonTranslator.Sha256("限定ガチャ"),"限定招募")
});
const string storyPayload = """
{"result":{"event_list":[{"quest_id":12,"banner_id":2041,"quest_name":"星の物語"},
                         {"quest_id":13,"banner_id":2042,"quest_name":"星の物語"},
                         {"quest_id":14,"banner_id":2042,"quest_name":"限定ガチャ"},
                         {"quest_id":15,"banner_id":2043,"quest_name":"未翻訳"}]}}
""";
UiBannerCatalog published = null;
UiJsonTranslator.TryTranslate("StoryEventList",storyPayload,banners,out _,out _,out _,publishBanners: result => published = result);
Check(published.Kind == UiBannerKind.Event && published.Resolve("m_event_2041",banners,0) == "星之物语","exact event identity beats ambiguous hash");
Check(published.Resolve("m_event_2041",banners,ChineseScript.Traditional) == "星之物語","banner follows script settings");
Check(published.Resolve("m_event_2042",banners,0) == null,"same art and different titles cannot select a label");
Check(published.Resolve("m_event_2043",banners,0) == null,"unknown event does not cover artwork");
Check(published.Resolve("m_event_2041",UiTranslationIndex.Empty,0) == null,"hot reload never reuses removed title");
const string gachaPayload = """
{"result":{"gacha_list":[{"banner_id":"m_gacha_0001","gacha_name":"限定ガチャ"},
                         {"banner_id":"m_common_gacha_0002","gacha_name":"限定ガチャ"},
                         {"banner_id":"m_event_2041","gacha_name":"限定ガチャ"}]}}
""";
UiJsonTranslator.TryTranslate("GachaList",gachaPayload,banners,out _,out _,out _,publishBanners: result => published = result);
Check(published.Kind == UiBannerKind.Gacha && published.Resolve("m_gacha_0001",banners,0) == "限定招募" &&
    published.Resolve("m_common_gacha_0002",banners,0) == "限定招募","gacha IDs keep leading zeros");
Check(published.Resolve("m_event_2041",banners,0) == null && UiBannerCatalog.Classify("m_gacha_0001_clone") == UiBannerKind.Unknown,
    "caption rules reject unrelated sprites and suffixes");
const string shopPayload = """
{"result":{"shop_list":[{"shop_id":2260,"banner_id":"btn_exchange_event_15004","shop_name":"星の物語"},
                         {"shop_id":2261,"banner_id":"btn_common_exchange_gacha_0021","shop_name":"限定ガチャ"},
                         {"shop_id":2262,"banner_id":"btn_exchange_shop_1014","shop_name":"限定ガチャ"},
                         {"shop_id":2263,"banner_id":"btn_exchange_gacha_123","shop_name":"限定ガチャ"},
                         {"shop_id":2264,"banner_id":"btn_exchange_gacha_123","shop_name":"星の物語"}]}}
""";
var shops = new UiTranslationIndex(new Dictionary<string,UiRuntimeTranslation>
{
    ["misc:ShopList:shop_id=2260:shop_name"] = new(titleHash,"星之物语兑换所"),
    ["other"] = new(titleHash,"其他名字"),
    ["gacha"] = new(UiJsonTranslator.Sha256("限定ガチャ"),"招募积分兑换所")
});
UiJsonTranslator.TryTranslate("ShopList",shopPayload,shops,out _,out _,out _,publishBanners: result => published = result);
Check(published.Kind == UiBannerKind.Exchange &&
    published.Resolve("btn_exchange_event_15004",shops,0) == "星之物语兑换所" &&
    published.Resolve("btn_exchange_event_2260",shops,0) == null,"shop ID cannot substitute for banner ID");
Check(published.Resolve("btn_common_exchange_gacha_0021",shops,0) == "招募积分兑换所" &&
    published.Resolve("btn_exchange_shop_1014",shops,0) == null,"exchange captions ignore store purchase tabs");
Check(published.Resolve("btn_exchange_gacha_123",shops,0) == null,"ambiguous shop artwork remains unlabelled");
Check(new[]{null,"","btn_exchange_event_","m_event_42x","m_gacha_１","m_event_12345678901","m_gacha_-2"}
    .All(n => UiBannerCatalog.Classify(n) == UiBannerKind.Unknown),"only short numeric sprite IDs are admitted");
UiJsonTranslator.TryTranslate("HomeData",gachaPayload,banners,out _,out _,out _,publishBanners: _ => throw new Exception("Unrelated API replaced banner titles"));
const string carouselPayload = """
{"result":{"banner_list":[{"file_name":"m_event_0032"},{"file_name":"m_event_0032"},{"file_name":"m_gacha_0017"},
                 {"file_name":"m_other_1111.png"},{"file_name":"../m_event_0012"},{"file_name":"m_event_２０４２"}]}}
""";
UiJsonTranslator.TryTranslate("HomeData",carouselPayload,banners,out _,out _,out _,publishBanners: result=>published=result);
Check(published.Kind==UiBannerKind.Home && published.Sprites.SequenceEqual(new[]{"m_event_0032","m_gacha_0017"}) &&
    published.Resolve("m_event_0032",banners,0)==null,"home names select known local banners without assuming a title");
const string offers = """
{"result":{"suggestion_product_list":[{"product_id":108,"illust_id":"05203","product_name":"限定ガチャ"},
    {"product_id":109,"illust_id":"product_05303","product_name":"限定ガチャ"},
    {"product_id":110,"illust_id":"../product_00000","product_name":"限定ガチャ"}]}}
""";
UiJsonTranslator.TryTranslate("ShopTop",offers,banners,out _,out _,out _,publishBanners: result=>published=result);
Check(published.Kind==UiBannerKind.Product && published.Sprites.Count()==2 && published.Resolve("product_05203",banners,0)=="限定招募" &&
    published.Resolve("product_05303",banners,0)=="限定招募" && published.Resolve("product_00108",banners,0)==null,
    "shop suggestions use only exact illustration IDs");
const string longOffer = "3.5周年前夜祭纪念Sister礼包【Xmas维纳斯】";
var offerTitles = new UiTranslationIndex(new Dictionary<string,UiRuntimeTranslation>
{
    ["gift"] = new(UiJsonTranslator.Sha256("限定ガチャ"),longOffer)
});
Check(published.Resolve("product_05303",offerTitles,0)=="圣诞维纳斯·Sister礼包",
    "compact variant on the recommendation shelf");
Check(published.Resolve("product_05303",offerTitles,ChineseScript.Traditional)=="聖誕維納斯·Sister禮包",
    "compact variant follows Chinese script");
const string recruitTitles = """
{"result":{"gacha_list":[{"banner_id":"m_gacha_9999","bg_id":"page_bg_0358","gacha_name":"限定ガチャ"},
    {"bg_id":"page_common_bg_0021","gacha_name":"限定ガチャ"},{"bg_id":"../page_bg_0358","gacha_name":"限定ガチャ"}]}}
""";
UiJsonTranslator.TryTranslate("GachaList",recruitTitles,banners,out _,out _,out _,publishBanners: result=>published=result);
Check(published.Sprites.Count()==3 && published.Resolve("page_common_bg_0021_logo",banners,0)=="限定招募" &&
    published.Resolve("page_bg_0358_logo",banners,0)=="限定招募" && published.Resolve("page_bg_9999_logo",banners,0)==null,
    "large title uses bg_id, never a number inferred from banner_id");
Check(published.Resolve("page_bg_0358_logo",offerTitles,0)==longOffer,"don't shorten names away from the compact shelf");
Check(UiBannerCatalog.IsTicketButton("btn_pickup_ticket_0036033") &&
    !UiBannerCatalog.IsTicketButton("btn_pickup_ticket_00360/3") && !UiBannerCatalog.IsTicketButton("btn_pickup_ticket_0011") &&
    !UiBannerCatalog.IsGachaFront("page_bg_0358_logo") && UiBannerCatalog.IsGachaFront("page_common_bg_0021_front") &&
    !UiBannerCatalog.IsGachaFront("page_bg_０３５８_front"),"only exact numeric artwork keys");
UiJsonTranslator.TryTranslate("GachaList","{}",banners,out _,out _,out _,publishBanners: result => published = result);
Check(published.Resolve("m_gacha_0001",banners,0) == null,"new empty response drops preceding list");
UiTranslationIndex Index(string value) => new(new Dictionary<string,UiRuntimeTranslation>
{
    ["menu"] = new(UiJsonTranslator.Sha256("メニュー"),value,true),
    ["template"] = new(UiJsonTranslator.Sha256("残り{0}回"),"剩余{0}次",true,"残り{0}回"),
    ["protected"] = new(UiJsonTranslator.Sha256("挑戦回数"),"挑战次数",true)
});
var index = Index("菜单");
var cache = new RenderedTextCache(index,8);
Check(cache.TryTranslate("メニュー",ChineseScript.Original,out var value,out var hit) && value == "菜单" && !hit,"first translation");
Check(cache.TryTranslate("メニュー",ChineseScript.Original,out value,out hit) && hit,"positive cache");
Check(!cache.TryTranslate("未知の語",ChineseScript.Original,out _,out hit) && !hit,"first miss");
Check(!cache.TryTranslate("未知の語",ChineseScript.Original,out _,out hit) && hit,"negative cache");
Check(cache.TryTranslate("メニュー",ChineseScript.Traditional,out value,out hit) && value == "菜單" && !hit,"script is part of cache identity");
Check(!cache.TryTranslate("挑戦回数",ChineseScript.Original,out _,out _),"control identifier remains protected");
Check(!cache.TryTranslate(" 挑戦回数\n",ChineseScript.Original,out _,out _),"padded control identifier remains protected");
Check(cache.TryTranslate("　メニュー\r\n",ChineseScript.Original,out value,out _) && value == "　菜单\r\n","preserve TMP padding around an exact label");
var padded = new UiTranslationIndex(new Dictionary<string,UiRuntimeTranslation>
{
    ["short"] = new(UiJsonTranslator.Sha256("メニュー"),"菜单",true),
    ["explicit"] = new(UiJsonTranslator.Sha256("メニュー\n"),"主菜单\n",true),
    ["a"] = new(UiJsonTranslator.Sha256("メニュー "), "入口",true),
    ["b"] = new(UiJsonTranslator.Sha256("メニュー "), "目录",true)
});
Check(padded.TryGetRenderedText("メニュー\n",out value) && value == "主菜单\n","authored padded text wins");
Check(!padded.TryGetRenderedText("メニュー ",out _),"ambiguous padded rows never fall back");
Check(!padded.TryGetRenderedText("主メニュー\n",out _),"never translate a substring inside a padded label");
for (var i = 0; i < 100; i++) cache.TryTranslate("残り"+i+"回",ChineseScript.Original,out _,out _);
Check(cache.Count == 8,"dynamic text cannot grow cache beyond capacity");
var count = cache.Count;
for (var i = 0; i < 100; i++) cache.TryTranslate(i.ToString(),ChineseScript.Original,out _,out _);
Check(cache.Count == count,"damage numbers do not evict shared translations");
cache.TryTranslate("メニュー",ChineseScript.Original,out _,out hit);
Check(!hit,"oldest entries evicted");
var fresh = new RenderedTextCache(Index("新菜单"));
Check(fresh.TryTranslate("メニュー",ChineseScript.Original,out value,out hit) && value == "新菜单" && !hit,"new package does not inherit old results");

var state = new RenderedTextState();
var calls = 0;
Func<string,string> translate = source => { calls++; return source == "メニュー" ? "菜单" : null; };
Check(state.Resolve("メニュー",1,true,ChineseScript.Original,translate,out value) && value == "菜单","component first write");
Check(!state.Resolve("菜单",1,true,ChineseScript.Original,translate,out _) && calls == 1,"unchanged final value bypasses lookup");
Check(state.Resolve("菜单",1,false,ChineseScript.Original,translate,out value) && value == "メニュー","turning off restores original");
Check(state.Resolve(value,1,true,ChineseScript.Original,translate,out value) && value == "菜单","turning on uses retained original");
Check(state.Resolve(value,2,true,ChineseScript.Original,s => s == "メニュー" ? "新菜单" : null,out value) && value == "新菜单","reload translates original, not old Chinese output");
Check(state.Resolve(value,2,true,ChineseScript.Traditional,s => s == "メニュー" ? "新菜單" : null,out value) && value == "新菜單","script change refreshes rendered text");
Check(!state.Resolve("戦闘中",2,true,ChineseScript.Traditional,translate,out value) && value == "戦闘中","external/native field change replaces stored original");
Check(!state.Resolve(value,2,false,ChineseScript.Traditional,translate,out value) && value == "戦闘中","disable cannot restore obsolete component content");
var missed = new RenderedTextState(); var misses = 0;
Func<string,string> noTranslation = _ => { misses++; return null; };
missed.Resolve("未翻訳",1,true,0,noTranslation,out _);
missed.Resolve("未翻訳",1,true,0,noTranslation,out _);
Check(misses == 1,"component caches misses too");
Check(missed.Resolve("未翻訳",2,true,0,_ => "新译文",out value) && value == "新译文","package invalidation retries previous miss");

var queue = new BoundedWorkQueue<int,string>(2);
Check(queue.Enqueue(1,"old") && queue.Enqueue(1,"latest") && queue.Count == 1,"deduplicate pooled component notifications");
Check(queue.Enqueue(2,"second") && !queue.Enqueue(3,"overflow"),"bounded queue backpressure");
Check(queue.TryDequeue(out value) && value == "latest","process latest assignment");
queue.Enqueue(1,"retry");
Check(queue.TryDequeue(out value) && value == "second","pending work retry cannot starve other components");
queue.Clear(); Check(queue.Count == 0 && !queue.TryDequeue(out _),"package invalidation cancels queued objects");

var pixels = new RgbaPixels(2,2,new byte[] {1,2,3,255, 4,5,6,255, 7,8,9,255, 10,11,12,0});
var canonical = new byte[] {7,8,9,255, 0,0,0,0, 1,2,3,255, 4,5,6,255};
Check(pixels.CanonicalHash() == Convert.ToHexString(SHA256.HashData(canonical)).ToLowerInvariant(),"canonical hash is top-down and ignores hidden transparent RGB");
var quad = new[] { new Vector2(0,0),new Vector2(2,0),new Vector2(2,2),new Vector2(0,2) };
var uv = new[] { new Vector2(0,0),new Vector2(1,0),new Vector2(1,1),new Vector2(0,1) };
var triangles = new ushort[] {0,1,2,2,3,0};
Check(pixels.Sprite(2,2,quad,uv,triangles,1,Vector2.Zero).Bytes.SequenceEqual(pixels.Bytes),"sprite mesh extraction preserves all four corner pixels");
Check(pixels.Copy(true).Sprite(2,2,quad,uv,triangles,1,Vector2.Zero,true).Bytes.SequenceEqual(pixels.Bytes),"opposite GPU row origin normalizes by source hash");
var triangle = pixels.Sprite(2,2,quad,uv,new ushort[] {0,1,2},1,Vector2.Zero);
Check(triangle.Bytes[11] == 0 && triangle.Bytes[3] == 255,"tight sprite mesh leaves non-triangle pixels transparent");
var rotated = pixels.Region(new(0,0,2,2,90));
Check(rotated.Bytes.SequenceEqual(new byte[] {4,5,6,255, 10,11,12,0, 1,2,3,255, 7,8,9,255}),"90 degree Spine unpack orientation");
Check(pixels.Copy(true).Region(new(0,0,2,2,90),true).Bytes.SequenceEqual(rotated.Bytes),"flipped GPU readback of rotated region");
foreach (var degrees in new[] {0,90})
{
    var atlas = new RgbaPixels(6,6,Enumerable.Repeat((byte)90,6*6*4).ToArray());
    var region = new PixelRegion(2,2,2,2,degrees);
    atlas.Patch(region,pixels);
    Check(atlas.Region(region).Bytes.SequenceEqual(pixels.Bytes),$"Spine patch/unpack {degrees} retains replacement geometry");
    Check(atlas.Bytes.AsSpan(0,4).SequenceEqual(new byte[] {90,90,90,90}),"non-title atlas art unchanged");
    Check(atlas.Bytes.AsSpan((2*6+1)*4,4).SequenceEqual(atlas.Bytes.AsSpan((2*6+2)*4,4)),"one-pixel edge extrusion refreshed");
    var small = new RgbaPixels(3, 2, Enumerable.Range(0, 24).Select(i => (byte)i).ToArray());
    var edge = new PixelRegion(0, 0, small.Width, small.Height, degrees);
    var copy = new RgbaPixels(5, 6, new byte[5*6*4]);
    copy.Patch(edge, small);
    Check(copy.Region(edge).Bytes.SequenceEqual(small.Bytes) &&
        copy.Copy(true).Region(edge, true).Bytes.SequenceEqual(small.Bytes),
        $"asymmetric {degrees} degree region at atlas edge survives either GPU row order");
}
if (args.Length >= 1)
{
    var package = PreparedImagePackage.Load(args[0]);
    var files = package.Manifest.Sprites.Select(x => x.File)
        .Concat(package.Manifest.Spine.SelectMany(x => x.Regions.Select(r => r.File))).ToHashSet(StringComparer.Ordinal);
    Check(files.Count >= 72 && files.SetEquals(package.Pixels.Keys),"all declared image assets decode exactly once");
    if (args.Length >= 2)
    {
        var oracle = JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(args[1]));
        foreach (var pair in package.Pixels)
            Check(Convert.ToHexString(SHA256.HashData(pair.Value.Bytes)).ToLowerInvariant() == oracle[pair.Key],"independent Pillow pixel parity: " + pair.Key);
    }
}
cache = new RenderedTextCache(index);
cache.TryTranslate("メニュー",0,out _,out _);
for (var i = 0; i < 500; i++) cache.TryTranslate("メニュー",0,out _,out _);
var before = GC.GetAllocatedBytesForCurrentThread();
for (var i = 0; i < 10000; i++) cache.TryTranslate("メニュー",0,out _,out _);
Check(GC.GetAllocatedBytesForCurrentThread()-before == 0,"warm shared lookups allocate no managed bytes");
Console.WriteLine($"PASS: {checks} performance/runtime regression assertions (no Unity performance claim)");
