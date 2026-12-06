using Rehearse.Services.TablatureExtraction;
using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Tests.TablatureExtraction;

public class StaffCombRegionDetectorTests
{
    private readonly StaffCombRegionDetector _detector = new();

    [Fact]
    public async Task DetectAsync_LightModeWithFretboardDistractor_FindsTabOnlyAndPairsNotation()
    {
        var frames = new List<VideoFrame>
        {
            new(1.0, SyntheticTabFrameBuilder.RenderTutorialFrame(800, 540, darkMode: false, SyntheticTabFrameBuilder.PatternA, verticalPlayheadXRatio: 0.2)),
            new(3.0, SyntheticTabFrameBuilder.RenderTutorialFrame(800, 540, darkMode: false, SyntheticTabFrameBuilder.PatternA, verticalPlayheadXRatio: 0.6)),
            new(6.0, SyntheticTabFrameBuilder.RenderTutorialFrame(800, 540, darkMode: false, SyntheticTabFrameBuilder.PatternB, verticalPlayheadXRatio: 0.4))
        };

        var proposal = await _detector.DetectAsync(frames);

        Assert.True(proposal.Found);
        Assert.Equal(TablatureLayoutMode.SingleLine, proposal.LayoutMode);
        Assert.True(proposal.Confidence >= 0.5);

        // Must select the TAB staff in the bottom half (y ~ 390..460), not the guitar fretboard at top (y ~ 30..160).
        Assert.True(proposal.TabOnlyRect.Y >= 340, $"Expected TAB rect in lower half, got Y={proposal.TabOnlyRect.Y}");
        Assert.True(proposal.TabOnlyRect.Bottom <= 520);

        // Must pair the 5-line standard notation above into FullSystemRect.
        Assert.NotNull(proposal.FullSystemRect);
        Assert.True(proposal.FullSystemRect!.Value.Y < proposal.TabOnlyRect.Y - 40);
        Assert.True(proposal.FullSystemRect.Value.Bottom >= proposal.TabOnlyRect.Bottom);
    }

    [Fact]
    public async Task DetectAsync_DarkModeWithMeasureHighlightAndFretboard_FindsDarkTabCleanly()
    {
        var frames = new List<VideoFrame>
        {
            new(2.0, SyntheticTabFrameBuilder.RenderTutorialFrame(800, 540, darkMode: true, SyntheticTabFrameBuilder.PatternA, highlightedMeasureIndex: 0)),
            new(4.0, SyntheticTabFrameBuilder.RenderTutorialFrame(800, 540, darkMode: true, SyntheticTabFrameBuilder.PatternA, highlightedMeasureIndex: 2)),
            new(7.0, SyntheticTabFrameBuilder.RenderTutorialFrame(800, 540, darkMode: true, SyntheticTabFrameBuilder.PatternB, highlightedMeasureIndex: 1))
        };

        var proposal = await _detector.DetectAsync(frames);

        Assert.True(proposal.Found);
        Assert.Equal(TablatureLayoutMode.SingleLine, proposal.LayoutMode);
        Assert.True(proposal.TabOnlyRect.Y >= 340);
        Assert.NotNull(proposal.FullSystemRect);
    }

    [Fact]
    public async Task DetectAsync_DualAlternatingLayout_FindsBothVerticalSlots()
    {
        var frames = new List<VideoFrame>
        {
            new(1.0, SyntheticTabFrameBuilder.RenderDualAlternatingFrame(800, 380, darkMode: false, SyntheticTabFrameBuilder.PatternA, SyntheticTabFrameBuilder.PatternB, topPlayheadRatio: 0.3)),
            new(4.0, SyntheticTabFrameBuilder.RenderDualAlternatingFrame(800, 380, darkMode: false, SyntheticTabFrameBuilder.PatternA, SyntheticTabFrameBuilder.PatternB, bottomPlayheadRatio: 0.5))
        };

        var proposal = await _detector.DetectAsync(frames);

        Assert.True(proposal.Found);
        Assert.Equal(TablatureLayoutMode.DualAlternating, proposal.LayoutMode);
        Assert.NotNull(proposal.SecondaryTabRect);
        Assert.True(proposal.TabOnlyRect.Bottom < proposal.SecondaryTabRect!.Value.Y);
    }

