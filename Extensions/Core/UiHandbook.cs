using System.Text.Json;

namespace TSKHook;

/// <summary>Display-only text for the manual. The game reuses entry titles in
/// different chapters, so an article always needs its original parent heading.</summary>
public static class UiHandbook
{
    public const int MaxLength = 96;
    public const int MaxEntries = 192;
    public const int MaxBody = 4096;
    public static bool ValidTitle(string title) =>
        title is { Length: > 0 and <= MaxLength } && title == title.Trim() &&
        !title.Any(c => char.IsControl(c) || c is '<' or '>' or '\u2028' or '\u2029');

    public static string ArticleSource(string section, string topic)
    {
        if (!ValidTitle(section) || !ValidTitle(topic))
            throw new ArgumentException("Invalid handbook title.");
        return section + "\n" + topic;
    }

    public static string[][] ReadMenu(string json)
    {
        if (string.IsNullOrEmpty(json) || json.Length > 65536)
            throw new InvalidDataException("Invalid handbook menu.");
        if (json[0]=='"') json = JsonSerializer.Deserialize<string>(json);
        var rows = JsonSerializer.Deserialize<string[][]>(json);
        if (rows is not { Length: > 0 and <= MaxEntries })
            throw new InvalidDataException("Unexpected handbook menu size.");
        string section = null;
        var seen = new HashSet<(string,string)>();
        foreach (var row in rows)
        {
            if (row is not { Length: 2 } || !ValidTitle(row[1]) ||
                row[0] != "" && (section == null || row[0] != section) || !seen.Add((row[0],row[1])))
                throw new InvalidDataException("Unrecognized handbook hierarchy.");
            if (row[0] == "") section = row[1];
        }
        return rows;
    }

    // Values are plain strings for text nodes. Never allow dictionaries to
    // supply JavaScript, URLs, styling, handlers or markup.
    public static string Payload(string[][] menu,UiTranslationIndex index,UiLocalLabels labels,
        ChineseScript script,out int topics,out int headings)
    {
        var result = new List<string[]>();
        topics = headings = 0;
        foreach (var row in menu)
        {
            var section = row[0];
            var source = row[1];
            if (!index.TryGetHandbookText(source,out var heading)) continue;
            if (labels.TryGet(source,out var edited) || labels.TryGet(heading,out edited)) heading = edited;
            if (!ValidTitle(heading)) continue;
            string body = null;
            if (section.Length != 0 && index.TryGetHandbookText(section,out _) &&
                index.TryGetHandbookText(ArticleSource(section,source),out var original))
            {
                body = ChineseTextConverter.Convert(original,script);
                topics++;
            }
            headings++;
            result.Add(new[] { section,source,ChineseTextConverter.Convert(heading,script),body });
        }
        // Serialize once. Default escaping protects the script boundary even
        // when a displayed sentence contains quotes or line separators.
        var json = JsonSerializer.Serialize(new object[] { result, ChineseTextConverter.Convert("日文原文",script),
            ChineseTextConverter.Convert("中文说明",script), ChineseTextConverter.Convert("本地译文",script),
            ChineseTextConverter.Convert("本篇目录",script),ChineseTextConverter.Convert("回到开头",script) });
        if (json.Length > 512*1024) throw new InvalidDataException("Handbook translations are too large.");
        return json;
    }
}
