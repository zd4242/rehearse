using System.Threading;
using Rehearse.Models.Media;
using Rehearse.Models;

namespace Rehearse.Services.TablatureExtraction.Contracts;

/// <summary>
/// A video on local disk that extraction can read. Disposing removes it if it was fetched just
/// for extraction, and does nothing to a video the song already owns.
/// </summary>
public sealed class ResolvedVideoSource(string path, bool isTemporary, Action? cleanup = null) : IAsyncDisposable
{
    public string Path { get; } = path;
    public bool IsTemporary { get; } = isTemporary;

    public ValueTask DisposeAsync()
    {
        cleanup?.Invoke();
        return ValueTask.CompletedTask;
    }
}

public interface ITablatureVideoSourceResolver
{
    /// <summary>
    /// Finds a readable local file for the video tab: its own file for a local video, an existing
    /// local copy of the same YouTube video where the song has one, or otherwise a temporary
    /// video-only download. Throws when none can be obtained.
    /// </summary>
    Task<ResolvedVideoSource> ResolveAsync(
        Song song,
        VideoMediaBase media,
        IProgress<double>? downloadProgress = null,
        CancellationToken cancellationToken = default);
}
