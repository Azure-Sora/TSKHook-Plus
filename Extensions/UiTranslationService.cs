using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace TSKHook;

internal static class UiTranslationService
{
    private static readonly ConcurrentDictionary<string, byte> LoggedApis = new(StringComparer.Ordinal);
    private static UiTranslationIndex translations = UiTranslationIndex.Empty;
    private static readonly UiBannerCatalog[] Banners = new UiBannerCatalog[Enum.GetValues<UiBannerKind>().Length];
    private static readonly UiListTitles[] ListTitles = new UiListTitles[Enum.GetValues<UiListKind>().Length];
    private static readonly Action<UiListTitles> PublishTitles = titles =>
        Volatile.Write(ref ListTitles[(int)titles.Kind],titles);
    internal static UiListTitles CurrentTitles(UiListKind kind) => Volatile.Read(ref ListTitles[(int)kind]);
    private static int bannerRevision;
    internal static int BannerRevision => Volatile.Read(ref bannerRevision);
    internal static UiBannerCatalog HomeBanners => Volatile.Read(ref Banners[(int)UiBannerKind.Home]);
    internal static UiBannerCatalog RecruitBanners => Volatile.Read(ref Banners[(int)UiBannerKind.Gacha]);
    private static readonly Action<UiBannerCatalog> PublishBanners = catalog =>
    {
        Volatile.Write(ref Banners[(int)catalog.Kind],catalog);
        Interlocked.Increment(ref bannerRevision);
    };
    internal static string BannerTitle(string sprite, UiBannerKind kind, ChineseScript script) =>
        Volatile.Read(ref Banners[(int)kind])?
            .Resolve(sprite,Volatile.Read(ref translations),script);
    private static RenderedTextCache rendered = new(UiTranslationIndex.Empty);
    private static UiLocalLabels localLabels = UiLocalLabels.Empty;
    private static int renderedRevision;
    internal static int RenderedRevision => Volatile.Read(ref renderedRevision);
    internal static bool HasHandbook => Volatile.Read(ref translations).HandbookCount != 0;
    internal static string HandbookPayload(string[][] menu, out int articles, out int labels) =>
        UiHandbook.Payload(menu,Volatile.Read(ref translations),localLabels,TSKConfig.Settings.Script.Value,out articles,out labels);
    private static long translatedResponses;
    private static long translatedTexts;
    private static long inspectedResponses;
    private static long renderedTextFallbacks;
    private static int errorCount;
    private static int shutdownLogged;

    internal static void Install(UiTranslationIndex index, string path)
    {
        Volatile.Write(ref translations,index);
        Volatile.Write(ref rendered,new RenderedTextCache(index, labels: localLabels));
        Interlocked.Increment(ref renderedRevision);
        LoggedApis.Clear();
        Plugin.Global.Log.LogInfo($"[UI Translation] Loaded {index.ExactCount} entries from {Path.GetFileName(path)}; ambiguous hashes excluded: {index.AmbiguousSourceHashCount}.");
    }

    // Like Install, publish on the game thread. Do not rebuild the network
    // translation index or reload PNGs just because one label changed.
    internal static void InstallLabels(UiLocalLabels labels)
    {
        if (localLabels == labels) return;
        localLabels = labels;
        Volatile.Write(ref rendered,new RenderedTextCache(Volatile.Read(ref translations),labels: labels));
        Interlocked.Increment(ref renderedRevision);
        Plugin.Global.Log.LogInfo($"[UI Translation] Active local display labels: {labels.Entries.Count}.");
    }

    internal static string TranslateResponse(string apiName, string formattedResponse)
    {
        if (string.IsNullOrWhiteSpace(formattedResponse)) return formattedResponse;
        var trimmed = formattedResponse.AsSpan().TrimStart();
        if (trimmed.Length == 0 || trimmed[0] is not ('{' or '['))
        {
            return formattedResponse;
        }

        var snapshot = Volatile.Read(ref translations);
        if (!TSKConfig.TranslationEnabled || !TSKConfig.UiTranslationEnabled || snapshot.ExactCount == 0)
        {
            UiTextCaptureService.Observe(apiName,formattedResponse);
            return formattedResponse;
        }

        try
        {
            var replacements = 0;
            var hashFallbacks = 0;
            try
            {
                if (!UiJsonTranslator.TryTranslate(apiName, formattedResponse, snapshot,
                        out var result, out replacements, out hashFallbacks, TSKConfig.Settings.Script.Value,
                        PublishBanners, UiTextCaptureService.BeginResponse(), PublishTitles))
                {
                    return formattedResponse;
                }

                Interlocked.Increment(ref translatedResponses);
                Interlocked.Add(ref translatedTexts, replacements);
                if (LoggedApis.TryAdd(apiName, 0))
                {
                    Plugin.Global.Log.LogInfo(
                        $"[UI Translation] {apiName}: replaced {replacements} text values " +
                        $"({hashFallbacks} by safe source-hash fallback; first translated response). ");
                }
                return result;
            }
            finally
            {
                Interlocked.Increment(ref inspectedResponses);
            }
        }
        catch (JsonException exception)
        {
            LogLimitedError(apiName, exception.Message);
            return formattedResponse;
        }
        catch (Exception exception)
        {
            LogLimitedError(apiName, exception.ToString());
            return formattedResponse;
        }
    }

    internal static bool TryTranslateRenderedText(string source, out string translation)
    {
        translation = null;
        if (!TSKConfig.TranslationEnabled || !TSKConfig.UiTranslationEnabled)
        {
            return false;
        }

        var found = Volatile.Read(ref rendered).TryTranslate(source,TSKConfig.Settings.Script.Value,out translation,out _);
        if (!found)
        {
            return false;
        }

        Interlocked.Increment(ref renderedTextFallbacks);
        return true;
    }

    internal static string ConvertText(string text) => ChineseTextConverter.Convert(text, TSKConfig.Settings.Script.Value);

    internal static void Shutdown()
    {
        if (Interlocked.Exchange(ref shutdownLogged, 1) != 0)
        {
            return;
        }

        Plugin.Global.Log.LogInfo(
            $"[UI Translation] Stopped. Translated responses: {Interlocked.Read(ref translatedResponses)}, " +
            $"text values: {Interlocked.Read(ref translatedTexts)}, " +
            $"inspected responses: {Interlocked.Read(ref inspectedResponses)}, " +
            $"rendered text fallbacks: {Interlocked.Read(ref renderedTextFallbacks)}, " +
            $"TMP fonts configured: {UiFontFallbackPatch.ProcessedFontCount}, " +
            $"unreadable atlas insertions skipped: {UiFontFallbackPatch.SkippedUnreadableAtlasInsertions}.");
    }

    private static void LogLimitedError(string apiName, string message)
    {
        if (Interlocked.Increment(ref errorCount) <= 5)
        {
            Plugin.Global.Log.LogWarning($"[UI Translation] Could not translate {apiName}: {message}");
        }
    }

}
