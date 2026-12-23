using System.Text.Json;
using TSKHook;

if (args.Length is < 1 or > 3) throw new ArgumentException("Pass translations/images/ui_images and optionally directories of source tutorial and banner sprites.");
var root = Path.GetFullPath(args[0]);
var manifest = UiImageManifest.Read(root);
var checks = 0;
void Check(bool value,string message) { checks++; if(!value) throw new Exception(message); }
void Reject(Action action,string message) {
 bool rejected=false;
 try { action(); } catch(InvalidDataException) { rejected=true; }
 Check(rejected,message);
}
Check(manifest.Sprites.Count >= 38,"Missing common sprite rules");
var cards = new[] { "1st_story_s", "2nd_story_s", "belong", "chara2", "charastory", "equip",
 "eventstory", "exchange", "finis", "mainstory", "maneuvers", "purchase", "quest_event",
 "quest_main", "search", "team" };
foreach (var name in cards)
 Check(manifest.Spine.Any(x=>x.Asset=="btn_"+name+"_SkeletonData"),"Missing navigation/chapter card: "+name);
var campaign = manifest.Spine.SingleOrDefault(x=>x.Asset=="btn_campaign_SkeletonData");
if (campaign != null)
 Check(campaign.Regions.Select(x=>x.Name).ToHashSet().SetEquals(new[]{"cmp_ribbon","cmp_ribbon_B"}),"Missing campaign ribbon variant");
var byName = manifest.Sprites.ToDictionary(x => x.Sprite, StringComparer.Ordinal);
var permanent = new[] { "btn_exchange_event_0001", "btn_exchange_gacha_0005",
    "btn_exchange_shop_2004", "btn_exchange_shop_2005", "btn_exchange_shop_2006",
    "btn_exchange_shop_2008", "btn_exchange_shop_2009",
    "m_gacha_0002", "m_gacha_0003", "m_gacha_0005", "m_gacha_0059" };
void CheckTab(string name)
{
    Check(byName.TryGetValue(name,out var rule) && rule.Width==240 && rule.Height==90,
        "Missing or mis-sized list tab: " + name);
}
foreach (var name in permanent) CheckTab(name);
var revision = manifest.Version.StartsWith("2026.12.23.",StringComparison.Ordinal) &&
    int.TryParse(manifest.Version.Split('.').Last(),out var patch) ? patch : 0;
if (revision >= 5)
{
    foreach (var name in new[] { "btn_exchange_shop_2007", "btn_exchange_shop_2010", "btn_exchange_shop_2011",
        "btn_exchange_gacha_0018", "btn_exchange_gacha_0019", "btn_exchange_gacha_0020",
        "btn_common_exchange_gacha_0021", "btn_common_exchange_gacha_0027" }) CheckTab(name);
    // This revision previously showed the knight title over the Sister icon.
    Check(byName["btn_exchange_shop_2007"].SourceRgbaSha256=="d18d4cdd18cd3ab0b66efa884b58e7c8c68cf31babd429ef2397dbc7021aea87" &&
        byName["btn_exchange_shop_2007"].Sha256=="b84f203998b1e262f4e7a846b825b10fbbbcbb105efed514a5eebdbecbb5eac4",
        "Star Knight art and title must be paired on 2007");
    Check(byName["btn_exchange_shop_2009"].SourceRgbaSha256=="9430f2d55eb513f11d3d8cccccebed4ff64216ebe23bd89e61d6b16ecd504d85" &&
        byName["btn_exchange_shop_2009"].Sha256=="60caa77e11dc6fc83de854bfc737ca6ce02b19f59b37a3fe3effa151add897a2",
        "Sister art and title must be paired on 2009");
    Check(campaign != null && byName.ContainsKey("icon_recommendation"), "Missing campaign or recommendation badge");
}
if (revision >= 6)
{
    Check(manifest.Tutorials.Count >= 129, "Cached tutorial pages are missing");
    Check(manifest.Tutorials.Any(x=>x.Sprite=="026_02" && x.Summary.Contains("DMM")), "Special mission purchase condition missing");
}
if (revision >= 7)
    Check(manifest.BannerCaptions.Count(x=>x.Placement==null) >= 18, "Missing home/quest banner captions");
if (revision >= 10)
{
    Check(manifest.Sprites.Count(x=>UiBannerCatalog.IsGachaLogo(x.Sprite))>=9,"Missing pool titles");
    Check(manifest.Sprites.Count(x=>UiBannerCatalog.IsTicketButton(x.Sprite))>=2 && byName.ContainsKey("item_0099001") &&
        byName.ContainsKey("gacha_special_favor") && byName.ContainsKey("recommended_window"),"Missing common shop or ticket labels");
}
if (revision >= 11)
    Check(manifest.BannerCaptions.Count(x=>x.Placement!=null)==6,"Missing recruit captions");
