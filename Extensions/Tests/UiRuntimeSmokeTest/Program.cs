using System.Text.Json;
using System.Diagnostics;
using System.Text;
using TSKHook;

var failures = new List<string>();

var source = "敵全体にダメージ";
var context100 = Context(("skill_id", "100"), ("skill_data_type", "1"), ("lv", "1"));
var context200 = Context(("skill_id", "200"), ("skill_data_type", "1"), ("lv", "1"));
var path = "$.result.skill_list[].skill_detail";
var key100 = Key("UnitList", path, source, context100);
var translations = new Dictionary<string, UiRuntimeTranslation>(StringComparer.Ordinal)
{
    [key100] = new UiRuntimeTranslation(UiJsonTranslator.Sha256(source), "对全体敌人造成伤害")
};
var translationIndex = new UiTranslationIndex(translations);

{
    var hash = UiJsonTranslator.Sha256("メニュー");
    var documentKey = UiTranslationIndex.HandbookPrefix + hash;
    var rules = new Dictionary<string,UiRuntimeTranslation> { [documentKey] = new(hash,"目录",true) };
    var help = new UiTranslationIndex(rules);
    Assert(help.HandbookCount == 1 && help.TryGetHandbookText("メニュー",out var title) && title == "目录" &&
        !help.TryGetHandbookText("メニュー2",out _), "handbook requires the exact text of each node",failures);
    Assert(!help.TryGetRenderedText("メニュー",out _) && !help.TryGetUniqueBySourceHash(hash,out _) &&
        !help.TryGet(documentKey,hash,out _,out _),"no handbook leakage into JSON or Unity text",failures);
    var split = new UiTranslationIndex(new Dictionary<string,UiRuntimeTranslation>(rules)
        { ["label"] = new(hash,"菜单") });
    Assert(split.TryGetRenderedText("メニュー",out title) && title == "菜单" &&
        split.TryGetHandbookText("メニュー",out title) && title == "目录" &&
        split.TryGetUniqueBySourceHash(hash,out title) && title == "菜单","different scopes may intentionally disagree",failures);
    foreach (var wrong in new UiRuntimeTranslation[] { new(hash,"目录"), new(new string('a',64),"目录",true),
        new(hash,"目录",true,"メニュー"), new(hash,new string('文',4097),true) })
    {
        try
        {
            _=new UiTranslationIndex(new Dictionary<string,UiRuntimeTranslation> { [documentKey] = wrong });
            Assert(false,"invalid handbook accepted",failures);
        }
        catch (InvalidDataException) { }
    }
    void AddHelp(string original,string chinese)
    {
        var h=UiJsonTranslator.Sha256(original);
        rules[UiTranslationIndex.HandbookPrefix+h]=new(h,chinese,true);
    }
    AddHelp("星騎士","星骑士"); AddHelp("装備","装备"); AddHelp("LV強化","等级强化");
    AddHelp(UiHandbook.ArticleSource("星騎士","LV強化"),"使用药剂");
    AddHelp(UiHandbook.ArticleSource("装備","LV強化"),"使用魔法锤\n</script>");
    var toc=UiHandbook.ReadMenu(JsonSerializer.Serialize(new[]{
        new[]{"","星騎士"},new[]{"星騎士","LV強化"},new[]{"","装備"},new[]{"装備","LV強化"},new[]{"装備","新規"}
    }));
    var labels=UiLocalLabels.Parse(Encoding.UTF8.GetBytes("{\"等级强化\":\"提升等级\"}"));
    var payload=UiHandbook.Payload(toc,new(rules),labels,ChineseScript.Original,out var topics,out var headings);
    using var parsed=JsonDocument.Parse(payload);
    var local=parsed.RootElement[0];
    Assert(headings==4 && topics==2 && local[1][2].GetString()=="提升等级" && local[3][2].GetString()=="提升等级" &&
        local[1][3].GetString()=="使用药剂" && local[3][3].GetString()=="使用魔法锤\n</script>" &&
        !payload.Contains('<'),"article scope, missing topic, personal labels and data encoding",failures);
    foreach (var invalid in new[] { "[]","[[\"x\",\"a\"]]","[[\"\",\"x\"],[\"x\",\"a\"],[\"x\",\"a\"]]",
        "[[\"\",\"x\"],[\"y\",\"a\"]]","[[\"\",\"x\\ny\"]]","[null]" })
    {
        try { UiHandbook.ReadMenu(invalid); Assert(false,"unknown or duplicate hierarchy accepted",failures); }
        catch (InvalidDataException) { }
    }
}

