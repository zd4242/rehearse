using System.Threading;
using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Services.TablatureExtraction.Contracts;

public interface IVideoFrameStreamReader
{
    /// <summary>
    /// Inspects the video's dimensions and duration without decoding it. Throws when the video
    /// can't be read, including when FFmpeg is unavailable.
    /// </summary>
    Task<VideoStreamProbe> ProbeAsync(string videoPath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Decodes frames at the requested rate, cropped and scaled as asked, as the consumer pulls
    /// them. Stopping enumeration early ends the underlying decode.
    /// </summary>
    IAsyncEnumerable<VideoFrame> ReadFramesAsync(
        string videoPath,
        FrameStreamRequest request,
        CancellationToken cancellationToken = default);
}
