using System.Text.Json;
using TSKHook;

internal static class StaticUiRuntimeTests
{
    internal static int Run(List<string> failures)
    {
        var count = 0;
        void Check(bool value, string message) { count++; if (!value) failures.Add(message); }
        void Reject(Action action, string message)
        {
            try { action(); Check(false, message); }
            catch (ArgumentException) { Check(true, message); }
            catch (InvalidDataException) { Check(true, message); }
        }
        var menu = "メニュー";
        var index = new UiTranslationIndex(new Dictionary<string, UiRuntimeTranslation>
        {
            ["static-ui:menu"] = new(UiJsonTranslator.Sha256(menu), "菜单", true),
            ["static-ui:remaining"] = new(UiJsonTranslator.Sha256("残り{0}回"), "剩余{0}次", true, "残り{0}回"),
            ["static-ui:recovery"] = new(UiJsonTranslator.Sha256("スタミナが {0} 回復します。必要数: {1} 個"),
                "恢复 {0} 点体力。需要: {1} 个", true, "スタミナが {0} 回復します。必要数: {1} 個"),
            ["static-ui:date"] = new(UiJsonTranslator.Sha256("{0}まで"), "截至{0}", true, "{0}まで"),
            ["static-ui:range"] = new(UiJsonTranslator.Sha256("{0}～{1}まで"), "{0}至{1}", true, "{0}～{1}まで")
        });
        Check(UiRenderedTextTranslator.TryTranslate(menu, index, out var output) && output == "菜单", "static UI exact rendered lookup");
        Check(!UiRenderedTextTranslator.TryTranslate("属性", new UiTranslationIndex(new Dictionary<string, UiRuntimeTranslation>
        { ["noop"] = new(UiJsonTranslator.Sha256("属性"), "属性", true) }), out _), "identical display values must not dirty TMP meshes repeatedly");
        Check(!index.TryGet("static-ui:menu", UiJsonTranslator.Sha256(menu), out _, out _), "rendered-only rows cannot be used through JSON exact lookup");
        var json = "{\"result\":{\"label\":\"メニュー\"}}";
        Check(!UiJsonTranslator.TryTranslate("HomeData", json, index, out var unchanged, out _, out _) && unchanged == json,
            "rendered-only source hash must never rewrite a network response");
        Check(UiRenderedTextTranslator.TryTranslate("スタミナが 240 回復します。必要数: 80 個", index, out output) &&
            output == "恢复 240 点体力。需要: 80 个", "UI template preserves current numeric quantities rather than captured values");
        Check(UiRenderedTextTranslator.TryTranslate("2026/11/01 23:59まで", index, out output) && output == "截至2026/11/01 23:59",
            "date template preserves complete date and time");
        Check(UiRenderedTextTranslator.TryTranslate("2026/12/21～2027/01/31  23:59まで", index, out output) &&
            output == "2026/12/21至2027/01/31  23:59", "event ranges must not use the single deadline template");
        Check(!UiRenderedTextTranslator.TryTranslate("プレイヤー名まで", index, out _), "numeric template cannot capture user names or free text");
        Check(!UiRenderedTextTranslator.TryTranslate("スタミナが <b>120</b> 回復します。必要数: 40 個", index, out _),
            "numeric template cannot capture rich text");
        var repeated = new UiTextFormatPattern("残り{0}/{0}回", "剩余{0}/{0}次");
        Check(repeated.TryTranslate("残り2/2回", out output) && output == "剩余2/2次" && !repeated.TryTranslate("残り2/3回", out _),
            "repeated placeholders must carry the same value");
        Reject(() => new UiTextFormatPattern("残り{0}回", "剩余{1}次"), "missing template token rejected");
        Reject(() => new UiTextFormatPattern("{0}", "{0}"), "whole-value wildcard rejected");
        Reject(() => new UiTextFormatPattern("残り{4}回", "剩余{4}次"), "unsupported template token rejected");
        var ambiguous = new UiTranslationIndex(new Dictionary<string, UiRuntimeTranslation>
        {
            ["a"] = new("a", "剩余{0}次", true, "残り{0}回"),
            ["b"] = new("b", "尚有{0}次", true, "残り{0}回")
        });
        Check(!UiRenderedTextTranslator.TryTranslate("残り12回", ambiguous, out _), "conflicting template output fails closed");
        Check(UiRenderedTextTranslator.TryTranslate("　２０２６/１２/２３～２０２７/０１/３１まで\r\n", index, out output) &&
            output == "　２０２６/１２/２３至２０２７/０１/３１\r\n", "digit-leading templates also preserve TMP padding");
        var crowded = Enumerable.Range(0, UiTranslationIndex.MaximumTemplateCount).ToDictionary(
            i => i.ToString(), i => new UiRuntimeTranslation(i.ToString(), "第{0}页 " + i, true, "{0}ページ " + i));
        Check(new UiTranslationIndex(crowded).TryGetRenderedText("７ページ 127", out output) && output == "第７页 127",
            "the last template in a full index can match a full-width digit");
        crowded.Add("overflow", new("extra", "第{0}页", true, "{0}ページ"));
        Reject(() => new UiTranslationIndex(crowded), "unbounded templates are rejected");
        var collision = new UiTranslationIndex(new Dictionary<string, UiRuntimeTranslation>
        {
            ["general"] = new("a", "{0}日后{1}次", true, "{0}日後{1}回"),
            ["one"] = new("b", "明天{0}次", true, "1日後{0}回")
        });
        Check(!collision.TryGetRenderedText("1日後2回", out _), "a leading literal digit and placeholder must collide");
        Check(collision.TryGetRenderedText("2日後3回", out output) && output == "2日后3次", "other days remain unambiguous");
        UiLocalLabels Labels(string text) => UiLocalLabels.Parse(System.Text.Encoding.UTF8.GetBytes(text));
        var labels = Labels("{\"菜单\":\"主菜单\",\"主菜单\":\"不应连锁\",\"残り７回\":\"尚有７次\",\"未設定\":\"未设置\"}");
        var local = new RenderedTextCache(index, labels: labels);
        Check(local.TryTranslate(" メニュー\n",0,out output,out _) && output==" 主菜单\n",
            "local display correction after package lookup preserves whitespace");
        Check(local.TryTranslate("菜单",0,out output,out _) && output=="主菜单","a Chinese input is corrected just once");
        Check(local.TryTranslate("残り７回",0,out output,out _) && output=="尚有７次","exact override beats a numeric template");
        Check(local.TryTranslate("残り８回",0,out output,out _) && output=="剩余８次","other template matches unaffected");
        Check(local.TryTranslate("未設定",ChineseScript.Traditional,out output,out _) && output=="未設置","local additions follow script setting");
        Check(!local.TryTranslate("名前は未設定",0,out _,out _),"local corrections never rewrite substrings");
        Check(new RenderedTextCache(UiTranslationIndex.Empty, labels: labels).TryTranslate("未設定",0,out _,out _),
            "personal labels work without a downloaded package");
        Check(new RenderedTextCache(index, labels: Labels("{}")).TryTranslate("メニュー",0,out output,out _) && output=="菜单",
            "saving an empty dictionary restores package text");
        Check(index.TryGetRenderedText("メニュー",out output) && output=="菜单","local corrections cannot change the base index");
        Reject(() => Labels("{\" 挑戦回数 \":\"次数\"}"),"personal labels cannot override protected controls");
        Reject(() => Labels("{\"数値10％\":\"数值20％\"}"),"personal labels cannot alter quantities");
        Reject(() => Labels("{\"効果＋1\":\"效果-1\"}"),"personal labels cannot invert signs");
        Reject(() => Labels("{\"限定\":\"出售\",\" 限定\":\"活动\"}"),"normalized duplicate keys rejected");
        Reject(() => Labels("{\"内容\":\"<b>标题</b>\"}"),"personal labels do not inject markup");
        Reject(() => Labels("{\"名前\":\" \"}"),"empty correction rejected");
        Reject(() => Labels("{\"条件\":false}"),"non-string correction rejected");
        Reject(() => UiLocalLabels.Parse(new byte[UiLocalLabels.MaxBytes+1]),"oversize correction file rejected");
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, JsonSerializer.Serialize(new RuntimeRow
            {
                Key = "static-ui:menu", SourceHash = UiJsonTranslator.Sha256(menu), Translation = "菜单", RenderedOnly = true
            }, RuntimeAsset.JsonOptions) + "\n");
            Check(UiRenderedTextTranslator.TryTranslate(menu, RuntimeAsset.Load(file), out output) && output == "菜单",
                "runtime file preserves the rendered-only scope");
            File.WriteAllText(file, JsonSerializer.Serialize(new RuntimeRow
            {
                Key = "bad-template", SourceHash = UiJsonTranslator.Sha256("wrong"), Translation = "剩余{0}次",
                RenderedOnly = true, SourceTemplate = "残り{0}回"
            }, RuntimeAsset.JsonOptions));
            Reject(() => RuntimeAsset.Load(file), "template source hash mismatch rejected by runtime loader");
        }
        finally { File.Delete(file); }
        return count;
    }
}