var json = "{\"result\":{\"skill_list\":[" +
           "{\"skill_id\":100,\"skill_data_type\":1,\"lv\":1,\"skill_detail\":\"敵全体にダメージ\",\"power\":120}," +
           "{\"skill_id\":200,\"skill_data_type\":1,\"lv\":1,\"skill_detail\":\"敵全体にダメージ\",\"power\":130}" +
           "]}}";
Assert(UiJsonTranslator.TryTranslate("UnitList", json, translationIndex,
        out var translated, out var count, out var fallbackCount),
    "structured response should report a translation", failures);
Assert(count == 2, "exact and unambiguous source-hash fallback should both translate", failures);
Assert(fallbackCount == 1, "one skill should use the source-hash fallback", failures);
using (var document = JsonDocument.Parse(translated))
{
    var list = document.RootElement.GetProperty("result").GetProperty("skill_list");
    Assert(list[0].GetProperty("skill_detail").GetString() == "对全体敌人造成伤害",
        "skill 100 translation", failures);
    Assert(list[1].GetProperty("skill_detail").GetString() == "对全体敌人造成伤害",
        "same unambiguous source under another skill identity should use the fallback", failures);
    Assert(list[0].GetProperty("power").GetInt32() == 120 && list[1].GetProperty("power").GetInt32() == 130,
        "non-string JSON values must remain unchanged", failures);
}

var context300 = Context(("skill_id", "300"), ("skill_data_type", "1"), ("lv", "1"));
var ambiguousTranslations = new Dictionary<string, UiRuntimeTranslation>(StringComparer.Ordinal)
{
    [key100] = new UiRuntimeTranslation(UiJsonTranslator.Sha256(source), "对全体敌人造成伤害"),
    [Key("UnitList", path, source, context300)] =
        new UiRuntimeTranslation(UiJsonTranslator.Sha256(source), "对所有敌人造成伤害（另一语境）")
};
Assert(UiJsonTranslator.TryTranslate("UnitList", json, new UiTranslationIndex(ambiguousTranslations),
        out var ambiguitySafeResult, out var ambiguitySafeCount, out var ambiguityFallbackCount),
    "an exact translation should still work when the source hash is ambiguous", failures);
using (var document = JsonDocument.Parse(ambiguitySafeResult))
{
    var list = document.RootElement.GetProperty("result").GetProperty("skill_list");
    Assert(ambiguitySafeCount == 1 && ambiguityFallbackCount == 0,
        "ambiguous hashes must not use the fallback", failures);
    Assert(list[1].GetProperty("skill_detail").GetString() == source,
        "ambiguous same-source text under an unknown identity must remain Japanese", failures);
}

var renderedSource = "[アビストリガー]ネーゼマイン《悪戯》";
var renderedHash = UiJsonTranslator.Sha256(renderedSource);
var renderedTranslations = new Dictionary<string, UiRuntimeTranslation>(StringComparer.Ordinal)
{
    ["unit:exclusive_unit_id=1041005:exclusive_unit_name"] =
        new UiRuntimeTranslation(renderedHash, "[深渊触发器]妮泽玛茵《恶戏》"),
    ["reward:layout=singleline:reward_id=1041005:reward_type=2:reward_name"] =
        new UiRuntimeTranslation(renderedHash, "[深渊触发器]妮泽玛茵《恶戏》")
};
Assert(UiRenderedTextTranslator.TryTranslate(renderedSource,
        new UiTranslationIndex(renderedTranslations), out var renderedTranslation) &&
       renderedTranslation == "[深渊触发器]妮泽玛茵《恶戏》",
    "final TMP text should use the unique source-hash translation", failures);
