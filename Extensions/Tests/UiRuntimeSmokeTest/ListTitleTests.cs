using System.Text.Json;
using TSKHook;

internal static class ListTitleTests
{
    public static int Run(List<string> failures)
    {
        int count = 0;
        void Check(bool ok,string name)
        {
            count++;
            if (!ok) failures.Add("list refresh: " + name);
        }
        const string stage = "第73任務 レゾフ中央広場静寂Ａ";
        const string title = "レゾフ中央広場静寂";
        const string product = "特別ギフト2026";
        const string mission = "ゲームにログインする";
        const string old = "第73号任务 雷佐夫 A";
        const string newer = "第73号任务 寂静的雷佐夫中央广场 A";
        var entries = new Dictionary<string,UiRuntimeTranslation>();
        void Add(string s,string t) => entries[s] = new(UiJsonTranslator.Sha256(s),t);
        Add(stage,old); Add(title,"雷佐夫"); Add(product,"特别礼物2026"); Add(mission,"登录游戏");
        var index = new UiTranslationIndex(entries);
        static object Stages(params string[] names) => new { result = new {
            contents_list = new[] {new { quest_list = new[] {new { quest_name = title,
                stage_list = names.Select(x=>new {stage_name=x}).ToArray() }} }} } };
        UiListTitles Read(string api,object rows, ChineseScript script=ChineseScript.Original)
        {
            var json = JsonSerializer.Serialize(rows);
            UiListTitles titles = null;
            UiJsonTranslator.TryTranslate(api,json,index,out var baseline,out var n,out var f,script);
            UiJsonTranslator.TryTranslate(api,json,index,out var actual,out var n2,out var f2,script,
                publishTitles: t=> titles=t);
            Check(actual == baseline && n == n2 && f == f2,"no JSON or count changes for "+api);
            return titles;
        }
        foreach (var api in new[] {"MainStageList","PatrolQuestList","PracticeQuestList"})
        {
            var t = Read(api,Stages(stage,stage));
            Check(t?.Kind == UiListKind.Quest && t.TryRecover(old,out var name,out var jp) &&
                name=="Detail" && jp==stage,"stage scope including repeated original "+api);
            Check(t.TryRecover("雷佐夫",out var node,out var text) && node=="ChapterTitleText" && text==title,"chapter scope");
            Check(!t.TryRecover(old+" ",out _,out _) && !t.TryRecover(null,out _,out _),"match full title only");
        }
        var shop = Read("ShopList",new {result = new {shop_list = new[] {new {product_list = new[] {
            new {product_name=product,product_detail=mission} }}}}});
        Check(shop.Kind==UiListKind.Exchange && shop.TryRecover("特别礼物2026",out var n,out var jpShop) &&
            n == "ProductNameValueText" && jpShop == product && !shop.TryRecover("登录游戏",out _,out _),
            "exchange title only, no descriptions");
        var missions = Read("MissionList",new {result = new {mission_tab_list = new[] {new {mission_list =
            new[] {new {mission_name=mission}}}}}});
        Check(missions.Kind==UiListKind.Mission && missions.TryRecover("登录游戏",out var target,out var original) &&
            target == "missionName" && original==mission,"mission name only");
        Check(Read("BattleEnd",Stages(stage))==null && Read("Profile",Stages(stage))==null,"unrelated responses ignored");
        var other = Read("MainStageList",new { result=new {user_data=new {stage_name=stage},
            other=new {stage_name=stage},comment=stage }});
        Check(!other.TryRecover(old,out _,out _),"unrelated fields ignored");
        var titles = Read("MainStageList",Stages(stage));
        titles.TryRecover(old,out _,out var recovered);
        var state = new RenderedTextState();
        string Lookup(string s) => index.TryGetRenderedText(s,out var v) ? v : null;
        Check(state.NeedsSource(old) && !state.Resolve(old,1,true,0,Lookup,out var output,recovered)
              && output==old && !state.NeedsSource(old),"remember original without extra setter");
        Add(stage,newer); index=new UiTranslationIndex(entries);
        Check(state.Resolve(old,2,true,0,Lookup,out output) && output==newer,"refresh while visible");
        Check(state.Resolve(newer,3,false,0,Lookup,out output) && output==stage,"restore Japanese on disable");
        Check(state.Resolve(stage,4,true,0,Lookup,out output) && output==newer,"reenable");
        Check(state.NeedsSource("另一行") && !state.Resolve("另一行",5,true,0,Lookup,out output) &&
            output=="另一行" && !state.Resolve("另一行",6,false,0,Lookup,out _),"row recycling clears title");
        Add(stage,old); Add("別の場所",old);
        index=new UiTranslationIndex(entries);
        Check(!Read("MainStageList",Stages(stage,"別の場所",stage)).TryRecover(old,out _,out _),
            "different originals do not share translation");
        Check(!Read("MainStageList",Stages(stage,old)).TryRecover(old,out _,out _),
            "untranslated title colliding with a translation");
        Add("別の場所","後方"); Add(stage,"后方"); index=new UiTranslationIndex(entries);
        Check(!Read("MainStageList",Stages(stage,"別の場所"),ChineseScript.Simplified)
            .TryRecover("后方",out _,out _),"collision after script conversion");
        Add(stage,old);
        entries["other"] = new(UiJsonTranslator.Sha256(stage),"另一处",true);
        index = new UiTranslationIndex(entries);
        Check(!Read("MainStageList",Stages(stage)).TryRecover(old,out _,out _),"rendered ambiguity blocks recovery");
        entries.Remove("other"); Add("別の場所","<b>另一个地方</b>"); index = new UiTranslationIndex(entries);
        Check(!Read("MainStageList",Stages("別の場所")).TryRecover("<b>另一个地方</b>",out _,out _),
            "no markup");
        Check(!Read("MainStageList",Stages(Enumerable.Repeat(stage,UiListTitles.MaximumRows+1).ToArray()))
            .TryRecover(old,out _,out _),"oversize response cannot leave a partial table");
        return count;
    }
}
