namespace Rehearse.Models;

public sealed record TablatureExtractionMetadata(
    Guid? SourceVideoMediaId,
    string? SourceYouTubeUrl,
    List<TablaturePageSyncInfo> Pages);

public sealed record TablaturePageSyncInfo(
    Guid ImageId,
    List<TablatureLineSyncInfo> Lines);

public sealed record TablatureLineSyncInfo(
    double StartSeconds,
    double EndSeconds,
    double NormalizedTopY,
    double NormalizedBottomY,
    List<TablatureTimeRange>? AlternateOccurrences = null);

public sealed record TablatureTimeRange(
    double StartSeconds,
    double EndSeconds);