Assert(!UiRenderedTextTranslator.TryTranslate(source,
        new UiTranslationIndex(ambiguousTranslations), out _),
    "final TMP text must reject an ambiguous source hash", failures);

var badHash = new Dictionary<string, UiRuntimeTranslation>(StringComparer.Ordinal)
{
    [key100] = new UiRuntimeTranslation("wrong-hash", "错误译文")
};
Assert(!UiJsonTranslator.TryTranslate("UnitList", json, new UiTranslationIndex(badHash),
        out var unchanged, out var badHashCount, out var badHashFallbackCount) &&
       unchanged == json && badHashCount == 0 && badHashFallbackCount == 0,
    "source hash mismatch must fail closed", failures);

var userSource = "プレイヤー名";
var userPath = "$.user_data.user_nm";
var userKey = Key("HomeData", userPath, userSource, new Dictionary<string, string>());
var userTranslations = new Dictionary<string, UiRuntimeTranslation>(StringComparer.Ordinal)
{
    [userKey] = new UiRuntimeTranslation(UiJsonTranslator.Sha256(userSource), "玩家名")
};
var userJson = "{\"user_data\":{\"user_nm\":\"プレイヤー名\"}}";
Assert(!UiJsonTranslator.TryTranslate("HomeData", userJson, new UiTranslationIndex(userTranslations),
        out var userUnchanged, out var userCount, out var userFallbackCount) &&
       userUnchanged == userJson && userCount == 0 && userFallbackCount == 0,
    "sensitive player field must never be replaced", failures);

var enemyContext = Context(("quest_id", "300039"), ("shop_id", "2242"));
var enemyPath = "$.result.stage_list[].enemy_data.character_name";
var enemyA = Key("SubdueEventTop", enemyPath, "ルネア", enemyContext);
var enemyB = Key("SubdueEventTop", enemyPath, "ロロット", enemyContext);
Assert(enemyA != enemyB, "different enemies in one quest must have distinct identities", failures);
Assert(enemyA == Key("SubdueEventTop", "$.result.enemy_data.character_name", "ルネア", enemyContext),
    "enemy identity must be independent of array location", failures);
var enemyIndex = new UiTranslationIndex(new Dictionary<string, UiRuntimeTranslation>
{
    [enemyA] = new(UiJsonTranslator.Sha256("ルネア"), "露妮亚"),
    [enemyB] = new(UiJsonTranslator.Sha256("ロロット"), "洛洛特")
});
var enemyJson = "{\"result\":{\"quest_id\":300039,\"shop_id\":2242,\"stage_list\":[{\"enemy_data\":{\"character_name\":\"ルネア\"}},{\"enemy_data\":{\"character_name\":\"ロロット\"}}]}}";
Assert(UiJsonTranslator.TryTranslate("SubdueEventTop", enemyJson, enemyIndex, out var enemyOutput,
    out var enemyCount, out var enemyFallback) && enemyCount == 2 && enemyFallback == 0 &&
    JsonDocument.Parse(enemyOutput).RootElement.GetProperty("result").GetProperty("stage_list")[0].GetProperty("enemy_data").GetProperty("character_name").GetString() == "露妮亚" &&
    JsonDocument.Parse(enemyOutput).RootElement.GetProperty("result").GetProperty("stage_list")[1].GetProperty("enemy_data").GetProperty("character_name").GetString() == "洛洛特", "enemy names must both match exact runtime keys", failures);
