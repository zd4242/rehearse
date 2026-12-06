using System.Threading;
using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Services.TablatureExtraction.Contracts;

/// <summary>
/// Detects tablature staff bounding boxes and layout structure from sampled video frames.
/// Designed as a pluggable seam so a local ONNX detector can replace or augment the classical CV
/// detector without modifying downstream stages.
/// </summary>
public interface ITablatureRegionDetector
{
    Task<TablatureRegionProposal> DetectAsync(
        IReadOnlyList<VideoFrame> sampleFrames,
        CancellationToken cancellationToken = default);
}
