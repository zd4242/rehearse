using System.Threading;

namespace Rehearse.Services.Contracts;

/// <param name="Version">"1.2.0".</param>
/// <param name="DownloadBytes">What taking it brings in: the patches when it can be reached by patching, else the whole package.</param>
/// <param name="IsDelta">The download is patches against the installed version.</param>
public sealed record AvailableAppUpdate(string Version, string ReleaseUrl, long DownloadBytes, bool IsDelta);

public interface IAppUpdateService
{
    /// <summary>Running from an installer-made copy that can replace itself; false for a build run from source.</summary>
    bool IsInstalled { get; }

    /// <summary>The version running, "1.2.0"; null when this isn't an installed release.</summary>
    string? CurrentVersion { get; }

    /// <summary>"Standard" or "With FFmpeg".</summary>
    string Edition { get; }

    /// <summary>A version already downloaded, waiting for the app to close; null when there is none.</summary>
    string? PendingVersion { get; }

    /// <summary>The newer release, or null when this is the newest. Throws when the releases can't be read.</summary>
    Task<AvailableAppUpdate?> CheckAsync(CancellationToken cancellationToken = default);

    /// <summary>Downloads and verifies the update; it is installed once the app has closed.</summary>
    Task DownloadAsync(AvailableAppUpdate update, IProgress<int>? progress, CancellationToken cancellationToken = default);

    /// <summary>Whether the new version starts straight away once it's installed.</summary>
    void RestartAfterExit(bool restart = true);
}