Assert(Key("SubdueEventTop", enemyPath, "ルネア", Context(("unit_id", "7"))) == "unit:unit_id=7:character_name:source_hash=" + UiJsonTranslator.Sha256("ルネア"),
    "numbered unit identities preserve semantic id and distinguish source variants", failures);
Assert(UiTextKeyBuilder.TryUpgradeEnemyDataKey("SubdueEventTop", enemyPath, "ルネア", UiJsonTranslator.Sha256("ルネア"),
    enemyContext, "misc:SubdueEventTop:quest_id=300039:shop_id=2242:character_name#61ea8877", out var upgrade) && upgrade.Key == enemyA,
    "legacy conflict identity upgrades to runtime key", failures);

var variantCases = new[]
{
    (Api: "StoryUnitList", Path: "$.result.unit_list[].scenario_list[].scenario_name", Context: Context(("unit_id", "101")), Sources: new[] { "序章", "再会" }),
    (Api: "StoryEventList", Path: "$.result.event_list[].scenario_list[].unlock_condition_text", Context: Context(("quest_id", "101")), Sources: new[] { "第1話", "第2話" }),
    (Api: "StoryMainList", Path: "$.result.part_list[].chapter_list[].scenario_list[].scenario_no", Context: Context(("reward_id", "2")), Sources: new[] { "第1話", "第2話" }),
    (Api: "SpecialMissionList", Path: "$.result.mission_tab_list[].tab_name", Context: Context(("mission_group_id", "30")), Sources: new[] { "1日目", "2日目" }),
    (Api: "LoginBonusList", Path: "$.result.login_bonus_list[].bonus_name", Context: Context(("unit_id", "-1")), Sources: new[] { "春", "冬" }),
    (Api: "ShopList", Path: "$.result.shop_list[].banner_text", Context: Context(("shop_id", "1002")), Sources: new[] { "あと7時間", "あと2時間" }),
    (Api: "RarityUp", Path: "$.result.unique_skill_data_list[].skill_lv_list[].detail", Context: Context(("skill_id","-1"),("lv","2")), Sources: new[] { "自身のEX消費量10％減少", "自身のEX消費量<color=#16C97B>10</color>％減少" }),
    (Api: "BossRushEventTop", Path: "$.result.stage_data[].tab_name", Context: Context(("event_id", "6016"), ("quest_id", "600016")), Sources: new[] { "チャレンジ", "ストーリー" }),
    (Api: "MainStageDetail", Path: "$.result.stage_name", Context: Context(("stage_id", "10000199")), Sources: new[] { "第65任務 一括解放ステージ", "第66任務 一括解放ステージ" }),
    (Api: "SubdueEventTop", Path: "$.result.effect_sister_unit_list[].unit_name", Context: Context(("unit_id", "1001001")), Sources: new[] { "流星の姫君", "シスター" }),
    (Api: "SisterList", Path: "$.result.sister_unit_list[].active_skill_data.skill_detail", Context: Context(("sister_unit_id", "1001001"), ("active_skill_id", "21001001"), ("lv", "5")), Sources: new[] { "ATK144％アップ", "ATK<color=#16C97B>144</color>％アップ" })
};
foreach (var variant in variantCases)
{
    var firstKey = Key(variant.Api, variant.Path, variant.Sources[0], variant.Context);
    Assert(firstKey != Key(variant.Api, variant.Path, variant.Sources[1], variant.Context), "captured variant has distinct exact key: " + variant.Api, failures);
    var legacy = firstKey[..firstKey.LastIndexOf(":source_hash=", StringComparison.Ordinal)];
    var hash = UiJsonTranslator.Sha256(variant.Sources[0]);
    var previous = new UiTranslationIndex(new Dictionary<string,UiRuntimeTranslation>
    {
        [legacy] = new(hash,"旧译文"), ["unrelated"] = new(hash,"其他译文")
    });
    Assert(previous.TryGet(firstKey,hash,out var oldValue,out var fallback) && oldValue == "旧译文" && !fallback,
        "legacy parent and full source identity beat ambiguous fallback: " + variant.Api, failures);
    Assert(UiTextKeyBuilder.TryUpgradeCapturedKey(variant.Api, variant.Path, variant.Sources[0], UiJsonTranslator.Sha256(variant.Sources[0]),
        variant.Context, legacy, out var descriptor) && descriptor.Key == firstKey, "legacy variant migration matches runtime: " + variant.Api, failures);
}

