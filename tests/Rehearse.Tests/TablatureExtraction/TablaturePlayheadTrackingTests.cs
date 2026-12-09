using Rehearse.Services.TablatureExtraction;
using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Tests.TablatureExtraction;

public class TablaturePlayheadTrackingTests
{
    [Fact]
    public void CleanSegment_WithMovingPlayheadFrames_ExtractsMonotonicPlayheadKeyframes()
    {
        var detector = new StaffCombRegionDetector();
        var cleaner = new TemporalPlayheadCleaner(detector);

        const int width = 400;
        const int height = 100;
        var frames = new List<BgrImage>();
        var timestamps = new List<double>();

        // Simulate 10 frames over [10s..19s] where a bright orange vertical playhead moves across the staff.
        double[] positions = [0.08, 0.16, 0.25, 0.36, 0.48, 0.60, 0.72, 0.80, 0.88, 0.94];
        for (var i = 0; i < positions.Length; i++)
        {
            var t = 10.0 + i;
            var cursorX = (int)Math.Round(positions[i] * width);
            frames.Add(CreateSyntheticTabWithPlayhead(width, height, cursorX));
            timestamps.Add(t);
        }

        var segment = new ExtractedLineSegment(
            SlotIndex: 0,
            StartSeconds: 10.0,
            EndSeconds: 19.0,
            ActiveStartSeconds: 10.0,
            ActiveEndSeconds: 19.0,
            Frames: frames,
            FrameTimestampsSeconds: timestamps);

        var cleaned = cleaner.CleanSegment(segment, index: 0);

        Assert.NotNull(cleaned);
        Assert.NotNull(cleaned!.PlayheadKeyframes);
        Assert.True(cleaned.PlayheadKeyframes!.Count >= 2);
        Assert.InRange(cleaned.PlayheadKeyframes[0].NormalizedX, 0.05, 0.12);
        Assert.InRange(cleaned.PlayheadKeyframes[^1].NormalizedX, 0.90, 0.98);

        for (var i = 1; i < cleaned.PlayheadKeyframes.Count; i++)
        {
            Assert.True(cleaned.PlayheadKeyframes[i].RelativeTime >= cleaned.PlayheadKeyframes[i - 1].RelativeTime);
            Assert.True(cleaned.PlayheadKeyframes[i].NormalizedX >= cleaned.PlayheadKeyframes[i - 1].NormalizedX);
        }
    }

    [Fact]
    public void PageStitcher_PersistsActiveTimesHorizontalBoundsAndPlayheadKeyframes()
    {
        var detector = new StaffCombRegionDetector();
        var cleaner = new TemporalPlayheadCleaner(detector);
        var stitcher = new TablaturePageStitcher();

        var frames = new List<BgrImage>();
        var timestamps = new List<double>();
        for (var i = 0; i < 6; i++)
        {
            var cursorX = 30 + i * 65;
            frames.Add(CreateSyntheticTabWithPlayhead(400, 100, cursorX));
            timestamps.Add(20.0 + i * 1.5);
        }

        var segment = new ExtractedLineSegment(
            SlotIndex: 0,
            StartSeconds: 18.0,
            EndSeconds: 30.0,
            ActiveStartSeconds: 20.0,
            ActiveEndSeconds: 27.5,
            Frames: frames,
            FrameTimestampsSeconds: timestamps);

        var cleaned = cleaner.CleanSegment(segment, index: 0)!;
        var pages = stitcher.StitchPages([cleaned]);

        var page = Assert.Single(pages);
        var lineSync = Assert.Single(page.LineSyncInfos);

        Assert.NotNull(lineSync.ActiveStartSeconds);
        Assert.NotNull(lineSync.ActiveEndSeconds);
        Assert.NotNull(lineSync.NormalizedLeftX);
        Assert.NotNull(lineSync.NormalizedRightX);
        Assert.True(lineSync.NormalizedRightX > lineSync.NormalizedLeftX);
        Assert.NotNull(lineSync.PlayheadKeyframes);
        Assert.True(lineSync.PlayheadKeyframes!.Count >= 2);
    }

    private static BgrImage CreateSyntheticTabWithPlayhead(int width, int height, int cursorX)
    {
        var pixels = new byte[width * height * 3];

        // Light paper background (245, 245, 245)
        Array.Fill(pixels, (byte)245);

        // Draw 6 horizontal staff lines (dark gray ink)
        int[] staffRows = [20, 32, 44, 56, 68, 80];
        foreach (var y in staffRows)
        {
            for (var x = 16; x < width - 16; x++)
            {
                var idx = (y * width + x) * 3;
                pixels[idx] = 40;
                pixels[idx + 1] = 40;
                pixels[idx + 2] = 40;
            }
        }

        // Draw a 4px orange playhead (BGR: 40, 140, 235) across the staff band
        for (var y = 16; y <= 84; y++)
        {
            for (var x = Math.Max(0, cursorX - 2); x <= Math.Min(width - 1, cursorX + 1); x++)
            {
                var idx = (y * width + x) * 3;
                pixels[idx] = 40;
                pixels[idx + 1] = 140;
                pixels[idx + 2] = 235;
            }
        }

        return new BgrImage(width, height, pixels);
    }
}
