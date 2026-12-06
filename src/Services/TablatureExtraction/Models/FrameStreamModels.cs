namespace Rehearse.Services.TablatureExtraction.Models;

public sealed record VideoStreamProbe(int Width, int Height, double DurationSeconds);

/// <param name="StartSeconds">Position in the video of the first frame.</param>
/// <param name="EndSeconds">Position to stop at, or null to read to the end of the video.</param>
/// <param name="FramesPerSecond">Sampling rate of the frames delivered.</param>
/// <param name="SourceWidth">Width of the source video, needed to size the frame buffers.</param>
/// <param name="SourceHeight">Height of the source video, needed to size the frame buffers.</param>
/// <param name="Crop">Region of the source video to deliver, or null for the whole frame.</param>
/// <param name="ScaleToWidth">Downscales the delivered region to this width, or null to keep it native.</param>
public sealed record FrameStreamRequest(
    double StartSeconds,
    double? EndSeconds,
    double FramesPerSecond,
    int SourceWidth,
    int SourceHeight,
    ImageRect? Crop = null,
    int? ScaleToWidth = null)
{
    public (int Width, int Height) OutputSize
    {
        get
        {
            var region = (Crop ?? new ImageRect(0, 0, SourceWidth, SourceHeight)).Clamp(SourceWidth, SourceHeight);
            if (ScaleToWidth is not { } targetWidth || targetWidth <= 0 || targetWidth >= region.Width)
                return (region.Width, region.Height);

            var scaledHeight = Math.Max(1, (int)Math.Round((double)region.Height * targetWidth / region.Width));
            return (targetWidth, scaledHeight);
        }
    }
}