if (args.Length >= 2)
{
    foreach (var rule in manifest.Tutorials)
    {
        var path = Path.Combine(args[1],rule.Sprite+".png");
        var source = PngPixels.Decode(File.ReadAllBytes(path),1024,1024);
        Check(rule.Matches(source),"Local tutorial does not match: "+rule.Sprite);
    }
}
if (args.Length >= 3)
{
    foreach (var rule in manifest.BannerCaptions)
    {
        var path=Path.Combine(args[2],rule.Sprite+".png");
        var image=rule.Placement==null ? PngPixels.Decode(File.ReadAllBytes(path),300,110) :
            PngPixels.Decode(File.ReadAllBytes(path),1920,1080);
        Check(rule.Matches(image) && rule.Matches(image.Copy(true)), "Artwork digest mismatch: "+rule.Sprite);
        if (rule.CacheRgbaSha256!=null)
            Check(!(rule with {SourceRgbaSha256=rule.CacheRgbaSha256}).Matches(image),"Offline cache digest cannot substitute for game pixels");
    }
}
Check(byName.Keys.Where(n => n.StartsWith("m_gacha_") || n.StartsWith("m_common_gacha_")).All(permanent.Contains),
    "Rotating gacha posters use captions only");
Check(!manifest.Sprites.Any(x=>x.Sprite.StartsWith("m_event_") || x.Sprite.StartsWith("equip_") || x.Sprite.StartsWith("m_gacha_034")),"Limited banners or product art must be excluded");
Reject(()=>UiImageManifest.AssetPath(root,"../outside.png"),"Traversal accepted");
Reject(()=>UiImageManifest.AssetPath(root,Path.GetFullPath("outside.png")),"Absolute path accepted");
Reject(()=>UiImageManifest.AssetPath(root,"image.dll"),"Non-PNG file accepted");
var temporary = Path.Combine(Path.GetTempPath(),"TSKHook-UiImagePackage-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(temporary);
try {
 foreach(var file in Directory.GetFiles(root,"*.png")) File.Copy(file,Path.Combine(temporary,Path.GetFileName(file)));
 var path=Path.Combine(temporary,"manifest.json");
 void Write()=>File.WriteAllText(path,JsonSerializer.Serialize(manifest));
 Write(); Check(UiImageManifest.Read(temporary).HasSameRules(manifest),"Package roundtrip failed");
 var equivalent=UiImageManifest.Read(temporary);equivalent.Version="another-version";
 Check(manifest.HasSameRules(equivalent),"Version-only changes should retain live covers");
 var home=new UiBannerArtRule("m_other_99990001",new string('c',64),"活动");
 manifest.BannerCaptions.Add(home); Write();
 Check(!manifest.HasSameRules(equivalent) && UiImageManifest.Read(temporary).HasSameRules(manifest),"Banner caption change ignored");
 foreach (var invalid in new[] {home, home with {Sprite="btn_home"}, home with {Sprite="m_gacha_1000",Title="<b>文本"},
     home with {Sprite="m_event_1001",Title="a\nb"}, home with {Sprite="m_other_1002",SourceRgbaSha256="1234"},
     home with {Sprite="page_bg_0987_front"},home with {Sprite="m_other_8000",Placement="middle"},
     home with {Sprite="page_bg_0987_front",Placement="anything"},
     home with {Sprite="page_bg_0987_front",Placement="left",CacheRgbaSha256="bad"}})
 {
     manifest.BannerCaptions.Add(invalid); Write();
     Reject(()=>UiImageManifest.Read(temporary),"Unsafe or repeated banner accepted");
     manifest.BannerCaptions.RemoveAt(manifest.BannerCaptions.Count-1);
 }
 manifest.BannerCaptions.Remove(home); Write();
 equivalent.Sprites[0].Sha256=new string('0',64);
 Check(!manifest.HasSameRules(equivalent),"Changed image checksum must invalidate covers");
 equivalent=UiImageManifest.Read(temporary);equivalent.Spine[0].Regions[0].OffsetX++;
 Check(!manifest.HasSameRules(equivalent),"Changed Spine geometry must invalidate covers");
 var pixels = new RgbaPixels(1024,1024,new byte[1024*1024*4]);
 pixels.Bytes[450*4096+880+3]=255;
 var guide=new UiTutorialRule { Sprite="999_01",Title="教程",Summary="测试翻页",
     SourceRgbaSha256=pixels.Region(new(16,232,992,560,0)).CanonicalHash(),
     Labels=new() { new(180,300,240,100,"第一行\n第二行") } };
 Check(guide.Matches(pixels) && guide.Matches(pixels.Copy(true)),"Readback origin varies by GPU backend");
 pixels.Bytes[450*4096+880]=12;
 Check(!guide.Matches(pixels) && !guide.Matches(new(1,1,new byte[4])),"Different artwork accepted");
 manifest.Tutorials.Add(guide); Write(); equivalent=UiImageManifest.Read(temporary);
 Check(equivalent.HasSameRules(manifest),"Tutorial labels lost when reading");
 guide.Summary="更改说明"; Check(!equivalent.HasSameRules(manifest),"Caption changes must invalidate panels");
 manifest.Tutorials.Add(guide);Write();Reject(()=>UiImageManifest.Read(temporary),"Duplicate tutorial accepted"); manifest.Tutorials.RemoveAt(manifest.Tutorials.Count-1);
 var alternate = new UiTutorialRule { Sprite=guide.Sprite,Title="小游戏",Summary="另一组帮助页",
     SourceRgbaSha256=pixels.Region(new(16,232,992,560,0)).CanonicalHash() };
 manifest.Tutorials.Add(alternate); Write();
 Check(UiImageManifest.Read(temporary).Tutorials.Count(x=>x.Sprite==guide.Sprite)==2,"Different same-name page rejected");
 var validHashes=new[] {guide.SourceRgbaSha256,alternate.SourceRgbaSha256};
 Check(UiTutorialRule.Identify(pixels,validHashes)==alternate.SourceRgbaSha256 &&
     UiTutorialRule.Identify(pixels.Copy(true),validHashes)==alternate.SourceRgbaSha256,"Same-name page selection");
 Check(UiTutorialRule.Identify(pixels,new[] {alternate.SourceRgbaSha256,
     pixels.Region(new(16,232,992,560,0),true).CanonicalHash()})==null,"Ambiguous orientation accepted");
 manifest.Tutorials.RemoveAt(manifest.Tutorials.Count-1);
 guide.Title="<b>标题"; Write();Reject(()=>UiImageManifest.Read(temporary),"Markup accepted"); guide.Title="教程";
 guide.PosterTop=700;Write();Reject(()=>UiImageManifest.Read(temporary),"Poster and callout mixture accepted");guide.PosterTop=0;
 guide.Sprite="999_ab"; Write();Reject(()=>UiImageManifest.Read(temporary),"Unknown naming scheme accepted"); guide.Sprite="999_01";
 foreach (var bad in new [] {new UiTutorialLabel(220,336,200,44,"重叠"),new(int.MaxValue,600,99,17,"越界"),
    new(350,780,80,87,"遮挡关闭"),new(300,450,150,37,"未知样式","custom"),new(310,470,170,20,"第一行\n\n第三行")})
 {
     guide.Labels.Add(bad); Write(); Reject(()=>UiImageManifest.Read(temporary),"Unsafe placement accepted: "+bad);
     guide.Labels.RemoveAt(1);
 }
 manifest.Tutorials.RemoveAt(manifest.Tutorials.Count-1);
 manifest.Sprites[0].Width++; Write(); Reject(()=>UiImageManifest.Read(temporary),"Dimension mismatch accepted"); manifest.Sprites[0].Width--;
 manifest.Sprites.Add(manifest.Sprites[0]);Write();Reject(()=>UiImageManifest.Read(temporary),"Duplicate rule accepted");manifest.Sprites.RemoveAt(manifest.Sprites.Count-1);
 manifest.Spine[0].Regions[0].Degrees=45;Write();Reject(()=>UiImageManifest.Read(temporary),"Unsupported Spine rotation accepted");manifest.Spine[0].Regions[0].Degrees=0;
 manifest=UiImageManifest.Read(root);Write();
 var imagePath=Path.Combine(temporary,manifest.Sprites[0].File);var bytes=File.ReadAllBytes(imagePath);bytes[^1]^=1;File.WriteAllBytes(imagePath,bytes);
 Reject(()=>UiImageManifest.Read(temporary),"Tampered image accepted");
} finally { Directory.Delete(temporary,true); }
Console.WriteLine($"UI image package passed: {checks} checks, {manifest.Sprites.Count} sprites, {manifest.Spine.Count} Spine cards, {manifest.Spine.Sum(x=>x.Regions.Count)} guarded title regions, {manifest.Tutorials.Count} tutorial pages.");
