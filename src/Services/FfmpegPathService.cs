using System.Diagnostics;
using System.IO;
using System.Threading;
using Rehearse.Services.Contracts;

namespace Rehearse.Services;

public sealed class FfmpegPathService : IFfmpegPathService
{
    private const string _bundledFolderName = "ffmpeg";
    private static readonly TimeSpan _probeTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Always uses the bare names, for code that runs without the app's settings.</summary>
    public static IFfmpegPathService PathOnly { get; } = new FfmpegPathService(null, null);

    private readonly ISettingsService? _settings;
    private readonly string? _bundledDirectory;

    public FfmpegPathService(ISettingsService settings)
        : this(settings, Path.Combine(AppContext.BaseDirectory, _bundledFolderName))
    {
    }

    internal FfmpegPathService(ISettingsService? settings, string? bundledDirectory)
    {
        _settings = settings;
        _bundledDirectory = bundledDirectory;
    }

    public string FfmpegPath => Resolve("ffmpeg").Path ?? "ffmpeg";

    public string FfprobePath => Resolve("ffprobe").Path ?? "ffprobe";

    public string BinaryFolder => Path.GetDirectoryName(Resolve("ffmpeg").Path) ?? string.Empty;

    public async Task<FfmpegStatus> CheckStatusAsync(CancellationToken cancellationToken = default)
    {
        var ffmpeg = Resolve("ffmpeg");
        var ffprobe = Resolve("ffprobe");

        var ffmpegVersion = ffmpeg.Path is null ? null : await ReadVersionLineAsync(ffmpeg.Path, cancellationToken);
        var ffprobeVersion = ffprobe.Path is null ? null : await ReadVersionLineAsync(ffprobe.Path, cancellationToken);

        var source = ffmpegVersion is not null ? ffmpeg.Source : ffprobeVersion is not null ? ffprobe.Source : FfmpegSource.NotFound;
        return new FfmpegStatus(
            ffmpegVersion is not null,
            ffprobeVersion is not null,
            source,
            ffmpeg.Path,
            ffprobe.Path,
            ffmpegVersion);
    }

    private (string? Path, FfmpegSource Source) Resolve(string tool)
    {
        var fileName = OperatingSystem.IsWindows() ? tool + ".exe" : tool;

        if (CustomDirectory() is { } custom && Path.Combine(custom, fileName) is var customPath && File.Exists(customPath))
            return (customPath, FfmpegSource.Custom);

        if (_bundledDirectory is not null && Path.Combine(_bundledDirectory, fileName) is var bundledPath && File.Exists(bundledPath))
            return (bundledPath, FfmpegSource.Bundled);

        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(directory.Trim().Trim('"'), fileName);
                if (File.Exists(candidate))
                    return (candidate, FfmpegSource.SystemPath);
            }
            catch (ArgumentException)
            {
                // A malformed PATH entry.
            }
        }

        return (null, FfmpegSource.NotFound);
    }

    /// <summary>The setting may name the folder, or the ffmpeg executable inside it.</summary>
    private string? CustomDirectory()
    {
        var configured = _settings?.Current.FfmpegDirectory?.Trim().Trim('"');
        if (string.IsNullOrEmpty(configured))
            return null;

        return File.Exists(configured) ? Path.GetDirectoryName(configured) : configured;
    }

    private static async Task<string?> ReadVersionLineAsync(string executable, CancellationToken cancellationToken)
    {
        try
        {
            var psi = new ProcessStartInfo(executable, "-version")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var process = Process.Start(psi);
            if (process is null)
                return null;

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_probeTimeout);
            try
            {
                var output = await process.StandardOutput.ReadToEndAsync(timeout.Token);
                await process.WaitForExitAsync(timeout.Token);
                return process.ExitCode == 0 ? output.Split('\n', 2)[0].Trim() : null;
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // Already gone.
                }

                cancellationToken.ThrowIfCancellationRequested();
                return null;
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }
}
