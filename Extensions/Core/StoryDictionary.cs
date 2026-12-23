using System.Text.Json;

namespace TSKHook;

/// <summary>One bounded file format for the game and the workbench's story previews.</summary>
public static class StoryDictionary
{
    public const int MaxSize = 8 * 1024 * 1024;

    public static Dictionary<string,string> ReadFile(string path, bool local = false)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (file.Length > MaxSize) throw new InvalidDataException("Story dictionary is too large.");
        var data = new byte[(int)file.Length];
        for (var read = 0; read < data.Length;)
        {
            var count = file.Read(data, read, data.Length - read);
            if (count == 0) throw new EndOfStreamException();
            read += count;
        }
        return Parse(data, local);
    }

    public static Dictionary<string,string> Parse(ReadOnlyMemory<byte> data, bool local = false)
    {
        if (data.Length > MaxSize) throw new InvalidDataException("Story dictionary is too large.");
        if (data.Span.StartsWith(new byte[] { 0xef, 0xbb, 0xbf })) data = data[3..];
        using var json = JsonDocument.Parse(data);
        if (json.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Expected a story dictionary object.");
        var result = new Dictionary<string,string>(StringComparer.Ordinal);
        foreach (var pair in json.RootElement.EnumerateObject())
        {
            if (pair.Value.ValueKind is not (JsonValueKind.Null or JsonValueKind.String))
                throw new InvalidDataException("A translation must be a string.");
            var value = pair.Value.GetString();
            if (string.IsNullOrWhiteSpace(pair.Name) || string.IsNullOrWhiteSpace(value))
            {
                // Community exports may include a row before it has been translated.
                if (local) throw new InvalidDataException("Empty source or translation in a local preview.");
                continue;
            }
            if (!result.TryAdd(pair.Name, value)) throw new InvalidDataException("Duplicate story translation.");
        }
        if (result.Count == 0) throw new InvalidDataException("Empty story dictionary.");
        return result;
    }
}
