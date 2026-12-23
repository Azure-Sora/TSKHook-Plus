using System.Collections.Concurrent;
using System.Text;
using TSKHook;

var checks = 0;
void Check(bool ok,string label) { checks++; if (!ok) throw new InvalidOperationException(label); }
var root = Path.Combine(Path.GetTempPath(),"tsk-stories-" + Guid.NewGuid().ToString("N"));
var preview = Directory.CreateDirectory(Path.Combine(root,"story_preview")).FullName;
var warning = new ConcurrentQueue<string>();
var requests = new ConcurrentQueue<string>();
var pending = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
var names = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
byte[] Data(string json) => Encoding.UTF8.GetBytes(json);
Task<byte[]> Fetch(string id, CancellationToken ct)
{
    requests.Enqueue(id);
    return id switch
    {
        "tsk_name" => names.Task,
        "tsk_subname" => Task.FromResult(Data("""{"同名":"次要译名","司書":"图书管理员"}""")),
        "ch001" => pending.Task,
        "ch002" => Task.FromResult(Data("""{"題":"第二章","文":"正文"}""")),
        "ch003" => Task.FromResult(Data("not json")),
        "ch004" => Task.FromResult(Data("{}")),
        _ => Task.FromException<byte[]>(new HttpRequestException())
    };
}
var serial = 0;
void Preview(string file,string data)
{
    var path = Path.Combine(preview,file+".json");
    File.WriteAllText(path,data,Encoding.UTF8); // UTF-8 BOM from a Windows editor
    File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(++serial));
}
try
{
    Preview("names","""{"同名":"本地译名"}""");
    var store = new Translation(root,Fetch,warning.Enqueue,default);
    var startup = store.Configure(true);
    Check(!startup.IsCompleted && !store.TryChapter(null,out _),"startup never blocks on dictionary server");
    await store.CheckPreviews();
    Check(store.TryName("同名",out var n) && n=="本地译名","local names work before network completes");
    names.SetResult(Data("""{"同名":"主要译名","先生":"老师"}"""));
    await startup;
    Check(store.TryName("同名",out n) && n=="本地译名","online names cannot overwrite local names");
    Check(store.TryName("司書",out n) && n=="图书管理员" && store.TryName("先生",out n) && n=="老师",
        "independent primary and secondary names");
    Check(!store.TryName(null,out _) && !store.TryName("",out _),"null and empty name ignored");
    await store.Configure(false);
    Check(store.TryName("同名",out n) && n=="主要译名","turning off preview restores primary name");
    await store.Configure(true);
    var previous = store.OpenChapter("Ch001");
    var again = store.OpenChapter("CH001");
    await store.OpenChapter("ch002");
    Check(!previous.IsCompleted && store.TryChapter("題",out n) && n=="第二章","chapter load can finish out of order");
    pending.SetResult(Data("""{"題":"第一章"}"""));
    await Task.WhenAll(previous,again);
    Check(store.TryChapter("題",out n) && n=="第二章" && requests.Count(x => x=="ch001")==1,
        "stale chapter cannot replace active one, duplicate requests coalesce");
    Preview("ch002","""{"題":"本地章节"}""");
    await store.CheckPreviews();
    Check(store.TryChapter("題",out n) && n=="本地章节" && store.TryChapter("文",out n) && n=="正文",
        "hot patch may contain just one line");
    Preview("ch002","""{"題":"甲","題":"乙"}""");
    await store.CheckPreviews();
    Check(store.TryChapter("題",out n) && n=="本地章节","duplicate source cannot replace previous good data");
    Preview("ch002","{");
    await store.CheckPreviews();
    Check(store.TryChapter("題",out n) && n=="本地章节","partial JSON keeps previous preview");
    Preview("ch002","""{"題":"未完成","文":null}""");
    await store.CheckPreviews();
    Check(store.TryChapter("題",out n) && n=="本地章节","incomplete local values cannot discard a valid overlay");
    Check(StoryDictionary.Parse(Data("""{"文":"可用","空":null}""")).Count==1,"unfinished community rows stay optional");
    try { StoryDictionary.Parse(new byte[StoryDictionary.MaxSize+1]); Check(false,"excess size accepted"); }
    catch (InvalidDataException) { Check(true,"bounded dictionary size"); }
    File.Delete(Path.Combine(preview,"ch002.json"));
    await store.CheckPreviews();
    Check(store.TryChapter("題",out n) && n=="第二章","removing optional preview restores cache");
    var before = requests.Count;
    foreach (var id in new[]{null,"","../ch001","/x","names","tsk_name","COM1","prn","abc?key=1",new string('a',97)})
        await store.OpenChapter(id);
    Check(!store.TryChapter("題",out _) && requests.Count==before,"invalid chapter resets prior identity with no network or disk reads");
    await store.OpenChapter("ch003");
    await store.OpenChapter("ch004");
    Check(!store.TryChapter("題",out _) && !File.Exists(Path.Combine(root,"story_cache/ch003.json")) &&
        !File.Exists(Path.Combine(root,"story_cache/ch004.json")),"malformed or empty data not cached");
    var fetches = 0;
    var offline = new Translation(root,(id,ct) =>
    {
        Interlocked.Increment(ref fetches);
        throw new HttpRequestException();
    }, warning.Enqueue,default);
    await offline.Configure(false);
    await offline.OpenChapter("ch001");
    Check(fetches==0 && offline.TryName("先生",out n) && n=="老师" && offline.TryChapter("題",out n) && n=="第一章",
        "a second session works entirely from fresh disk cache");
    await offline.Configure(false,true);
    Check(fetches==3 && offline.TryName("先生",out n) && n=="老师" && offline.TryChapter("題",out n) && n=="第一章",
        "manual refresh preserves last good data on network failure");
    await offline.OpenChapter("ch005");
    Check(!offline.TryChapter("題",out _),"offline unknown chapter never falls through to previous chapter");
    var source = new CancellationTokenSource();
    var delayed = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
    var stopping = new Translation(root,(id,ct)=>delayed.Task,warning.Enqueue,source.Token);
    var job = stopping.OpenChapter("ch006");
    source.Cancel();
    delayed.SetResult(Data("""{"題":"已取消"}"""));
    await job;
    Check(!stopping.TryChapter("題",out _) && !File.Exists(Path.Combine(root,"story_cache/ch006.json")),
        "shutdown drops late work");
    Check(!Directory.GetFiles(root,"*.tmp",SearchOption.AllDirectories).Any(),"no unfinished writes");
    Console.WriteLine($"PASS: {checks} story dictionary assertions (offline fixtures)");
}
finally { Directory.Delete(root,true); }
