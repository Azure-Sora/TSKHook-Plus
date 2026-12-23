using System.Runtime.InteropServices;

public sealed class FooterView : UnityEngine.Component
{
    public UnityEngine.Sprite[] btnOnSrcs, btnOffSrcs;
}

namespace Il2CppInterop.Runtime
{
    public static class Casts { public static T TryCast<T>(this object value) where T : class => value as T; }
    public static class Il2CppType { public static Type Of<T>() => typeof(T); }
}
namespace Il2CppSystem.Collections.Generic { public class List<T> : System.Collections.Generic.List<T> { } }
namespace Il2CppSystem
{
    public class Type { public static implicit operator Type(System.Type type) => new(); }
    public record Object(string Key) { public static implicit operator Object(string key) => new(key); }
}
namespace UnityEngine
{
    public class Object
    {
        private static int next; private readonly int id = ++next;
        public string name; private bool destroyed;
        public int GetInstanceID() => id;
        public static void Destroy(Object value) { if (value is not null) value.destroyed = true; }
        private static bool Missing(Object value) => value is null || value.destroyed;
        public static bool operator ==(Object a,Object b) => Missing(a) ? Missing(b) : !Missing(b) && ReferenceEquals(a,b);
        public static bool operator !=(Object a,Object b) => !(a == b);
        public override bool Equals(object value) => ReferenceEquals(this,value);
        public override int GetHashCode() => id;
    }
    public class Component : Object
    {
        public GameObject gameObject = new();
        public Component GetComponent(Type type) => gameObject.Components.GetValueOrDefault(type);
        public Transform transform => gameObject.transform;
        public T GetComponent<T>() where T : Component => gameObject.GetComponent<T>();
    }
    public class GameObject : Object
    {
        public bool activeInHierarchy = true;
        public bool activeSelf => activeInHierarchy;
        public GameObject() { }
        public GameObject(string value, Il2CppSystem.Type[] types) { name=value; }
        public void SetActive(bool value) => activeInHierarchy=value;
        public T GetComponent<T>() where T : Component =>
            transform as T ?? Components.GetValueOrDefault(typeof(T)) as T;
        public T AddComponent<T>() where T : Component,new()
        {
            var c = new T {gameObject=this};
            Components.Add(typeof(T),c); return c;
        }
        public SceneManagement.Scene scene = new();
        public Dictionary<Type,Component> Components = new();
        public Component[] GetComponentsInChildren(Type type,bool includeInactive) =>
            Components.Values.Where(type.IsInstanceOfType).Concat(transform.Children
                .SelectMany(child => child.GetComponentsInChildren(type,includeInactive))).ToArray();
        private Transform node;
        public Transform transform => node ??= new RectTransform { gameObject = this };
    }
    public class Transform : Component
    {
        public Transform parent;
        public List<GameObject> Children = new();
        public void SetParent(Transform value, bool keepPosition) { parent=value; value.Children.Add(gameObject); }
        public int childCount => Children.Count;
        public Transform GetChild(int index) => Children[index].transform;
    }
    public class RectTransform : Transform
    {
        public Vector2 anchorMin,anchorMax,offsetMin,offsetMax;
        public Rect rect = new(0,0,1024,1024);
    }
    public record struct Color(float R,float G,float B,float A=1) { public static Color white => new(1,1,1); }
    public enum HorizontalWrapMode { Overflow }
    public enum VerticalWrapMode { Overflow }
    public enum TextAnchor { MiddleCenter }
    public class Texture : Object
    {
        public int width, height; public FilterMode filterMode; public TextureWrapMode wrapMode;
        public TSKHook.RgbaPixels Pixels;
    }
    public class Texture2D : Texture
    {
        public HideFlags hideFlags;
        public Texture2D(int w,int h,TextureFormat f,bool mip,bool linear) { width=w; height=h; }
        public void LoadRawTextureData(IntPtr source,int length) { var bytes = new byte[length]; Marshal.Copy(source,bytes,0,length); Pixels = new(width,height,bytes); }
        public void Apply(bool mip,bool nonReadable) { }
    }
    public class Material : Object
    {
        public Texture mainTexture;
        public bool HasProperty(string key) => true;
        public float StraightAlpha = 1;
        public float GetFloat(string key) => StraightAlpha;
    }
    public class Sprite : Object
    {
        public Texture2D texture; public Rect rect; public Vector2 pivot; public float pixelsPerUnit = 1;
        public Vector4 border; public HideFlags hideFlags;
        public Vector2[] vertices, uv; public ushort[] triangles;
        public static int Created;
        public static Sprite Create(Texture2D texture,Rect rect,Vector2 pivot,float scale,uint extrude,SpriteMeshType mesh,Vector4 border)
        {
            Created++;
            return new() { texture=texture,rect=rect,pivot=pivot,pixelsPerUnit=scale,border=border };
        }
    }
    public struct Vector2
    {
        public float x,y;
        public Vector2(float x,float y) { this.x=x; this.y=y; }
        public static Vector2 zero => new(0,0);
        public static Vector2 one => new(1,1);
    }
    public record struct Vector4(float X,float Y,float Z,float W);
    public struct Rect { public float width,height; public Rect(float x,float y,float w,float h) { width=w; height=h; } }
    public static class Mathf { public static int RoundToInt(float value) => (int)MathF.Round(value); }
    public enum HideFlags { DontUnloadUnusedAsset }
    public enum TextureFormat { RGBA32 }
    public enum FilterMode { Bilinear }
    public enum TextureWrapMode { Clamp }
    public enum SpriteMeshType { FullRect }
}
namespace UnityEngine.SceneManagement
{
    public struct Scene
    {
        public bool isLoaded => true;
        public bool IsValid() => true;
        public UnityEngine.GameObject[] GetRootGameObjects() => throw new NotSupportedException("Method unstripping failed");
        public void GetRootGameObjects(Il2CppSystem.Collections.Generic.List<UnityEngine.GameObject> result)
        { SceneManager.RootEnumerations++; result.Clear(); result.AddRange(SceneManager.Roots); }
    }
    public static class SceneManager
    {
        public static UnityEngine.GameObject[] Roots = Array.Empty<UnityEngine.GameObject>();
        public static int RootEnumerations;
        public static int sceneCount => Roots.Length == 0 ? 0 : 1;
        public static Scene GetSceneAt(int index) => new();
    }
}
namespace UnityEngine.UI
{
    public class Graphic : UnityEngine.Component
    {
        public bool raycastTarget=true;
        public Color color;
    }
    public class Text : Graphic
    {
        public string text;
        public object font;
        public bool supportRichText=true;
        public TextAnchor alignment;
        public HorizontalWrapMode horizontalOverflow;
        public VerticalWrapMode verticalOverflow;
        public int fontSize;
        public float preferredWidth => fontSize * text.Split('\n').Max(s => s.Sum(c => c < 128 ? .62f : 1f));
        public float preferredHeight => fontSize * 1.46f * text.Split('\n').Length;
    }
    public class Image : Graphic
    {
        public enum Type { Simple,Sliced }
        public Type type;
        public bool enabled = true; public UnityEngine.Sprite sprite;
        private UnityEngine.Sprite overridden;
        // Unity's getter returns the effective sprite; null setter removes the override.
        public UnityEngine.Sprite overrideSprite { get => overridden ?? sprite; set => overridden = value; }
        public bool HasOverride => overridden != null;
    }
}
namespace Spine
{
    public class AtlasRegion
    {
        public AtlasPage page = new(); public int x,y,width,height,degrees,originalWidth,originalHeight; public float offsetX,offsetY;
    }
    public class AtlasPage { public object rendererObject; }
    public class Atlas { public Dictionary<string,AtlasRegion> Regions = new(); public AtlasRegion FindRegion(string name) => Regions.GetValueOrDefault(name); }
}
namespace Spine.Unity
{
    public class SkeletonDataAsset : UnityEngine.Object { public object[] atlasAssets; }
    public class SpineAtlasAsset { public UnityEngine.Material[] materials; public Spine.Atlas Atlas = new(); public Spine.Atlas GetAtlas() => Atlas; }
    public class SkeletonGraphic : UnityEngine.Component
    {
        public bool enabled = true, allowMultipleCanvasRenderers;
        public SkeletonDataAsset SkeletonDataAsset;
        public UnityEngine.Texture baseTexture;
        public UnityEngine.Texture2D OverrideTexture;
        public UnityEngine.Material material = new();
        public Dictionary<UnityEngine.Texture,UnityEngine.Texture2D> CustomTextureOverride = new();
        public void UpdateMesh(bool force) { }
    }
}
namespace TSKHook
{
    public sealed class Setting { public bool Value = true; }
    public sealed class ScriptSetting { public ChineseScript Value; }
    public sealed class Settings
    {
        public Setting ImageTranslation = new(), BannerTitles = new(), TutorialLabels = new(), PreloadMenus = new();
        public ScriptSetting Script = new();
    }
    public static class TSKConfig { public static bool TranslationEnabled = true,UiTranslationEnabled = true; public static Settings Settings = new(); }
    internal static class UiRuntimeActivity { internal static bool InBattle; }
    internal static class Patch { public static object TranslateFont=new(); }
    internal static class UiTranslationService
    {
        public static int RenderedRevision { get; set; }
        public static int BannerRevision { get; set; }
        public static UiBannerCatalog HomeBanners { get; set; }
        public static UiBannerCatalog RecruitBanners { get; set; }
        public static string BannerTitle(string name,UiBannerKind kind,ChineseScript script) => kind==UiBannerKind.Unknown ? null : "列表"+name;
        public static string ConvertText(string text) => ChineseTextConverter.Convert(text,TSKConfig.Settings.Script.Value);
    }
    internal static class UiTextureReadback
    {
        internal static int Reads;
        internal static bool IsAsynchronous = true;
        internal static int Offers;
        internal static void Prime(UnityEngine.Texture source) { Offers++; }
        internal static Task<RgbaPixels> Next;
        internal static bool Busy;
        internal static bool CanStartBackground(int width,int height) => !Busy;
        internal static Task<RgbaPixels> Get(UnityEngine.Texture source) { Reads++; var next=Next; Next=null; return next ?? Task.FromResult(source.Pixels); }
        internal static void Update(bool allow) { }
        internal static void SubmitPending() { }
        internal static void Forget(UnityEngine.Texture texture) { }
        internal static void Clear() { }
    }
    internal static class Plugin { internal static class Global { internal static readonly LogSink Log = new(); } }
    internal sealed class LogSink
    {
        internal readonly List<string> Warnings = new();
        internal void LogInfo(string message) { }
        internal void LogWarning(string message) => Warnings.Add(message);
    }
}
