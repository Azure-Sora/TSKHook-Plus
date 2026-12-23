using TSKHook;
using UnityEngine;

var checks = 0;
void Check(bool condition,string message) { checks++; if (!condition) throw new Exception(message); }
SystemInfo.supportsAsyncGPUReadback = !args.Contains("--fallback");
var source = new Texture(1,2,2);
var a = UiTextureReadback.Get(source);
var b = UiTextureReadback.Get(source);
UiTextureReadback.Forget(source);
Check(ReferenceEquals(a,UiTextureReadback.Get(source)),"forget cannot cancel a pending readback");
Check(ReferenceEquals(a,b),"same atlas shares pending request");
Check(!UiTextureReadback.CanStartBackground(300,110),"illustrations yield to queued buttons");
UiTextureReadback.Update(false);
Check(!a.IsCompleted && NativeFixture.Submissions == 0 && UiImagePixels.Reads == 0,"battle blocks new readback work");
UiTextureReadback.Update(true);
if (SystemInfo.supportsAsyncGPUReadback)
{
    Check(!a.IsCompleted && NativeFixture.Submissions == 1,"submission returns before GPU completion");
    Check(UiTextureReadback.CanStartBackground(300,110) && !UiTextureReadback.CanStartBackground(4096,4096),
        "background requests respect the paired byte limit");
    UiTextureReadback.Update(true);
    Check(!a.IsCompleted && RenderTexture.Releases == 0,"in-flight render target remains retained");
    NativeFixture.Done = true;
    UiTextureReadback.Update(false);
    Check(a.IsCompletedSuccessfully && a.Result.Bytes.SequenceEqual(NativeFixture.Pixels),"completion is drained even during battle");
    Check(RenderTexture.Releases == 1,"completed target released once");
}
else Check(a.IsCompletedSuccessfully && UiImagePixels.Reads == 1,"fallback readback only outside battle");
Check(ReferenceEquals(a,UiTextureReadback.Get(source)),"successful atlas snapshot reused");
Check(UiTextureReadback.CanStartBackground(300,110),"idle queue admits illustrations");
UiTextureReadback.Forget(new Texture(1,2,2));
Check(ReferenceEquals(a,UiTextureReadback.Get(source)),"an old object with an identical ID cannot evict the current snapshot");
UiTextureReadback.Forget(source);
UiTextureReadback.Forget(source);
Check(!ReferenceEquals(a,UiTextureReadback.Get(source)) && a.IsCompletedSuccessfully,
    "completed private snapshot evicted without affecting retained workers");
