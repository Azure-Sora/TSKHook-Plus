using System;
using System.Buffers;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TSKHook;

public delegate void UiSourceObserver(string apiName, string path, string source,
    IReadOnlyDictionary<string,string> context, string sourceHash);

public static class UiJsonTranslator
{
    public static bool TryTranslate(string apiName, string json,
        UiTranslationIndex translations,
        out string translatedJson, out int replacementCount, out int hashFallbackCount,
        ChineseScript script = ChineseScript.Original, Action<UiBannerCatalog> publishBanners = null,
        UiSourceObserver observeSource = null, Action<UiListTitles> publishTitles = null)
    {
        translatedJson = json;
        replacementCount = 0;
        hashFallbackCount = 0;
        if (string.IsNullOrWhiteSpace(json) || translations == null || translations.ExactCount == 0)
        {
            return false;
        }

        using var document = JsonDocument.Parse(json);
        var titles = publishTitles == null ? null : UiListTitles.Begin(apiName);
        var buffer = new ArrayBufferWriter<byte>(Encoding.UTF8.GetByteCount(json));
        using (var writer = new Utf8JsonWriter(buffer))
        {
            Rewrite(apiName, "$", document.RootElement,
                new Dictionary<string, string>(StringComparer.Ordinal), translations, writer,
                ref replacementCount, ref hashFallbackCount, script, observeSource, titles);
        }

        if (publishBanners != null && UiBannerCatalog.Read(apiName,document.RootElement) is { } catalog)
            publishBanners(catalog);
        if (titles != null) publishTitles(titles);
        if (replacementCount == 0)
        {
            return false;
        }

        translatedJson = Encoding.UTF8.GetString(buffer.WrittenSpan);
        return true;
    }

    private static void Rewrite(string apiName, string path, JsonElement element,
        IReadOnlyDictionary<string, string> inheritedContext,
        UiTranslationIndex translations,
        Utf8JsonWriter writer, ref int replacementCount, ref int hashFallbackCount, ChineseScript script,
        UiSourceObserver observeSource, UiListTitles titles)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var objectContext = UiJsonContext.Extend(inheritedContext, element);
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject())
                {
                    writer.WritePropertyName(property.Name);
                    Rewrite(apiName, path + "." + property.Name, property.Value, objectContext,
                        translations, writer, ref replacementCount, ref hashFallbackCount, script, observeSource, titles);
                }
                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    Rewrite(apiName, path + "[]", item, inheritedContext,
                        translations, writer, ref replacementCount, ref hashFallbackCount, script, observeSource, titles);
                }
                writer.WriteEndArray();
                break;

            case JsonValueKind.String:
                var source = element.GetString();
                if (string.IsNullOrEmpty(source) || CaptureTextFilter.IsSensitivePath(path))
                {
                    writer.WriteStringValue(source);
                    break;
                }
                // The optional local recorder needs the original, including
                // untranslated labels. Share this traversal, context and hash.
                var sourceHash = Sha256(source);
                if (observeSource != null && CaptureTextFilter.IsCandidate(path,source))
                    observeSource(apiName,path,source,inheritedContext,sourceHash);
                if (!TranslationProtection.IsProtectedPath(apiName, path) && TryGetTranslation(apiName, path, source,
                        sourceHash,inheritedContext, translations, out var translation, out var usedHashFallback))
                {
                    var displayed = ChineseTextConverter.Convert(translation, script);
                    writer.WriteStringValue(displayed);
                    titles?.Observe(path,source,sourceHash,translation,displayed,translations);
                    replacementCount++;
                    if (usedHashFallback)
                    {
                        hashFallbackCount++;
                    }
                }
                else
                {
                    writer.WriteStringValue(source);
                    titles?.Observe(path,source,sourceHash,null,source,translations);
                }
                break;

            default:
                element.WriteTo(writer);
                break;
        }
    }

    private static bool TryGetTranslation(string apiName, string path, string source, string sourceHash,
        IReadOnlyDictionary<string, string> context,
        UiTranslationIndex translations,
        out string translation, out bool usedHashFallback)
    {
        var descriptor = UiTextKeyBuilder.Build(apiName, path, source, sourceHash, context);
        return translations.TryGet(descriptor.Key, sourceHash, out translation, out usedHashFallback);
    }

    public static string Sha256(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}

public sealed record UiRuntimeTranslation(string SourceHash, string Translation,
    bool RenderedOnly = false, string SourceTemplate = null);
