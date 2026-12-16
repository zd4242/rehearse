using System.IO;
using System.Threading;
using Rehearse.Core;
using Rehearse.Services.Contracts;
using Velopack;
using Velopack.Sources;

namespace Rehearse.Services;

/// <summary>
/// Looks for newer releases on GitHub and downloads them through Velopack, which fetches only the patches between
/// versions when it can. Nothing replaces the running app: the update is applied by Velopack's updater once the
/// app has exited (<see cref="ApplyPendingOnExit"/>).
/// </summary>
public sealed class AppUpdateService : IAppUpdateService
{
    // Set once a download is checked and ready, for the app's way out.
    private static VelopackAsset? _pendingAsset;
    private static UpdateManager? _pendingManager;
    private static bool _restart;

    private readonly UpdateManager _manager;
    private UpdateInfo? _latest;

    public AppUpdateService()
    {
        _manager = new UpdateManager(new GithubSource(AppVersion.RepoUrl, accessToken: null, prerelease: false));
        if (_manager.IsInstalled && _manager.UpdatePendingRestart is { } pending)
        {
            _pendingAsset = pending;
            _pendingManager = _manager;
        }
    }

    public bool IsInstalled => _manager.IsInstalled;

    public string? CurrentVersion => _manager.IsInstalled ? _manager.CurrentVersion?.ToString() : null;

    public string Edition => File.Exists(Path.Combine(AppContext.BaseDirectory, "ffmpeg", "ffmpeg.exe")) ? "With FFmpeg" : "Standard";

    public string? PendingVersion => _pendingAsset?.Version.ToString();

    public async Task<AvailableAppUpdate?> CheckAsync(CancellationToken cancellationToken = default)
    {
        var info = await _manager.CheckForUpdatesAsync().WaitAsync(cancellationToken);
        _latest = info;
        if (info is null)
            return null;

        var isDelta = info.DeltasToTarget.Length > 0;
        var bytes = isDelta ? info.DeltasToTarget.Sum(delta => delta.Size) : info.TargetFullRelease.Size;
        var version = info.TargetFullRelease.Version.ToString();
        return new AvailableAppUpdate(version, AppVersion.ReleaseUrlFor(version), bytes, isDelta);
    }

    public async Task DownloadAsync(AvailableAppUpdate update, IProgress<int>? progress, CancellationToken cancellationToken = default)
    {
        if (_latest is not { } info || info.TargetFullRelease.Version.ToString() != update.Version)
            throw new InvalidOperationException("Check for updates before downloading one.");

        await _manager.DownloadUpdatesAsync(info, percent => progress?.Report(percent), cancellationToken);
        _pendingAsset = info.TargetFullRelease;
        _pendingManager = _manager;
    }

    public void RestartAfterExit(bool restart = true) => _restart = restart;

    /// <summary>
    /// Called once the app has shut down and saved everything: hands the downloaded version to Velopack's updater,
    /// which waits for this process to exit, swaps the versions, and starts the new one if a restart was asked for.
    /// </summary>
    public static void ApplyPendingOnExit()
    {
        if (_pendingAsset is null || _pendingManager is null)
            return;

        try
        {
            _pendingManager.WaitExitThenApplyUpdates(_pendingAsset, silent: true, restart: _restart);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            // The downloaded version stays staged and is offered again next start.
        }
    }
}
