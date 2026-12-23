using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using Vuplex.WebView;

namespace TSKHook;

// Only attach to the manual opened from the home menu. Do not enumerate
// web views or inspect the contents of any other popup.
internal static class UiHandbookService
{
    private const string Slot = "window[Symbol.for('TSKHook.handbook.1')]";
    private const string Probe = "(()=>{const api="+Slot+";return api&&api.current()?'ready':'new'})()";
    private const string Restore = "(()=>{const api="+Slot+";if(api)api.clear();return 'off'})()";
    private static readonly Lazy<string> Setup = new(() =>
    {
        using var input = typeof(UiHandbookService).Assembly.GetManifestResourceStream("TSKHook.Handbook.js");
        using var reader = new StreamReader(input);
        return reader.ReadToEnd();
    });
    private static Transform panel;
    private static CanvasWebViewPrefab browser;
    private static bool active, installed, requested, warned;
    private static DateTime next, started;
    private static int revision, tries, timeouts;
    private static ChineseScript script;
    private static string[][] menu;
    private enum Step { ReadMenu, Apply, Probe }
    private sealed class Call { public Step Step; public string Value; public DateTime Deadline; }
    private static Call pending;

    internal static void ObserveTitle(TMP_Text text)
    {
        if (text.gameObject.name != "TitleText") return;
        var node = text.transform.parent;
        if (node == null || node.gameObject.name != "Title") return;
        node = node.parent;
        if (node == null || node.gameObject.name != "Window") return;
        var root = node.parent;
        if (root == null || root.gameObject.name != "PopupHelpView(Clone)" || node == panel && active) return;
        Shutdown();
        panel = node;
        active = true;
        started = DateTime.UtcNow;
    }

    private static Transform Child(Transform parent,string name)
    {
        if (parent != null)
            for (var i=0; i<parent.childCount; i++)
            {
                var child=parent.GetChild(i);
                if (child!=null && child.gameObject.name==name) return child;
            }
        return null;
    }

    // Only data crosses the callback. Closing a popup or changing settings
    // detaches this Call so a late result cannot change a newer page.
    private static void Start(IWebView web,Step step,string code)
    {
        // A navigation can discard a script sent to the initial blank page.
        // Only the first menu reads get short deadlines. Each read is
        // side-effect free until a validated translation payload is supplied.
        var cold = step == Step.ReadMenu && timeouts < 3;
        var call = pending = new Call { Step=step,Deadline=DateTime.UtcNow.AddMilliseconds(cold ? 400 : 4800) };
        web.ExecuteJavaScript(code,new Action<string>(value=>Volatile.Write(ref call.Value,value??"")));
    }

    private static void Retry(DateTime now)
    {
        pending = null;
        menu = null;
        installed = false;
        // Stop frequent polling if the site is unavailable or its structure
        // changed. A genuinely new document can still be picked up later.
        var delay = ++tries <= 16 ? 65 : tries <= 32 ? 250 : 3500;
        next = now.AddMilliseconds(delay);
    }

    internal static void Update()
    {
        if (!active || UiRuntimeActivity.InBattle) return;
        var now = DateTime.UtcNow;
        try
        {
            var show = TSKConfig.TranslationEnabled && TSKConfig.UiTranslationEnabled &&
                TSKConfig.Settings.Handbook.Value && UiTranslationService.HasHandbook;
            if (show != requested || revision != UiTranslationService.RenderedRevision || script != TSKConfig.Settings.Script.Value)
            {
                if (!show && requested) ClearView();
                requested = show;
                revision = UiTranslationService.RenderedRevision;
                script = TSKConfig.Settings.Script.Value;
                pending = null; installed = false; next = default; tries = timeouts = 0;
            }
            if (now < next) return;
            if (panel == null || !panel.gameObject.activeInHierarchy) { Shutdown(); return; }
            next = now.AddMilliseconds(show && (now-started).TotalSeconds < 4 ? 34 : 200);
            if (!show) return;
            if (browser == null)
            {
                var root = Child(Child(panel,"Body"),"Root");
                var child = Child(root,"CanvasWebViewPrefab(Clone)");
                if (child==null) return;
                browser = child.GetComponent(Il2CppType.Of<CanvasWebViewPrefab>())?.TryCast<CanvasWebViewPrefab>();
                if (browser == null) return;
                menu = null; pending = null; installed = false;
            }
            var web = browser.WebView;
            if (web == null || web.IsDisposed || !web.IsInitialized) return;
            if (pending != null)
            {
                var value = Volatile.Read(ref pending.Value);
                if (value == null)
                {
                    if (now > pending.Deadline)
                    {
                        if (pending.Step == Step.ReadMenu && ++timeouts <= 3) { Retry(now); return; }
                        throw new TimeoutException("The help window did not respond.");
                    }
                    next = now.AddMilliseconds(20);
                    return;
                }
                var step = pending.Step; pending = null;
                if (step==Step.ReadMenu)
                {
                    if (value is "" or "null" or "undefined" or "loading") { Retry(now); return; }
                    menu = UiHandbook.ReadMenu(value);
                }
                else if (step==Step.Apply && value.StartsWith("ok ",StringComparison.Ordinal))
                {
                    installed = true;
                    tries = timeouts = 0;
                    Plugin.Global.Log.LogInfo($"[UI Help] Installed {value[3..]} local articles. Window age {(now-started).TotalMilliseconds:F0} ms.");
                    next = now.AddSeconds(2);
                    return;
                }
                else if (step==Step.Probe && value=="ready")
                {
                    next = now.AddSeconds(2);
                    return;
                }
                else { Retry(now); return; }
            }
            if (installed) Start(web,Step.Probe,Probe);
            else if (menu == null)
            {
                // Do not dispatch to the empty webview before its first load.
                if ((now-started).TotalSeconds < 2 && web.Url is null or "" or "about:blank") return;
                Start(web,Step.ReadMenu,Setup.Value + " || 'loading'");
            }
            else
            {
                var payload = UiTranslationService.HandbookPayload(menu,out _,out _);
                Start(web,Step.Apply,"(()=>{const api="+Slot+";return api?api.set("+payload+"):'stale'})()");
            }
            next = now.AddMilliseconds(20);
        }
        catch (Exception e)
        {
            if (!warned) Plugin.Global.Log.LogWarning("[UI Help] Original handbook retained: "+e.Message);
            warned = true;
            ClearView();
            next = now.AddSeconds(5);
        }
    }

    private static void ClearView()
    {
        pending=null; menu=null; installed=false;
        try
        {
            if (browser==null) return;
            var web=browser.WebView;
            if (web!=null && web.IsInitialized && !web.IsDisposed)
                web.ExecuteJavaScript(Restore,(Il2CppSystem.Action<string>)null);
        }
        catch (Exception) { /* The game may have disposed this window already. */ }
    }
    internal static void Shutdown()
    {
        active=false;
        if (requested) ClearView();
        panel=null; browser=null; pending=null; menu=null;
        requested=installed=warned=false;
        tries=timeouts=0; next=default;
    }
}
