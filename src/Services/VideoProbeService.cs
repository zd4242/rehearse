using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using Rehearse.Models.Storage;
using Rehearse.Services.Contracts;

namespace Rehearse.Services;

public sealed class VideoProbeService : IVideoProbeService
{
    private readonly ILoggingService _loggingService;
    private readonly string _cacheDirectory;
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _videoLocks = new();
    private readonly IFfmpegPathService _ffmpegPaths;
    private bool _ffprobeUnavailableLogged;

    public VideoProbeService(ILoggingService loggingService, AppDataPaths? paths = null, IFfmpegPathService? ffmpegPaths = null)
    {
        _loggingService = loggingService;
        _ffmpegPaths = ffmpegPaths ?? FfmpegPathService.PathOnly;
        _cacheDirectory = (paths ?? AppDataPaths.Default).VideoMetaCacheDirectory;
        Directory.CreateDirectory(_cacheDirectory);
    }

    public async Task<VideoTechnicalMetadata?> ProbeVideoAsync(
        Guid videoId,
        string videoPath,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(videoPath))
            return null;

        var gate = _videoLocks.GetOrAdd(videoId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var sourceInfo = new FileInfo(videoPath);
            var cachePath = GetCachePath(videoId);

            var cached = TryLoadFromCache(cachePath, sourceInfo);
            if (cached != null)
                return cached;

            var json = await RunFfprobeAsync(videoPath, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json))
                return null;

            var metadata = ParseFfprobeJson(json, sourceInfo.Length, sourceInfo.LastWriteTimeUtc.Ticks);
            if (metadata == null)
                return null;

            try
            {
                Directory.CreateDirectory(_cacheDirectory);
                await AtomicFile.WriteAsync(cachePath, async stream =>
                {
                    await JsonSerializer.SerializeAsync(stream, metadata, cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _loggingService.Warning($"Failed to cache video metadata for {videoId}: {ex.Message}");
            }

            return metadata;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            _loggingService.Warning($"Failed to probe video {videoId}: {ex.Message}");
            return null;
        }
        finally
        {
            gate.Release();
        }
    }

    public void DeleteCachedMetadata(Guid videoId)
    {
        TryDeleteFile(GetCachePath(videoId));
    }

    public void ClearAllCache()
    {
        if (!Directory.Exists(_cacheDirectory))
            return;

        foreach (var file in Directory.EnumerateFiles(_cacheDirectory))
            TryDeleteFile(file);
    }

    private string GetCachePath(Guid videoId) => Path.Combine(_cacheDirectory, $"{videoId}.json");

    public static VideoTechnicalMetadata? TryLoadFromCache(string cachePath, FileInfo sourceInfo)
    {
        if (!File.Exists(cachePath))
            return null;

        try
        {
            var json = File.ReadAllText(cachePath);
            var meta = JsonSerializer.Deserialize<VideoTechnicalMetadata>(json);
            if (meta == null
                || meta.SourceFileLength != sourceInfo.Length
                || meta.SourceLastWriteUtcTicks != sourceInfo.LastWriteTimeUtc.Ticks)
            {
                return null;
            }

            return meta;
        }
        catch
        {
            return null;
        }
    }

    public static VideoTechnicalMetadata? ParseFfprobeJson(
        string json,
        long sourceFileLength,
        long sourceLastWriteUtcTicks)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            int width = 0;
            int height = 0;
            double? frameRate = null;
            string? videoCodec = null;
            string? audioCodec = null;
            int? audioBitrateKbps = null;
            double? durationSeconds = null;

            if (root.TryGetProperty("format", out var formatEl)
                && formatEl.TryGetProperty("duration", out var formatDurEl)
                && TryParseDouble(formatDurEl, out var parsedFormatDuration)
                && parsedFormatDuration > 0)
            {
                durationSeconds = parsedFormatDuration;
            }

            if (root.TryGetProperty("streams", out var streamsEl) && streamsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var stream in streamsEl.EnumerateArray())
                {
                    var codecType = stream.TryGetProperty("codec_type", out var ctEl) ? ctEl.GetString() : null;
                    if (string.Equals(codecType, "video", StringComparison.OrdinalIgnoreCase) && videoCodec == null)
                    {
                        if (stream.TryGetProperty("width", out var wEl) && wEl.TryGetInt32(out var w))
                            width = w;

                        if (stream.TryGetProperty("height", out var hEl) && hEl.TryGetInt32(out var h))
                            height = h;

                        if (stream.TryGetProperty("codec_name", out var cnEl))
                            videoCodec = cnEl.GetString();

                        frameRate = ParseFrameRate(stream);

                        if (durationSeconds == null
                            && stream.TryGetProperty("duration", out var sdEl)
                            && TryParseDouble(sdEl, out var sd)
                            && sd > 0)
                        {
                            durationSeconds = sd;
                        }
                    }
                    else if (string.Equals(codecType, "audio", StringComparison.OrdinalIgnoreCase) && audioCodec == null)
                    {
                        if (stream.TryGetProperty("codec_name", out var acnEl))
                            audioCodec = acnEl.GetString();

                        if (stream.TryGetProperty("bit_rate", out var brEl)
                            && TryParseDouble(brEl, out var bps)
                            && bps > 0)
                        {
                            audioBitrateKbps = (int)Math.Round(bps / 1000.0);
                        }
                    }
                }
            }

