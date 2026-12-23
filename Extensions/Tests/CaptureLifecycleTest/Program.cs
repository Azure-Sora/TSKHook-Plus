using TSKHook;
using System.Diagnostics;
using System.Text.Json;
var root = Path.Combine(Path.GetTempPath(), "tsk-capture-" + Guid.NewGuid().ToString("N"));
BepInEx.Paths.PluginPath = root;
var path = Path.Combine(root, "TSKHook/ui_capture/ui_texts_v2.jsonl");
try
{
    UiTextCaptureService.Initialize();
    Check(UiTextCaptureService.BeginResponse()==null,"no callback while recording disabled");
    UiTextCaptureService.Observe("Test", "{\"name\":\"無効\"}");
    Check(!File.Exists(path), "starts disabled without recording");
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    if (args.Length > 0) File.Copy(args[0],path);
    var old=JsonSerializer.Serialize(new {schemaVersion=2,apiName="Test",path="$.name",
        context=new {unit_id="7",level="2"},source="既存",sourceHash=UiJsonTranslator.Sha256("既存")});
    File.AppendAllText(path,old+"\n"+old+"\n");
    var length=new FileInfo(path).Length;
    File.AppendAllText(path, "{\"interrupted\":");
    string[] Added()
    {
        using var stream=File.OpenRead(path); stream.Position=length;
        using var reader=new StreamReader(stream);
        return reader.ReadToEnd().Split('\n',StringSplitOptions.RemoveEmptyEntries);
    }
    var before=GC.GetTotalMemory(true);
    var clock=Stopwatch.StartNew();
    TSKConfig.UiCaptureEnabled = true; UiTextCaptureService.Configure();
    Console.WriteLine("Configure including repair: "+clock.ElapsedMilliseconds+" ms");
    Check(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.incomplete-*").Length == 1, "interrupted tail preserved and repaired");
    var warnings = Plugin.Global.Log.WarningCount;
    UiTextCaptureService.Observe("Test", "encoded intermediate payload");
    Check(Plugin.Global.Log.WarningCount == warnings, "non-JSON intermediate skipped quietly");
    UiTextCaptureService.Observe("Test", "{broken JSON");
    Check(Plugin.Global.Log.WarningCount == warnings + 1, "malformed object still warns");
    UiTextCaptureService.Observe("Test", "{\"name\":\"テスト\"}");
    UiTextCaptureService.Observe("Test", "{\"name\":\"テスト\"}");
    UiTextCaptureService.Observe("Test", "{\"level\":2,\"unit_id\":7,\"name\":\"既存\"}");
    UiTextCaptureService.Observe("Test", "{\"unit_id\":7,\"level\":3,\"name\":\"既存\"}");
    UiTextCaptureService.Observe("Test", "{\"unit_id\":7,\"level\":3,\"name\":\"既存\"}");
    TSKConfig.UiCaptureEnabled = false; UiTextCaptureService.Configure();
    Console.WriteLine($"After disable: {clock.ElapsedMilliseconds} ms, managed delta {(GC.GetTotalMemory(true)-before)/1048576d:F1} MiB.");
    Check(Added().Length == 2, "historical record deduplicated even before loading completes");
    using (var doc=JsonDocument.Parse(Added()[1]))
        Check(doc.RootElement.GetProperty("context").GetProperty("level").GetString()=="3",
            "different context retained, independent of JSON property order");
    TSKConfig.UiCaptureEnabled = true; UiTextCaptureService.Configure();
    UiTextCaptureService.Observe("Test", "{\"level\":2,\"unit_id\":7,\"name\":\"既存\"}");
    UiTextCaptureService.Observe("Test", "{\"name\":\"再開\"}");
    var index = new UiTranslationIndex(new Dictionary<string,UiRuntimeTranslation>
    {
        ["gift"] = new(UiJsonTranslator.Sha256("祝祭"),"庆典")
    });
    const string response = "{\"result\":{\"list\":[{\"unit_id\":8,\"name\":\"祝祭\",\"title\":\"未翻訳\"}],\"user_data\":[{\"name\":\"祝祭\"}],\"user_name\":\"祝祭\"}}";
    var observe=UiTextCaptureService.BeginResponse();
    Check(UiJsonTranslator.TryTranslate("Test",response,index,out var translated,out var replaced,out _,observeSource:observe)
        && replaced==1,"capture and translation share one pass without touching player fields");
    using (var result=JsonDocument.Parse(translated))
        Check(result.RootElement.GetProperty("result").GetProperty("list")[0].GetProperty("name").GetString()=="庆典",
            "translated label published");
    UiTextCaptureService.Observe("Test",response);
    UiTextCaptureService.Shutdown(); UiTextCaptureService.Shutdown();
    Check(Added().Length == 5, "reenable, deduplicate shared and independent traversals and flush on shutdown");
    using (var original=JsonDocument.Parse(Added()[3]))
        Check(original.RootElement.GetProperty("source").GetString()=="祝祭" &&
            original.RootElement.GetProperty("context").GetProperty("unit_id").GetString()=="8" &&
            original.RootElement.GetProperty("sourceHash").GetString()==UiJsonTranslator.Sha256("祝祭"),"record original with ID and digest");
    using (var unknown=JsonDocument.Parse(Added()[4]))
        Check(unknown.RootElement.GetProperty("source").GetString()=="未翻訳","capture unmatched labels as before");
    UiTextCaptureService.Observe("Test", "{\"name\":\"終了\"}");
    observe("Test","$.name","終了",new Dictionary<string,string>(),UiJsonTranslator.Sha256("終了"));
    Check(Added().Length == 5 && UiTextCaptureService.BeginResponse()==null, "no observations after shutdown");
    Console.WriteLine("PASS: 13 capture lifecycle assertions (managed substitutes, not game execution)");
}
finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
namespace BepInEx { public static class Paths { public static string PluginPath; } }
namespace TSKHook
{
    public static class TSKConfig { public static bool UiCaptureEnabled; public static int UiCaptureFlushSeconds = 300; }
    public static class Plugin { public static class Global { public static readonly FixtureLog Log = new(); } }
    public sealed class FixtureLog
    {
        public void LogInfo(string text) => Console.WriteLine(text);
        public int WarningCount;
        public void LogWarning(string text) { WarningCount++; Console.WriteLine(text); }
        public void LogError(string text) => throw new Exception(text);
    }
}
