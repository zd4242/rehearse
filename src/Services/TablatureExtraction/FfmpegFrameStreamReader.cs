using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using Rehearse.Services.Contracts;
using Rehearse.Services.TablatureExtraction.Contracts;
using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Services.TablatureExtraction;

/// <summary>
/// Streams cropped, downscaled BGR24 frames out of FFmpeg's stdout so no frame ever touches disk.
/// </summary>
public sealed class FfmpegFrameStreamReader : IVideoFrameStreamReader
{
    private readonly IFfmpegPathService _ffmpegPaths;

    public FfmpegFrameStreamReader(IFfmpegPathService? ffmpegPaths = null)
    {
        _ffmpegPaths = ffmpegPaths ?? FfmpegPathService.PathOnly;
    }

    private const string _ffmpegMissingMessage = "FFmpeg was not found. Install FFmpeg, or set its folder in Settings > Updates & Tools, to extract tablature from videos.";

    public async Task<VideoStreamProbe> ProbeAsync(string videoPath, CancellationToken cancellationToken = default)
    {
        var psi = CreateProcessStartInfo(_ffmpegPaths.FfprobePath);
        psi.ArgumentList.Add("-v");
        psi.ArgumentList.Add("quiet");
        psi.ArgumentList.Add("-print_format");
        psi.ArgumentList.Add("json");
        psi.ArgumentList.Add("-show_format");
        psi.ArgumentList.Add("-show_streams");
        psi.ArgumentList.Add(videoPath);

        using var proc = StartProcess(psi, _ffmpegMissingMessage);
        using var registration = RegisterKill(proc, cancellationToken);

        var stdoutTask = proc.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = proc.StandardError.ReadToEndAsync(cancellationToken);
        await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        var stdout = await stdoutTask.ConfigureAwait(false);
        await stderrTask.ConfigureAwait(false);

        var metadata = proc.ExitCode == 0 ? VideoProbeService.ParseFfprobeJson(stdout, 0, 0) : null;
        if (metadata == null || metadata.Width <= 0 || metadata.Height <= 0)
            throw new InvalidOperationException("The video could not be read.");

        return new VideoStreamProbe(metadata.Width, metadata.Height, metadata.DurationSeconds ?? 0);
    }

    public async IAsyncEnumerable<VideoFrame> ReadFramesAsync(
        string videoPath,
        FrameStreamRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var (width, height) = request.OutputSize;
        var psi = CreateProcessStartInfo(_ffmpegPaths.FfmpegPath);
        foreach (var argument in BuildArguments(videoPath, request))
            psi.ArgumentList.Add(argument);

        using var proc = StartProcess(psi, _ffmpegMissingMessage);
        using var registration = RegisterKill(proc, cancellationToken);
        var stderrTask = proc.StandardError.ReadToEndAsync(CancellationToken.None);

        try
        {
            await foreach (var frame in ReadFramesFromStreamAsync(
                               proc.StandardOutput.BaseStream,
                               width,
                               height,
                               request.FramesPerSecond,
                               request.StartSeconds,
                               cancellationToken).ConfigureAwait(false))
            {
                yield return frame;
            }

            await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            if (proc.ExitCode != 0)
            {
                var errorText = await stderrTask.ConfigureAwait(false);
                throw new InvalidOperationException($"FFmpeg failed to decode the video: {errorText.Trim()}");
            }
        }
        finally
        {
            Kill(proc);
        }
    }

    public static IReadOnlyList<string> BuildArguments(string videoPath, FrameStreamRequest request)
    {
        var args = new List<string> { "-nostdin", "-loglevel", "error" };

        if (request.StartSeconds > 0)
        {
            args.Add("-ss");
            args.Add(FormatNumber(request.StartSeconds));
        }

        if (request.EndSeconds is { } end && end > request.StartSeconds)
        {
            args.Add("-t");
            args.Add(FormatNumber(end - request.StartSeconds));
        }

        args.Add("-i");
        args.Add(videoPath);

        // Sampling first discards unneeded frames before the costlier format, crop, and scale run.
        var filters = new List<string> { $"fps={FormatNumber(request.FramesPerSecond)}" };

        if (request.Crop is { } crop)
        {
            // Convert to bgr24 before cropping with exact=1 so yuv420p chroma subsampling never
            // silently rounds odd crop dimensions down and desynchronizes the raw frame stream.
            var clamped = crop.Clamp(request.SourceWidth, request.SourceHeight);
            filters.Add("format=bgr24");
            filters.Add($"crop={clamped.Width}:{clamped.Height}:{clamped.X}:{clamped.Y}:exact=1");
        }

        var (outWidth, outHeight) = request.OutputSize;
        var regionWidth = request.Crop?.Clamp(request.SourceWidth, request.SourceHeight).Width ?? request.SourceWidth;
        if (outWidth != regionWidth)
            filters.Add($"scale={outWidth}:{outHeight}:flags=area");

        args.Add("-an");
        args.Add("-sn");
        args.Add("-vf");
        args.Add(string.Join(',', filters));
        args.Add("-f");
        args.Add("rawvideo");
        args.Add("-pix_fmt");
        args.Add("bgr24");
        args.Add("pipe:1");
        return args;
    }

    /// <summary>
    /// Reads back-to-back packed BGR24 frames of a fixed size until the stream ends. A trailing
    /// partial frame, such as one cut short by a killed decoder, is dropped.
    /// </summary>
    public static async IAsyncEnumerable<VideoFrame> ReadFramesFromStreamAsync(
        Stream stream,
        int width,
        int height,
        double framesPerSecond,
        double startSeconds,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var frameBytes = width * height * 3;
        var index = 0;

        while (true)
        {
            // Each frame owns its buffer because consumers hold on to frames beyond the next read.
            var buffer = new byte[frameBytes];
            if (!await TryFillAsync(stream, buffer, cancellationToken).ConfigureAwait(false))
                yield break;

            yield return new VideoFrame(
                startSeconds + index / framesPerSecond,
                new BgrImage(width, height, buffer));
            index++;
        }
    }

    private static async Task<bool> TryFillAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        var filled = 0;
        while (filled < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(filled), cancellationToken).ConfigureAwait(false);
            if (read == 0)
                return false;

            filled += read;
        }

        return true;
    }

    private static string FormatNumber(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    private static ProcessStartInfo CreateProcessStartInfo(string fileName) => new()
    {
        FileName = fileName,
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true
    };

    private static Process StartProcess(ProcessStartInfo psi, string missingMessage)
    {
        try
        {
            var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {psi.FileName}.");

            try
            {
                proc.PriorityClass = ProcessPriorityClass.BelowNormal;
            }
            catch
            {
                // Process may exit before priority is set.
            }

            return proc;
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException(missingMessage, ex);
        }
    }

    private static CancellationTokenRegistration RegisterKill(Process proc, CancellationToken cancellationToken)
    {
        return cancellationToken.Register(() => Kill(proc));
    }

    private static void Kill(Process proc)
    {
        try
        {
            if (!proc.HasExited)
                proc.Kill(entireProcessTree: true);
        }
        catch
        {
            // Already exited or disposed.
        }
    }
}