            if (width <= 0 && height <= 0 && string.IsNullOrEmpty(videoCodec) && string.IsNullOrEmpty(audioCodec))
                return null;

            return new VideoTechnicalMetadata(
                width,
                height,
                frameRate,
                videoCodec,
                audioCodec,
                audioBitrateKbps,
                durationSeconds,
                sourceFileLength,
                sourceLastWriteUtcTicks);
        }
        catch
        {
            return null;
        }
    }

    private static double? ParseFrameRate(JsonElement stream)
    {
        if (stream.TryGetProperty("avg_frame_rate", out var avgEl)
            && TryParseRational(avgEl.GetString(), out var avg)
            && avg is > 0 and <= 240)
        {
            return Math.Round(avg, 2);
        }

        if (stream.TryGetProperty("r_frame_rate", out var rEl)
            && TryParseRational(rEl.GetString(), out var r)
            && r is > 0 and <= 240)
        {
            return Math.Round(r, 2);
        }

        return null;
    }

    private static bool TryParseRational(string? value, out double result)
    {
        result = 0;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var slashIndex = value.IndexOf('/');
        if (slashIndex < 0)
            return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result);

        var numStr = value[..slashIndex];
        var denStr = value[(slashIndex + 1)..];
        if (!double.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var num)
            || !double.TryParse(denStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var den)
            || den <= 0)
        {
            return false;
        }

        result = num / den;
        return true;
    }

    private static bool TryParseDouble(JsonElement el, out double value)
    {
        if (el.ValueKind == JsonValueKind.Number)
            return el.TryGetDouble(out value);

        if (el.ValueKind == JsonValueKind.String)
            return double.TryParse(el.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

        value = 0;
        return false;
    }

    private async Task<string?> RunFfprobeAsync(string videoPath, CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _ffmpegPaths.FfprobePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("-v");
        psi.ArgumentList.Add("quiet");
        psi.ArgumentList.Add("-print_format");
        psi.ArgumentList.Add("json");
        psi.ArgumentList.Add("-show_format");
        psi.ArgumentList.Add("-show_streams");
        psi.ArgumentList.Add(videoPath);

        Process? proc = null;
        try
        {
            proc = Process.Start(psi);
            if (proc == null)
                return null;

            try
            {
                proc.PriorityClass = ProcessPriorityClass.BelowNormal;
            }
            catch
            {
            }

            using var reg = cancellationToken.Register(() =>
            {
                try
                {
                    if (!proc.HasExited)
                        proc.Kill(entireProcessTree: true);
                }
                catch
                {
                }
            });

            var stdoutTask = proc.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderrTask = proc.StandardError.ReadToEndAsync(cancellationToken);
            await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            _ = await stderrTask.ConfigureAwait(false);

            return proc.ExitCode == 0 ? stdout : null;
        }
        catch (Win32Exception ex)
        {
            if (!_ffprobeUnavailableLogged)
            {
                _ffprobeUnavailableLogged = true;
                _loggingService.Warning($"ffprobe is not available for inspecting local video quality: {ex.Message}");
            }

            return null;
        }
        finally
        {
            proc?.Dispose();
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
