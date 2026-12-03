using Avalonia.Media.Imaging;
using Rehearse.Models;
using Rehearse.Services.Contracts;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;

namespace Rehearse.Services;

/// <summary>
/// Fetches YouTube's native storyboard spec for a video and lazily downloads sprite sheets on
/// demand as the user hovers across the timeline. Silently degrades to null on any failure.
/// </summary>
public sealed class YouTubeStoryboardProvider : IDisposable
{
    private readonly ILoggingService _loggingService;
    private readonly HttpClient _httpClient;
    private readonly ConcurrentDictionary<string, YouTubeStoryboardSpec?> _specCache = new(StringComparer.Ordinal);

    public YouTubeStoryboardProvider(ILoggingService loggingService)
    {
        _loggingService = loggingService;
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        _httpClient = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(10)
        };
        _httpClient.DefaultRequestHeaders.TryAddWithoutValidation(
            "User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36");
        _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");
    }

    public async Task<VideoStoryboard?> GetStoryboardAsync(
        string videoId,
        TimeSpan duration,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(videoId) || duration.TotalSeconds < 0.5)
            return null;

        try
        {
            if (!_specCache.TryGetValue(videoId, out var spec))
            {
                spec = await FetchSpecAsync(videoId, duration, cancellationToken).ConfigureAwait(false);
                _specCache[videoId] = spec;
            }

            if (spec == null)
                return null;

            return VideoStoryboard.CreateLazy(
                spec.TileWidth,
                spec.TileHeight,
                spec.Columns,
                spec.Rows,
                spec.IntervalSeconds,
                spec.FrameCount,
                (sheetIndex, ct) => FetchSheetBitmapAsync(spec, sheetIndex, ct));
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            _loggingService.Debug($"YouTube storyboard unavailable for {videoId}: {ex.Message}");
            return null;
        }
    }

    private async Task<YouTubeStoryboardSpec?> FetchSpecAsync(
        string videoId,
        TimeSpan duration,
        CancellationToken cancellationToken)
    {
        var watchUrl = $"https://www.youtube.com/watch?v={Uri.EscapeDataString(videoId)}&hl=en";
        using var response = await _httpClient.GetAsync(watchUrl, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            return null;

        var html = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var rawSpec = YouTubeStoryboardSpecParser.ExtractSpecFromWatchPageHtml(html);
        return YouTubeStoryboardSpecParser.ParseSpec(rawSpec, duration);
    }

    private async Task<Bitmap?> FetchSheetBitmapAsync(
        YouTubeStoryboardSpec spec,
        int sheetIndex,
        CancellationToken cancellationToken)
    {
        var url = spec.GetSheetUrl(sheetIndex);
        using var response = await _httpClient.GetAsync(url, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            return null;

        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        if (bytes.Length == 0)
            return null;

        using var ms = new MemoryStream(bytes, writable: false);
        return new Bitmap(ms);
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}