UiTextureReadback.Clear();
var late = UiTextureReadback.Get(new Texture(5,2,2));
var lateSubmissions = NativeFixture.Submissions;
var lateReads = UiImagePixels.Reads;
UiTextureReadback.SubmitPending();
if (SystemInfo.supportsAsyncGPUReadback)
{
    Check(NativeFixture.Submissions==lateSubmissions+1 && !late.IsCompleted,"late work submitted without waiting");
    NativeFixture.Done=true;
    UiTextureReadback.SubmitPending();
    Check(!late.IsCompleted,"late pass does not poll or release an active readback");
    UiTextureReadback.Update(false);
}
else
{
    Check(UiImagePixels.Reads==lateReads,"late pass never performs another compatibility read");
    UiTextureReadback.Update(true);
}
Check(late.IsCompletedSuccessfully,"late work completes in normal update");
UiTextureReadback.Clear();
NativeFixture.Done = false;
var old = UiTextureReadback.Get(source);
UiTextureReadback.Update(true);
UiTextureReadback.Clear();
var fresh = UiTextureReadback.Get(source);
Check(!ReferenceEquals(old,fresh),"reload cannot reuse stale pixel task");
if (SystemInfo.supportsAsyncGPUReadback)
{
    var releases = RenderTexture.Releases;
    UiTextureReadback.Update(false);
    Check(RenderTexture.Releases == releases && !old.IsCompleted,"cancel does not free GPU resources early");
    NativeFixture.Done = true;
    UiTextureReadback.Update(false);
    Check(old.IsCanceled && RenderTexture.Releases == releases+1,"discard old readback after GPU finishes");
    UiTextureReadback.Update(true);
    NativeFixture.Error = true;
    UiTextureReadback.Update(false);
    Check(fresh.IsFaulted && fresh.Exception.GetBaseException() is InvalidDataException,"GPU error fails closed");
    Check(ReferenceEquals(fresh,UiTextureReadback.Get(source)),"failed source is not retried every frame");
    NativeFixture.Error = false;
}
else
{
    UiTextureReadback.Update(true);
    Check(fresh.IsCompletedSuccessfully,"compatibility reload prepares a fresh result");
}
UiTextureReadback.Clear();
var waiting = UiTextureReadback.Get(new Texture(2,2,2));
UiTextureReadback.Clear();
Check(waiting.IsCanceled,"queued but unsubmitted work canceled immediately");
NativeFixture.Done=false;
var recycled = new Texture(3,2,2);
var discarded = UiTextureReadback.Get(new Texture(3,2,2));
var next = UiTextureReadback.Get(recycled);
Check(discarded.IsCanceled && !ReferenceEquals(next,discarded),"recycled texture ID does not inherit pending work");
var after = UiTextureReadback.Get(new Texture(4,2,2));
var submissions = NativeFixture.Submissions;
UiTextureReadback.Update(true);
if (SystemInfo.supportsAsyncGPUReadback)
{
    Check(NativeFixture.Submissions==submissions+2,"discarded queue entries do not block a pair of small requests");
    Check(UiTextureReadback.CanStartBackground(300,110),"a few small foreground textures can share the batch");
    var third = UiTextureReadback.Get(new Texture(6,2,2));
    var others = Enumerable.Range(20,4).Select(i=>UiTextureReadback.Get(new Texture(i,2,2))).ToArray();
    UiTextureReadback.SubmitPending();
    Check(NativeFixture.Submissions==submissions+6 && !UiTextureReadback.CanStartBackground(300,110),"late pass respects six-request bound");
    NativeFixture.PendingId=submissions+1;
    NativeFixture.Done=true;
    UiTextureReadback.Update(true);
    Check(!next.IsCompleted && after.IsCompletedSuccessfully && third.IsCompletedSuccessfully &&
        !others.Last().IsCompleted && NativeFixture.Submissions==submissions+7,
        "later request can complete first and refill its slot without waiting on the first one");
    NativeFixture.PendingId=0;
    UiTextureReadback.Update(false);
    Check(next.IsCompletedSuccessfully && others.All(x=>x.IsCompletedSuccessfully),"all remaining results drain in battle");
}
else UiTextureReadback.Update(true);
Check(after.IsCompletedSuccessfully,"second request completes");
Check(!ReferenceEquals(next,UiTextureReadback.Get(new Texture(3,2,2))),"recycled texture ID cannot reuse completed pixels");
UiTextureReadback.Clear();
if (SystemInfo.supportsAsyncGPUReadback)
{
    NativeFixture.Done = false;
    submissions = NativeFixture.Submissions;
    var large = UiTextureReadback.Get(new Texture(7,2048,2048));
    var queued = UiTextureReadback.Get(new Texture(8,2048,2048));
    UiTextureReadback.Update(true);
    UiTextureReadback.SubmitPending();
    Check(NativeFixture.Submissions == submissions+1,"large atlases do not exceed the paired byte limit");
    var releases = RenderTexture.Releases;
    UiTextureReadback.Clear();
    Check(!large.IsCompleted && queued.IsCanceled && RenderTexture.Releases==releases,
        "only unsubmitted large atlas cancels immediately");
    NativeFixture.Done=true;
    UiTextureReadback.Update(false);
    Check(large.IsCanceled && RenderTexture.Releases==releases+1,"large discarded atlas skips data copy and releases exactly once");
    var first = UiTextureReadback.Get(new Texture(9,2,2));
    var second = UiTextureReadback.Get(new Texture(10,2,2));
    UiTextureReadback.Update(true);
    UiTextureReadback.Clear();
    UiTextureReadback.Update(false);
    Check(first.IsCanceled && second.IsCanceled && RenderTexture.Releases==releases+3,"reload drains both cancelled requests");

    submissions = NativeFixture.Submissions;
    NativeFixture.Done=false;
    var menu = new[]{ (233,546), (353,1854), (230,870), (1556,265), (412,342), (885,1939) };
    var cards = menu.Select((size,i) => new Texture(50+i,size.Item1,size.Item2)).ToArray();
    foreach(var card in cards) { UiTextureReadback.Prime(card); UiTextureReadback.Prime(card); }
    Check(NativeFixture.Submissions==submissions,"OnEnable never directly submits GPU work");
    UiTextureReadback.Update(true);
    var prepared = cards.Select(UiTextureReadback.Get).ToArray();
    Check(NativeFixture.Submissions==submissions+6 && prepared.All(x=>!x.IsCompleted),"all six quest cards in one bounded batch");
    UiTextureReadback.Clear();
    NativeFixture.Done=true;
    UiTextureReadback.Update(false);
    Check(prepared.All(x=>x.IsCanceled),"queued offers share the same tasks and cancel together");

    submissions=NativeFixture.Submissions;
    NativeFixture.Done=false;
    var sizes = new[]{(1024,1024),(1024,1024),(2048,1536),(2,2)};
    var mixed=sizes.Select((size,i)=>UiTextureReadback.Get(new Texture(60+i,size.Item1,size.Item2))).ToArray();
    UiTextureReadback.Update(true);
    Check(NativeFixture.Submissions==submissions+3,"all three active sizes count toward the 20 MiB ceiling");
    UiTextureReadback.Clear();
    var held = UiTextureReadback.Get(new Texture(80,2,2));
    UiTextureReadback.SubmitPending();
    Check(NativeFixture.Submissions==submissions+3,"cancelled live requests remain charged until release");
    NativeFixture.Done=true;
    UiTextureReadback.Update(false);
    Check(mixed.All(x=>x.IsCanceled),"large cancelled requests are released without CPU copies");
    UiTextureReadback.Clear();
    Check(held.IsCanceled,"a waiting card is removed cleanly on reload");
}
else
{
    var reads = UiImagePixels.Reads;
    UiTextureReadback.Prime(new Texture(99,2,2));
    UiTextureReadback.Update(true);
    Check(UiImagePixels.Reads==reads,"compatibility mode never starts speculative readback");
}
Console.WriteLine($"PASS: {checks} readback lifecycle assertions ({(SystemInfo.supportsAsyncGPUReadback ? "simulated native async" : "compatibility")}; not an engine integration test)");
