namespace Rehearse.Services.TablatureExtraction.Models;

public enum TablatureExtractionStage
{
    Scanning,
    Extracting,
    Cleaning,
    Deduplicating,
    Stitching
}

public sealed record TablatureExtractionProgress(TablatureExtractionStage Stage, double Fraction);

/// <param name="StartSeconds">Start of the part of the video to look in.</param>
/// <param name="EndSeconds">End of the part of the video to look in, or null for the rest of the video.</param>
/// <param name="SampleCount">How many frames to sample across the range when looking for tablature.</param>
/// <param name="SampleMaxWidth">Frames are downscaled to at most this width for detection.</param>
public sealed record TablatureScanOptions(
    double StartSeconds = 0,
    double? EndSeconds = null,
    int SampleCount = 24,
    int SampleMaxWidth = 1280);

/// <summary>
/// The detected tablature regions, in source video pixels.
/// </summary>
public sealed record TablatureScanResult(VideoStreamProbe Video, TablatureRegionProposal Proposal);

/// <param name="PrimaryRect">Source video region of the first (or only) tablature line slot.</param>
/// <param name="SecondaryRect">Source video region of the second slot in two-line alternating layouts.</param>
/// <param name="FramesPerSecond">How often the video is sampled while looking for line changes.</param>
public sealed record TablatureExtractionRequest(
    ImageRect PrimaryRect,
    ImageRect? SecondaryRect = null,
    double StartSeconds = 0,
    double? EndSeconds = null,
    double FramesPerSecond = 2.0,
    LineExtractionOptions? LineOptions = null);
