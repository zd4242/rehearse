using Avalonia.Media.Imaging;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Features.Shared.MediaControls.Timeline;
using Rehearse.Services.TablatureExtraction.Contracts;
using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Features.Shared.Modals.TablatureExtraction;

public sealed class ExtractedLineItemViewModel : ReactiveObject, IDisposable
{
    private readonly ITablatureBitmapFactory _bitmapFactory;
    private Bitmap? _cleanedBitmap;
    private Bitmap? _rawBitmap;
    private bool _isDisposed;

    public DeduplicatedTabLine Source { get; }
    public int LineNumber => Source.Line.Index + 1;
    public string TimeRangeText { get; }
    public string? DuplicateBadgeText { get; }
    public bool HasDuplicateBadge => !string.IsNullOrEmpty(DuplicateBadgeText);
    public bool IsMusicalRepeat => Source.Classification == DuplicateClassification.MusicalRepeat;
    public bool IsAutoExcludedDuplicate =>
        Source.Classification is DuplicateClassification.DuplicateConsecutive
            or DuplicateClassification.DuplicateRepeatedBlock
            or DuplicateClassification.DuplicateOccluded;

    [Reactive] public bool IsIncluded { get; set; }
    [Reactive] public bool UseRawFrame { get; set; }
    [Reactive] public bool PageBreakBefore { get; set; }
    [Reactive] public Bitmap? Thumbnail { get; private set; }

    public CleanedTabLine EffectiveLine => UseRawFrame
        ? Source.Line with { CleanedImage = Source.Line.RawImage }
        : Source.Line;

    public ExtractedLineItemViewModel(DeduplicatedTabLine source, ITablatureBitmapFactory bitmapFactory)
    {
        Source = source;
        _bitmapFactory = bitmapFactory;

        IsIncluded = source.DefaultIncluded;
        TimeRangeText = $"{TimecodeParser.FormatCompact(TimeSpan.FromSeconds(source.Line.StartSeconds))} – {TimecodeParser.FormatCompact(TimeSpan.FromSeconds(source.Line.EndSeconds))}";
        DuplicateBadgeText = FormatDuplicateBadge(source);

        _cleanedBitmap = _bitmapFactory.FromBgr(source.Line.CleanedImage);
        Thumbnail = _cleanedBitmap;

        this.WhenAnyValue(x => x.UseRawFrame)
            .Subscribe(useRaw =>
            {
                if (_isDisposed)
                    return;

                if (useRaw)
                {
                    _rawBitmap ??= _bitmapFactory.FromBgr(Source.Line.RawImage);
                    Thumbnail = _rawBitmap;
                }
                else
                {
                    Thumbnail = _cleanedBitmap;
                }
            });
    }

    private static string? FormatDuplicateBadge(DeduplicatedTabLine line)
    {
        var target = line.MatchesLineIndex is { } idx ? $"#{idx + 1}" : string.Empty;
        return line.Classification switch
        {
            DuplicateClassification.DuplicateRepeatedBlock => $"Repeated section · matches {target}",
            DuplicateClassification.DuplicateConsecutive => $"Consecutive repeat · matches {target}",
            DuplicateClassification.DuplicateOccluded => $"Occluded · matches {target}",
            DuplicateClassification.MusicalRepeat => $"Matches {target}",
            _ => null
        };
    }

    public void Dispose()
    {
        if (_isDisposed)
            return;

        _isDisposed = true;
        Thumbnail = null;
        _cleanedBitmap?.Dispose();
        _rawBitmap?.Dispose();
        _cleanedBitmap = null;
        _rawBitmap = null;
    }
}
