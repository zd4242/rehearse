using Rehearse.Models.Media;
using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Features.Shared.Modals.TablatureExtraction;

public enum ExtractionModalStep
{
    Setup,
    Extracting,
    Review
}

public sealed record ExtractionDestinationOption(
    TablatureMedia? ExistingMedia,
    string DisplayName)
{
    public bool IsNewTab => ExistingMedia == null;
}

public sealed record ExtractionTimeRangePreset(
    string DisplayName,
    double StartSeconds,
    double? EndSeconds);

public sealed record TablatureExtractionSaveResult(
    TablatureMedia? TargetMedia,
    string NewTabTitle,
    IReadOnlyList<StitchedTablaturePage> Pages,
    Guid? SourceVideoMediaId,
    string? SourceYouTubeUrl);