    [Fact]
    public async Task DetectAsync_NonTabFramesOnly_ReturnsNotFound()
    {
        var frames = new List<VideoFrame>
        {
            new(1.0, SyntheticTabFrameBuilder.RenderNonTabFrame(640, 360, seed: 1)),
            new(3.0, SyntheticTabFrameBuilder.RenderNonTabFrame(640, 360, seed: 2)),
            new(5.0, SyntheticTabFrameBuilder.RenderNonTabFrame(640, 360, seed: 3))
        };

        var proposal = await _detector.DetectAsync(frames);

        Assert.False(proposal.Found);
        Assert.Equal(TablatureLayoutMode.None, proposal.LayoutMode);
    }

    [Fact]
    public void EvaluateTabPresenceConfidence_TightlyCroppedBottomEdgeTab_StillDetectsPresence()
    {
        // Reproduces a TAB positioned near the very bottom of the video where bottom padding is clamped tight
        // (lineSpacing = 14px, 5 intervals = 70px, total crop height = 90px -> d / height = 0.156 > 0.14).
        var fullFrame = SyntheticTabFrameBuilder.RenderTutorialFrame(
            800, 540, darkMode: false, SyntheticTabFrameBuilder.PatternA,
            includeFretboardDistractor: false, includeStandardNotation: false,
            tabTopY: 450, lineSpacing: 14);

        var tightCrop = new ImageRect(50, 434, 700, 90);
        var cropped = fullFrame.Crop(tightCrop);
        var gray = ImageProcessingPrimitives.ToGrayscale(cropped);

        var confidence = _detector.EvaluateTabPresenceConfidence(gray, cropped.Width, cropped.Height);

        Assert.True(confidence >= 0.50, $"Expected tight-crop presence confidence >= 0.50, got {confidence:F2}");
    }

    [Fact]
    public void EvaluateTabPresenceConfidence_FaintGrayStaffLines_StillDetectsPresence()
    {
        // Reproduces MuseScore/Guitar Pro style light-gray horizontal staff lines (~218 on 250 white).
        var fullFrame = SyntheticTabFrameBuilder.RenderTutorialFrame(
            800, 540, darkMode: false, SyntheticTabFrameBuilder.PatternA,
            includeFretboardDistractor: false, includeStandardNotation: false,
            tabTopY: 420, lineSpacing: 14,
            staffLineColorOverride: new SkiaSharp.SKColor(218, 218, 218));

        var crop = new ImageRect(50, 404, 700, 102);
        var cropped = fullFrame.Crop(crop);
        var gray = ImageProcessingPrimitives.ToGrayscale(cropped);

        var confidence = _detector.EvaluateTabPresenceConfidence(gray, cropped.Width, cropped.Height);

        Assert.True(confidence >= 0.45, $"Expected faint-gray staff presence >= 0.45, got {confidence:F2}");
    }

    [Fact]
    public void EvaluateTabPresenceConfidence_FractionalStaffSpacing_DoesNotDrift()
    {
        // Reproduces fractional 1080p staff spacing (d = 23.6px -> alternating 24, 23, 24, 22, 25)
        // where extrapolating from only the first gap (24) drifts by 3px by line 5.
        const int w = 800;
        const int h = 177;
        var pixels = new byte[w * h * 3];
        Array.Fill(pixels, (byte)250);

        int[] rows = [28, 52, 75, 99, 121, 146];
        foreach (var y in rows)
        {
            for (var x = 40; x < w - 40; x++)
            {
                var idx = (y * w + x) * 3;
                pixels[idx] = pixels[idx + 1] = pixels[idx + 2] = 90;
            }
        }

        var gray = ImageProcessingPrimitives.ToGrayscale(new BgrImage(w, h, pixels));
        var confidence = _detector.EvaluateTabPresenceConfidence(gray, w, h);

        Assert.True(confidence >= 0.55, $"Expected fractional-spacing staff to be detected, got {confidence:F2}");
    }
}
