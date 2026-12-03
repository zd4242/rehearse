using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Rehearse.Services;

public sealed record YouTubeStoryboardSpec(
    string BaseUrl,
    int LevelIndex,
    int TileWidth,
    int TileHeight,
    int FrameCount,
    int Columns,
    int Rows,
    double IntervalSeconds,
    string SheetNameTemplate,
    string Sigh)
{
    public string GetSheetUrl(int sheetIndex)
    {
        var sheetName = SheetNameTemplate.Replace("$M", sheetIndex.ToString(CultureInfo.InvariantCulture));
        var url = BaseUrl
            .Replace("$L", LevelIndex.ToString(CultureInfo.InvariantCulture))
            .Replace("$N", sheetName);

        var separator = url.Contains('?') ? "&" : "?";
        return $"{url}{separator}sigh={Uri.EscapeDataString(Sigh)}";
    }
}

/// <summary>
/// Extracts and parses YouTube's <c>playerStoryboardSpecRenderer.spec</c> string from watch-page HTML.
/// </summary>
public static partial class YouTubeStoryboardSpecParser
{
    private const int _maxPreferredTileWidth = 320;
    private const int _minPreferredTileWidth = 100;

    [GeneratedRegex(@"""playerStoryboardSpecRenderer""\s*:\s*\{\s*""spec""\s*:\s*""((?:\\.|[^""\\])*)""", RegexOptions.CultureInvariant)]
    private static partial Regex StoryboardSpecRegex();

    public static string? ExtractSpecFromWatchPageHtml(string html)
    {
        if (string.IsNullOrEmpty(html))
            return null;

        var match = StoryboardSpecRegex().Match(html);
        if (!match.Success || match.Groups.Count < 2)
            return null;

        var rawJsonString = $"\"{match.Groups[1].Value}\"";
        try
        {
            return JsonSerializer.Deserialize<string>(rawJsonString);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static YouTubeStoryboardSpec? ParseSpec(string? spec, TimeSpan videoDuration)
    {
        if (string.IsNullOrWhiteSpace(spec))
            return null;

        var segments = spec.Split('|');
        if (segments.Length < 2)
            return null;

        var baseUrl = segments[0];
        if (!baseUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            return null;

        // Strip any trailing '#' artifact left in the base URL.
        baseUrl = baseUrl.TrimEnd('#');

        YouTubeStoryboardSpec? bestPreferred = null;
        YouTubeStoryboardSpec? bestFallback = null;

        for (int i = 1; i < segments.Length; i++)
        {
            var levelIndex = i - 1;
            var parts = segments[i].Split('#');
            if (parts.Length < 8)
                continue;

            if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var width) || width <= 0)
                continue;
            if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var height) || height <= 0)
                continue;
            if (!int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var frameCount) || frameCount <= 0)
                continue;
            if (!int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out var cols) || cols <= 0)
                continue;
            if (!int.TryParse(parts[4], NumberStyles.None, CultureInfo.InvariantCulture, out var rows) || rows <= 0)
                continue;
            if (!double.TryParse(parts[5], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var intervalMs) || intervalMs < 0)
                continue;

            var sheetNameTemplate = parts[6];
            var sigh = parts[7];
            if (string.IsNullOrEmpty(sheetNameTemplate) || string.IsNullOrEmpty(sigh))
                continue;

            var intervalSec = intervalMs > 0
                ? intervalMs / 1000.0
                : (videoDuration.TotalSeconds > 0 ? videoDuration.TotalSeconds / frameCount : 2.0);

            if (intervalSec <= 0)
                continue;

            var candidate = new YouTubeStoryboardSpec(
                baseUrl, levelIndex, width, height, frameCount, cols, rows, intervalSec, sheetNameTemplate, sigh);

            if (width >= _minPreferredTileWidth && width <= _maxPreferredTileWidth)
            {
                if (bestPreferred == null || candidate.TileWidth > bestPreferred.TileWidth)
                    bestPreferred = candidate;
            }
            else if (width <= _maxPreferredTileWidth)
            {
                if (bestFallback == null || candidate.TileWidth > bestFallback.TileWidth)
                    bestFallback = candidate;
            }
            else if (bestFallback == null)
            {
                bestFallback = candidate;
            }
        }

        return bestPreferred ?? bestFallback;
    }
}
