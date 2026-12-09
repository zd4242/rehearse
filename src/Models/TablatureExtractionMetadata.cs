using System.Text.Json.Serialization;

namespace Rehearse.Models;

/// <summary>
/// Where a tablature's pages came from and when each line plays in the source video. Pages are
/// keyed by image id, so reordering the tablature's pages never invalidates it.
/// </summary>
public sealed record TablatureExtractionMetadata(
    Guid? SourceVideoMediaId,
    string? SourceYouTubeUrl,
    List<TablaturePageSyncInfo> Pages)
{
    public TablatureExtractionMetadata? WithoutPage(Guid imageId)
    {
        var remaining = Pages.Where(p => p.ImageId != imageId).ToList();
        return remaining.Count == 0 ? null : this with { Pages = remaining };
    }

    /// <summary>
    /// Combines the metadata of pages added to a tablature that already has some. A tablature
    /// records a single source video, so pages extracted from a different one are left unsynced
    /// rather than attributed to the wrong video.
    /// </summary>
    public static TablatureExtractionMetadata? Merge(TablatureExtractionMetadata? existing, TablatureExtractionMetadata? added)
    {
        if (added == null)
            return existing;

        if (existing == null)
            return added;

        var sameSource = existing.SourceVideoMediaId == added.SourceVideoMediaId
                         && string.Equals(existing.SourceYouTubeUrl, added.SourceYouTubeUrl, StringComparison.OrdinalIgnoreCase);

        return sameSource
            ? existing with { Pages = [.. existing.Pages, .. added.Pages] }
            : existing;
    }
}

public sealed record TablaturePageSyncInfo(
    Guid ImageId,
    List<TablatureLineSyncInfo> Lines);

public sealed record TablaturePlayheadKeyframe(
    double RelativeTime,
    double NormalizedX);

public sealed record TablatureLineSyncInfo(
    double StartSeconds,
    double EndSeconds,
    double NormalizedTopY,
    double NormalizedBottomY,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    List<TablatureTimeRange>? AlternateOccurrences = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    double? ActiveStartSeconds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    double? ActiveEndSeconds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    double? NormalizedLeftX = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    double? NormalizedRightX = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    List<TablaturePlayheadKeyframe>? PlayheadKeyframes = null);

public sealed record TablatureTimeRange(
    double StartSeconds,
    double EndSeconds);
