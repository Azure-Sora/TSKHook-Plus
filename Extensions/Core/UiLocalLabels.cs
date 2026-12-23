using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TSKHook;

/// <summary>Personal exact display labels. This type cannot be used to translate a network payload.</summary>
public sealed class UiLocalLabels
{
    public const int MaxBytes = 256 * 1024;
    public const string FileName = "ui_labels.json";
    public static readonly UiLocalLabels Empty = new(new Dictionary<string, string>());
    private static readonly Regex Numbers = new(@"[+\-−＋]?\d+(?:[./,，:：]\d+)*[%％]?",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));
    public IReadOnlyDictionary<string,string> Entries { get; }
    private UiLocalLabels(Dictionary<string,string> labels) => Entries = new ReadOnlyDictionary<string,string>(labels);

    public static UiLocalLabels Parse(ReadOnlyMemory<byte> data)
    {
        if (data.Length > MaxBytes) throw new InvalidDataException("本地修词文件超过 256 KiB。");
        if (data.Span.StartsWith(new byte[] { 0xef, 0xbb, 0xbf })) data = data[3..];
        using var doc = JsonDocument.Parse(data);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("请提供原文和译文组成的 JSON 对象。");
        var entries = new Dictionary<string,string>(StringComparer.Ordinal);
        foreach (var row in doc.RootElement.EnumerateObject())
        {
            var source = row.Name.Trim();
            var target = row.Value.ValueKind == JsonValueKind.String ? row.Value.GetString().Trim() : null;
            var line = entries.Count+1;
            if (!Valid(source) || !Valid(target) || !CaptureTextFilter.ShouldCapture("$.rendered_text",source))
                throw new InvalidDataException($"第 {line} 条应为单行纯文字，原文需含汉字或日文。每格最多 512 字。");
            if (TranslationProtection.IsProtectedSource(source) || TranslationProtection.IsProtectedSource(target))
                throw new InvalidDataException($"第 {line} 条涉及游戏控制标识，无法替换。");
            if (!Numbers.Matches(source).Select(m => m.Value).SequenceEqual(Numbers.Matches(target).Select(m => m.Value)))
                throw new InvalidDataException($"第 {line} 条的数值、符号或顺序发生变化。");
            if (!entries.TryAdd(source,target)) throw new InvalidDataException($"第 {line} 条与已有原文重复。");
        }
        return entries.Count == 0 ? Empty : new UiLocalLabels(entries);
    }

    private static bool Valid(string text) => text is { Length: > 0 and <= 512 } &&
        !text.Any(c => char.IsControl(c) || c is '<' or '>' or '{' or '}' or '\u2028' or '\u2029');

    public static byte[] ReadBytes(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (stream.Length > MaxBytes) throw new InvalidDataException("本地修词文件超过 256 KiB。");
        using var reader = new BinaryReader(stream);
        var data = reader.ReadBytes((int)stream.Length);
        if (data.Length != stream.Length) throw new EndOfStreamException();
        return data;
    }

    public bool TryGet(string text, out string result)
    {
        result = null;
        if (Entries.Count == 0 || string.IsNullOrEmpty(text)) return false;
        var label = text.Trim();
        if (!Entries.TryGetValue(label, out result)) return false;
        if (text.Length == label.Length) return true;
        var start = text.Length - text.TrimStart().Length;
        result = text[..start] + result + text[(start + label.Length)..];
        return true;
    }
}
