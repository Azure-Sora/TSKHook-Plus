namespace TSKHook;

public enum UiListKind { Quest, Mission, Exchange }

/// <summary>
/// Unity recycles list rows and holds on to the already translated JSON. Keep
/// only the public title pairs actually sent to the corresponding list. Never
/// infer a source from the rest of the dictionary or another page's text.
/// </summary>
public sealed class UiListTitles
{
    public const int MaximumRows = 2048;
    public const int MaximumLength = 192;
    private const string QuestPath = "$.result.contents_list[].quest_list[]";
    private readonly Dictionary<string, (string Node,string Source)> original = new(StringComparer.Ordinal);
    private int seen;
    public UiListKind Kind { get; }
    private UiListTitles(UiListKind kind) => Kind = kind;

    internal static UiListTitles Begin(string api) => api switch
    {
        "MainStageList" or "PracticeQuestList" or "PatrolQuestList" => new(UiListKind.Quest),
        "MissionList" => new(UiListKind.Mission),
        "ShopList" => new(UiListKind.Exchange),
        _ => null
    };

    internal void Observe(string path, string source, string hash, string value, string displayed,
        UiTranslationIndex index)
    {
        if (seen > MaximumRows) return;
        var node = (Kind,path) switch
        {
            (UiListKind.Quest, QuestPath + ".stage_list[].stage_name") => "Detail",
            (UiListKind.Quest, QuestPath + ".quest_name") => "ChapterTitleText",
            (UiListKind.Mission, "$.result.mission_tab_list[].mission_list[].mission_name") => "missionName",
            (UiListKind.Mission, "$.result.special_mission_tab.mission_group_list[].mission_list[].mission_name") => "missionName",
            (UiListKind.Exchange, "$.result.shop_list[].product_list[].product_name") => "ProductNameValueText",
            _ => null
        };
        if (node == null) return;
        // Drop the entire snapshot on overflow. A later row may collide with
        // an earlier translation, including after script conversion.
        if (++seen > MaximumRows) { original.Clear(); return; }
        if (!Plain(displayed)) return;
        if (value == null || source == displayed || !Plain(source) ||
            !index.CanRecoverRenderedSource(hash,value) ||
            !CaptureTextFilter.IsCandidate(path,source) || TranslationProtection.IsProtectedSource(displayed))
        {
            original[displayed] = default;
            return;
        }
        var pair = (node,source);
        if (!original.TryAdd(displayed,pair) && original[displayed] != pair)
            original[displayed] = default;
    }

    private static bool Plain(string s)
    {
        if (s is not { Length: > 0 and <= MaximumLength }) return false;
        foreach (var ch in s)
            if (ch is '<' or '>' or '{' or '}' || (char.IsControl(ch) && ch != '\n')) return false;
        return true;
    }

    // The caller must also verify the list ancestor. A title is never a global
    // alias. Lookup runs only for newly assigned text, not on every redraw.
    public bool TryRecover(string displayed, out string node, out string source)
    {
        node = source = null;
        if (displayed == null || !original.TryGetValue(displayed,out var pair) || pair.Source == null)
            return false;
        (node,source) = pair;
        return true;
    }
}
