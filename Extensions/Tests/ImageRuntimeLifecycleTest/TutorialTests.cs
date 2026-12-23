using TSKHook;
using UnityEngine;
using UnityEngine.UI;

internal static class TutorialTests
{
    public static async Task<int> Run(string[] args)
    {
        var checks = 0;
        void Check(bool ok, string message) { checks++; if (!ok) throw new Exception(message); }
        var pixels = new RgbaPixels(1024,1024,new byte[1024*1024*4]);
        var digest = pixels.Region(new(16,232,992,560,0)).CanonicalHash();
        Sprite Page(string name) => new()
        {
            name=name, rect=new(0,0,1024,1024),
            texture=new Texture2D(1024,1024,TextureFormat.RGBA32,false,false) { name=name, Pixels=pixels }
        };
        UiTutorialRule Rule(string name,string title) => new()
        {
            Sprite=name, SourceRgbaSha256=digest, Title=title, Summary="两页图示",
            Labels=new() {new(26,280,265,63,"测试\n第二行","note")}
        };
        var first = Rule("026_01","任务");
        var second = Rule("026_02","特别任务");
        var p1=Page(first.Sprite);
        var p2=Page(second.Sprite);
        var p3=Page("026_03");
        var image=new Image { sprite=p1 };
        var node=image.gameObject;
        node.name="tutorialImage";
        var canvas=node.GetComponent<RectTransform>();
        var body = canvas.parent = new GameObject {name="Body"}.transform;
        var window = body.parent = new GameObject {name="Window"}.transform;
        var popup = window.parent = new GameObject {name="OtherPopup"}.transform;
        void Tick() => UiTutorialCaptionService.BeforeRender();
        GameObject Panel() => canvas.Children.SingleOrDefault(c => c != null && c.activeInHierarchy);
        List<GameObject> Labels() => Panel().transform.Children;
        Text Caption(GameObject box) => box.transform.Children.Single().GetComponent<Text>();
        async Task Wait(Func<bool> done)
        {
            for (var count=0;count<500;count++)
            {
                Tick();
                if (done()) return;
                await Task.Delay(2);
            }
            throw new Exception("Tutorial did not update: " + string.Join(", ", Plugin.Global.Log.Warnings.TakeLast(3)));
        }
        var reads=UiTextureReadback.Reads;
        UiTutorialCaptionService.Install(new[] {first,second});
        Tick();
        UiImageTranslationService.Notify(image); Tick();
        Check(reads==UiTextureReadback.Reads,"same sprite outside the popup");
        popup.gameObject.name="PopupSubTutorialView(Clone)";
        canvas.rect=new(0,0,600,330);
        UiImageTranslationService.Notify(image); Tick();
        Check(reads==UiTextureReadback.Reads,"diagram dimensions do not match");
        canvas.rect=new(0,0,1024,1024);
        var pending=new TaskCompletionSource<RgbaPixels>(TaskCreationOptions.RunContinuationsAsynchronously);
        UiTextureReadback.Next=pending.Task;
        UiRuntimeActivity.InBattle=true; Tick();
        Check(reads==UiTextureReadback.Reads,"no work while battling");
        UiRuntimeActivity.InBattle=false; Tick();
        Check(++reads==UiTextureReadback.Reads && Panel()==null,"do not draw while waiting for verification");
        image.sprite=p2;
        await Wait(() => Panel()!=null);
        var panel=Panel();
        Check(++reads==UiTextureReadback.Reads && panel.name.EndsWith("026_02"),"reused game image now displays page two");
        Check(Labels().Count==3 && Caption(Labels()[0]).text=="特别任务","title and instructions");
        Check(Labels().All(box=>!Caption(box).raycastTarget && !Caption(box).supportRichText &&
            !box.GetComponent<Image>().raycastTarget),"tutorial captions never intercept clicks");
        pending.SetResult(pixels); Tick();
        Check(Panel()==panel,"late page one ignored");
        UiTutorialCaptionService.Install(new[] { first, Rule(second.Sprite,second.Title) }); Tick();
        Check(Panel()==panel,"unchanged preview keeps the existing panel");
        UiTutorialCaptionService.Install(new[] {first,Rule(second.Sprite,"新任务")}); Tick();
        Check(Panel()!=null && Caption(Labels()[0]).text=="新任务" && UiTextureReadback.Reads==reads,
            "caption revision updates before next render and skips unchanged texture readback");
        TSKConfig.Settings.Script.Value=ChineseScript.Traditional; Tick();
        Check(Caption(Labels()[0]).text=="新任務","script changes take effect while open");
        TSKConfig.Settings.Script.Value=ChineseScript.Original;
        image.sprite=p1;
        await Wait(()=>Panel()?.name=="TSKHook.Tutorial.026_01");
        image.sprite=p2; Tick();
        Check(Panel()?.name=="TSKHook.Tutorial.026_02" && reads==UiTextureReadback.Reads,"warm navigation before next render");
        image.sprite=p3; Tick();
        Check(Panel()==null && reads==UiTextureReadback.Reads,"unknown page is untouched");
        var third=Rule("026_03","第三页");
        UiTutorialCaptionService.Install(new[] {first,second,third});
        await Wait(()=>Panel()!=null);
        Check(Panel().name.EndsWith("026_03") && ++reads==UiTextureReadback.Reads,"new translation arrives while viewing an unknown page");
        var mismatch=Rule(third.Sprite,third.Title);
        mismatch.SourceRgbaSha256=new string('1',64);
        var warnings=Plugin.Global.Log.Warnings.Count;
        UiTutorialCaptionService.Install(new[] {first,second,mismatch});
        await Wait(()=>Plugin.Global.Log.Warnings.Count>warnings);
        Check(Panel()==null && ++reads==UiTextureReadback.Reads,"changed source hash invalidates a verified page");
        image.sprite=p2; Tick();
        Check(Panel()!=null,"another verified page remains available");
        canvas.rect=new(0,0,1024,800);Tick();
        Check(Panel()==null,"remove labels on layout change");
        canvas.rect=new(0,0,1024,1024);Tick();
        Check(Panel()!=null,"wait for layout");
        node.activeInHierarchy=false; Tick();
        Check(Panel()==null,"no orphan labels when popup closes");
        node.activeInHierarchy=true; UiImageTranslationService.Notify(image); Tick();
        TSKConfig.Settings.TutorialLabels.Value=false; Tick();
        Check(Panel()==null,"tutorial opt-out");
        TSKConfig.Settings.TutorialLabels.Value=true;
        var variant=Rule("080_01","小游戏二");
        var other=Page(variant.Sprite);
        other.texture.Pixels=pixels.Copy(false);
        other.texture.Pixels.Bytes[(512*1024+390)*4+3]=255;
        variant.SourceRgbaSha256=other.texture.Pixels.Region(new(16,232,992,560,0)).CanonicalHash();
        UiTutorialCaptionService.Install(new[] { Rule("080_01","小游戏一"), variant }); Tick();
        image.sprite=other; UiImageTranslationService.Notify(image);
        await Wait(()=>Panel()!=null);
        Check(Caption(Labels()[0]).text=="小游戏二","choose correct variant among duplicate sprite names");
        image.sprite=Page("080_01"); Tick();
        await Wait(()=>Panel()!=null);
        Check(Caption(Labels()[0]).text=="小游戏一","same name, different texture");
        var shared=Labels().Last().GetComponent<Image>().sprite;
        Check(shared!=null && shared.texture.width==64,"shared caption background");
        UiTutorialCaptionService.Shutdown();
        Check(shared==null,"caption background released");
        if (args.Length != 0)
        {
            var pages=UiImageManifest.Read(args[0]).Tutorials;
            foreach (var page in pages)
            {
                // Only the coordinates and strings are required for this layout check.
                page.SourceRgbaSha256=digest;
                UiTutorialCaptionService.Install(new[] {page}); Tick();
                image.sprite=Page(page.Sprite); UiImageTranslationService.Notify(image);
                await Wait(()=>Panel()!=null);
                Check(Labels().Count==2+page.Labels.Count &&
                    Labels().All(b => b.activeInHierarchy && Caption(b).fontSize>=11),
                    "check labels for "+page.Sprite+": "+string.Join(", ", Labels().Where(b=>!b.activeInHierarchy ||
                    Caption(b).fontSize<11).Select(b=>Caption(b).text)));
            }
        }
        UiTutorialCaptionService.Shutdown();
        Check(Panel()==null,"tutorial shutdown");
        return checks;
    }
}
