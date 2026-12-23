using TSKHook;
using UnityEngine;
using UnityEngine.UI;

internal static class BannerTests
{
    public static async Task<int> Run(string[] args)
    {
        var checks = 0;
        void Check(bool ok,string message) { checks++; if (!ok) throw new Exception(message); }
        var pixels = new RgbaPixels(300,110,new byte[300*110*4]);
        var digest = pixels.Region(new(10,10,280,90,0)).CanonicalHash();
        Sprite Art(string name,int w=300,int h=110) => new()
        {
            name=name, rect=new(0,0,w,h),
            texture=new Texture2D(w,h,TextureFormat.RGBA32,false,false) {name=name,Pixels=pixels}
        };
        Image Create(Sprite sprite,string name,params string[] parents)
        {
            var image=new Image {sprite=sprite};
            image.gameObject.name=name;
            var node=image.transform;
            foreach (var part in parents) node=node.parent=new GameObject {name=part}.transform;
            return image;
        }
        Image Home(Sprite sprite) => Create(sprite,"Banner","0","Content","Viewport","ListView","BannerView",
            "UICanvas","View","Home(Clone)");
        Image Quest(Sprite sprite) => Create(sprite,"banner","trigger","item0","Content","Viewport","ListView",
            "ListRoot","ListCanvas","QuestEventListView(Clone)");
        void Tick() => UiBannerCaptionService.BeforeRender();
        void Observe(Image image) => UiImageTranslationService.Notify(image);
        GameObject Panel(Image image) => image.transform.Children.SingleOrDefault(c => c!=null && c.activeSelf);
        Text Caption(Image image) => Panel(image)?.transform.Children.Single().GetComponent<Text>();
        async Task Wait(Func<bool> done)
        {
            for (var i=0;i<500;i++) { Tick(); if (done()) return; await Task.Delay(2); }
            throw new Exception("Banner did not update: "+string.Join(", ",Plugin.Global.Log.Warnings.TakeLast(3)));
        }

        var a = new UiBannerArtRule("m_gacha_0358",digest,"免费招募");
        var b = new UiBannerArtRule("m_event_7028",digest,"活动任务");
        var first=Art(a.Sprite);
        var second=Art(b.Sprite);
        TSKConfig.Settings.Script.Value=ChineseScript.Original;
        UiBannerCaptionService.Install(new[] {a,b}); Tick();
        var reads=UiTextureReadback.Reads;
        var wrong=Create(first,"Banner","0","Content","Viewport","ListView","BannerView","UICanvas","View","Other");
        var atlas=Home(Art(a.Sprite)); atlas.sprite.texture.name="atlas";
        var questWrong=Quest(Art(b.Sprite,300,111));
        Observe(wrong); Observe(atlas); Observe(questWrong); Tick();
        Check(reads==UiTextureReadback.Reads && Panel(wrong)==null && Panel(atlas)==null && Panel(questWrong)==null,
            "ignore unrelated list cells, atlases and wrong dimensions");

        var home=Home(first);
        var pending = new TaskCompletionSource<RgbaPixels>(TaskCreationOptions.RunContinuationsAsynchronously);
        UiTextureReadback.Next=pending.Task;
        Observe(home);
        UiRuntimeActivity.InBattle=true; Tick();
        UiRuntimeActivity.InBattle=false;
        Check(reads==UiTextureReadback.Reads,"defer verification during battle");
        UiTextureReadback.Busy=true; Tick();
        UiTextureReadback.Busy=false;
        Check(reads==UiTextureReadback.Reads,"yield to foreground readbacks");
        Tick();
        Check(++reads==UiTextureReadback.Reads && Panel(home)==null,"never draw unverified art");
        home.sprite=second;
        await Wait(()=>Panel(home)!=null);
        var panel=Panel(home);
        Check(++reads==UiTextureReadback.Reads && Caption(home).text==b.Title &&
            panel.GetComponent<RectTransform>().anchorMin.y==1,"carousel reserves the bottom for the date");
        Check(!Caption(home).raycastTarget && !Caption(home).supportRichText && !panel.GetComponent<Image>().raycastTarget,
            "transparent to input");
        pending.SetResult(pixels); Tick();
        Check(Panel(home)==panel && Caption(home).text==b.Title,"late completion is ignored on a recycled row");
        var quest=Quest(second);
        Observe(quest); Tick();
        Check(Caption(quest)?.text==b.Title && reads==UiTextureReadback.Reads &&
            Panel(quest).GetComponent<RectTransform>().anchorMin.y==0,"quest uses the bottom and shares verification");
        var newB=b with {Title="特别任务"};
        UiBannerCaptionService.Install(new[] {a,newB}); Tick();
        Check(Panel(home)==panel && Caption(home).text==newB.Title && Caption(quest).text==newB.Title &&
            reads==UiTextureReadback.Reads,"hot edit captions without verifying unchanged pixels twice");
        TSKConfig.Settings.Script.Value=ChineseScript.Traditional; Tick();
        Check(Caption(quest).text=="特別任務","script update");
        TSKConfig.Settings.Script.Value=ChineseScript.Original;
        var originalWarnings=Plugin.Global.Log.Warnings.Count;
        UiBannerCaptionService.Install(new[] {a,b with {SourceRgbaSha256=new string('1',64)}}); Tick();
        Check(Panel(home)==null && Panel(quest)==null,"immediately hide a superseded caption");
        await Wait(()=>Plugin.Global.Log.Warnings.Count>originalWarnings);
        Check(++reads==UiTextureReadback.Reads && Panel(home)==null && Panel(quest)==null &&
            Plugin.Global.Log.Warnings.Count==originalWarnings+1,"mismatching art fails closed with a single warning");
        UiBannerCaptionService.Install(new[] {a,b});
        await Wait(()=>Panel(quest)!=null && Panel(home)!=null);
        Check(++reads==UiTextureReadback.Reads,"a corrected hash resumes both captions");
        home.sprite=first;
        await Wait(()=>Caption(home)?.text==a.Title);
        home.sprite=second; Tick();
        Check(Caption(home)?.text==b.Title && UiTextureReadback.Reads==reads,"warm switch within a frame");
        home.sprite=Art("m_event_9999"); Tick();
        Check(Panel(home)==null && UiTextureReadback.Reads==reads,"unmapped home art cannot inherit a title");
        UiBannerCaptionService.Install(new[] {a}); Tick();
        Check(Panel(quest)==null,"removing a rule removes the live title");

        var gacha=Create(Art(a.Sprite,240,90),"Banner");
        var story=Create(second,"ButtonWrapper");
        var store=Create(Art("btn_exchange_event_0377",240,90),"SpriteView");
        Observe(gacha); Observe(story); Observe(store); Tick();
        Check(Caption(gacha)?.text=="列表"+a.Sprite && Caption(story)?.text=="列表"+b.Sprite &&
            Caption(store)?.text=="列表"+store.sprite.name && reads==UiTextureReadback.Reads,
            "response-based lists remain separate, including identical banner IDs");
        Check(Panel(store).GetComponent<RectTransform>().anchorMin.y==1 &&
            Panel(story).GetComponent<RectTransform>().anchorMin.y==0,"exchange deadline stays visible");
        gacha.enabled=false; Tick();
        Check(Panel(gacha)==null && Panel(story)!=null,"disabled row releases its own caption");
        var pack=Art("product_05303",260,170);
        var shelf=Create(pack,"ProductImage","Background","ProductListProductView(Clone)","ProductRoot",
            "ShopSuggestionProductRoot","Canvas","ShopTopView(Clone)");
        var detail=Create(pack,"ProductImage","Background","ProductListProductView(Clone)","ProductRoot",
            "ShopSuggestionProductRoot","Canvas","ShopDetailView(Clone)");
        var wordmark=Art("page_bg_0123_logo",534,246);
        var logo=Create(wordmark,"logo","EventLogoView","BackUICanvas","GachaTopView(Clone)");
        var other=Create(wordmark,"logo","EventLogoView","BackUICanvas","Other(Clone)");
        Observe(shelf); Observe(detail); Observe(logo); Observe(other); Tick();
        Check(Panel(shelf)!=null && Panel(detail)==null && Panel(shelf).GetComponent<RectTransform>().offsetMin.y>=0
            && Panel(shelf).GetComponent<RectTransform>().anchorMin.y==1 && Caption(shelf).fontSize>=15,
            "compact shop title only in the padded shelf, above the art and price");
        Check(Panel(logo)!=null && Panel(logo).GetComponent<RectTransform>().offsetMax.x<=262 &&
            Panel(other)==null,"caption fallback for a new wordmark stays left of interactive ticket buttons");
        var promo=Art("page_bg_0123_front",1920,1080);
        var frontPixels=new RgbaPixels(1920,1080,new byte[1920*1080*4]);
        var frontHash=frontPixels.Region(new(336,425,1184,370,0)).CanonicalHash();
        var offer=new UiBannerArtRule(promo.name,frontHash,"招募说明","middle");
        promo.texture.Pixels=frontPixels;
        Image Front(Sprite sprite) => Create(sprite,"Background_Front","BackgroundRoot","BackgroundCanvas","View","Gacha(Clone)");
        var front=Front(promo);
        var imitation=Create(promo,"Background_Front","BackgroundRoot","BackgroundCanvas","View","Shop(Clone)");
        var wrongSize=Front(Art(promo.name,300,110));
        UiBannerCaptionService.Install(new[]{a,offer});
        Observe(front); Observe(imitation); Observe(wrongSize);
        await Wait(()=>Panel(front)!=null);
        Check(Caption(front).text==offer.Title && Panel(imitation)==null && Panel(wrongSize)==null &&
            UiTextureReadback.Reads==++reads,"promotion requires its original verified layer, size and screen");
        var pos=Panel(front).GetComponent<RectTransform>();
        UiBannerCaptionService.Install(new[]{a,offer with {Placement="left",Title="更新说明"}}); Tick();
        Check(Panel(front).GetComponent<RectTransform>().offsetMax.x<pos.offsetMin.x &&
            Caption(front).text=="更新说明" && UiTextureReadback.Reads==reads,"replace position without another readback");
        front.sprite=Art("page_bg_0124_front",1920,1080); Tick();
        Check(Panel(front)==null && UiTextureReadback.Reads==reads,"new pool does not inherit the last offer");
        TSKConfig.Settings.BannerTitles.Value=false; Tick();
        Check(Panel(story)==null && Panel(store)==null && Panel(shelf)==null && Panel(logo)==null,"opt out removes existing titles");
        TSKConfig.Settings.BannerTitles.Value=true; Tick();
        if (args.Length!=0)
        {
            var catalog=UiImageManifest.Read(args[0]).BannerCaptions
                .Select(x=>x with {SourceRgbaSha256=x.Placement==null ? digest : frontHash}).ToArray();
            UiBannerCaptionService.Install(catalog);
            foreach (var item in catalog)
            {
                var image=item.Placement==null ? Home(Art(item.Sprite)) : Front(Art(item.Sprite,1920,1080));
                if (item.Placement!=null) image.sprite.texture.Pixels=frontPixels;
                Observe(image); await Wait(()=>Panel(image)!=null);
                Check(Caption(image).text==item.Title && Caption(image).preferredWidth<=(item.Placement==null ? 270 : 490),
                    "full title fits in the banner: "+item.Sprite);
                image.gameObject.activeInHierarchy=false; Tick();
            }
        }
        UiBannerCaptionService.Shutdown();
        return checks;
    }
}
