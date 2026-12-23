using System;

namespace TSKHook;

public static class CaptureTextFilter
{
    public static bool ShouldCapture(string path, string value)
    {
        return !IsSensitivePath(path) && IsCandidate(path,value);
    }

    internal static bool IsCandidate(string path,string value) => !string.IsNullOrWhiteSpace(value) &&
        (ContainsJapaneseText(value) || IsEnglishTitle(path,value));

    // Event titles such as "Enjoy with everyone!" can be entirely in English.
    // Limit this exception to structured list titles, never generic TMP/UI text.
    private static bool IsEnglishTitle(string path,string value)
    {
        if (path is not ("$.result.event_list[].quest_name" or "$.result.gacha_list[].gacha_name" or
            "$.result.event_list[].scenario_list[].scenario_name" or "$.result.unit_list[].scenario_list[].scenario_name") ||
            value.Length > 256 || value.IndexOfAny(new[] { '_', '/', '\\', '<', '>', '@' }) >= 0) return false;
        var letters = 0;
        foreach (var character in value)
            if (character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' && ++letters >= 3) return true;
        return false;
    }

    private static bool ContainsJapaneseText(string value)
    {
        foreach (var character in value)
        {
            if (character is >= '\u3040' and <= '\u30ff' or >= '\u3400' and <= '\u4dbf' or >= '\u4e00' and <= '\u9fff')
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsSensitivePath(string path)
    {
        var normalized = path.ToLowerInvariant();
        return normalized.StartsWith("$.user_data", StringComparison.Ordinal) ||
               normalized.Contains(".user_data.", StringComparison.Ordinal) ||
               normalized.Contains(".user_data[]", StringComparison.Ordinal) ||
               normalized.EndsWith(".user_nm", StringComparison.Ordinal) ||
               normalized.EndsWith(".user_name", StringComparison.Ordinal) ||
               normalized.EndsWith(".player_name", StringComparison.Ordinal) ||
               normalized.EndsWith(".nickname", StringComparison.Ordinal) ||
               normalized.EndsWith(".comment", StringComparison.Ordinal) ||
               normalized.EndsWith(".user_comment", StringComparison.Ordinal) ||
               normalized.EndsWith(".message", StringComparison.Ordinal) ||
               normalized.EndsWith(".profile_text", StringComparison.Ordinal) ||
               normalized.EndsWith(".introduction", StringComparison.Ordinal);
    }
}