var staticUiAssertions = StaticUiRuntimeTests.Run(failures);
var listAssertions = ListTitleTests.Run(failures);
if (failures.Count == 0)
{
    RunStructuredLookupBenchmark();
    RunRenderedLookupBenchmark();
    Console.WriteLine($"PASS: 27 legacy, {staticUiAssertions} static UI and {listAssertions} list refresh assertions");
    return 0;
}

foreach (var failure in failures)
{
    Console.Error.WriteLine("FAIL: " + failure);
}
return 1;

static Dictionary<string, string> Context(params (string Name, string Value)[] values) =>
    values.ToDictionary(value => value.Name, value => value.Value, StringComparer.Ordinal);

static string Key(string apiName, string path, string source, IReadOnlyDictionary<string, string> context)
{
    var hash = UiJsonTranslator.Sha256(source);
    return UiTextKeyBuilder.Build(apiName, path, source, hash, context).Key;
}

static void Assert(bool condition, string message, ICollection<string> failures)
{
    if (!condition)
    {
        failures.Add(message);
    }
}

static void RunRenderedLookupBenchmark()
{
    const int lookupCount = 10000;
    var source = "[アビストリガー]ネーゼマイン《悪戯》";
    var hash = UiJsonTranslator.Sha256(source);
    var index = new UiTranslationIndex(new Dictionary<string, UiRuntimeTranslation>(StringComparer.Ordinal)
    {
        ["unit:exclusive_unit_id=1041005:exclusive_unit_name"] =
            new UiRuntimeTranslation(hash, "[深渊触发器]妮泽玛茵《恶戏》")
    });

    var hits = 0;
    var stopwatch = Stopwatch.StartNew();
    for (var lookup = 0; lookup < lookupCount; lookup++)
    {
        if (UiRenderedTextTranslator.TryTranslate(source, index, out _))
        {
            hits++;
        }
    }
    stopwatch.Stop();
    Console.WriteLine(
        $"BENCHMARK rendered-fallback: {lookupCount} lookups, {hits} hits, {stopwatch.ElapsedMilliseconds} ms");
}

static void RunStructuredLookupBenchmark()
{
    const int rowCount = 3000;
    var json = new StringBuilder("{\"result\":{\"unit_list\":[");
    var translations = new Dictionary<string, UiRuntimeTranslation>(StringComparer.Ordinal);
    for (var index = 1; index <= rowCount; index++)
    {
        if (index > 1)
        {
            json.Append(',');
        }

        var source = "キャラクター" + index;
        json.Append("{\"unit_id\":").Append(index)
            .Append(",\"unit_name\":\"").Append(source).Append("\"}");
        var context = Context(("unit_id", index.ToString()));
        var key = Key("UnitList", "$.result.unit_list[].unit_name", source, context);
        translations[key] = new UiRuntimeTranslation(UiJsonTranslator.Sha256(source), "角色" + index);
    }
    json.Append("]}}");

    var payload = json.ToString();
    var translationIndex = new UiTranslationIndex(translations);
    var stopwatch = Stopwatch.StartNew();
    UiJsonTranslator.TryTranslate("UnitList", payload, translationIndex,
        out _, out var replacements, out _);
    stopwatch.Stop();
    Console.WriteLine(
        $"BENCHMARK structured-only: {rowCount} rows, {replacements} replacements, {stopwatch.ElapsedMilliseconds} ms");
}
