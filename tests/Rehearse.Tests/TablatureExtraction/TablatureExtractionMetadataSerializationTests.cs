using System.IO;
using System.Text;
using System.Text.Json;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Services;

namespace Rehearse.Tests.TablatureExtraction;

public class TablatureExtractionMetadataSerializationTests
{
    [Fact]
    public async Task SongDataReader_LegacyV3TablatureWithoutMetadata_LoadsWithNullMetadata()
    {
        var pageId = Guid.NewGuid();
        var songData = new SongData
        {
            Songs =
            [
                new Song
                {
                    Title = "Legacy Song",
                    Media =
                    [
                        new TablatureMedia
                        {
                            Title = "Tabs",
                            ImageIds = [pageId]
                        }
                    ]
                }
            ]
        };

        var json = JsonSerializer.Serialize(songData, SongDataReader.JsonOptions);
        Assert.DoesNotContain("ExtractionMetadata", json);

        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var result = await SongDataReader.ReadAsync(stream);

        var tabMedia = Assert.IsType<TablatureMedia>(Assert.Single(result.Songs[0].Media));
        Assert.Null(tabMedia.ExtractionMetadata);
        Assert.Equal(pageId, Assert.Single(tabMedia.ImageIds));
    }

    [Fact]
    public async Task SongDataReader_TablatureWithExtractionMetadata_RoundTripsCleanly()
    {
        var videoMediaId = Guid.NewGuid();
        var pageId = Guid.NewGuid();

        var songData = new SongData
        {
            Songs =
            [
                new Song
                {
                    Title = "Synced Song",
                    Media =
                    [
                        new TablatureMedia
                        {
                            Title = "Extracted Tabs",
                            ImageIds = [pageId],
                            ExtractionMetadata = new TablatureExtractionMetadata(
                                SourceVideoMediaId: videoMediaId,
                                SourceYouTubeUrl: "https://www.youtube.com/watch?v=example",
                                Pages:
                                [
                                    new TablaturePageSyncInfo(
                                        ImageId: pageId,
                                        Lines:
                                        [
                                            new TablatureLineSyncInfo(
                                                StartSeconds: 12.5,
                                                EndSeconds: 24.0,
                                                NormalizedTopY: 0.05,
                                                NormalizedBottomY: 0.24,
                                                AlternateOccurrences: [new TablatureTimeRange(210.0, 232.0)],
                                                ActiveStartSeconds: 13.0,
                                                ActiveEndSeconds: 23.5,
                                                NormalizedLeftX: 0.03,
                                                NormalizedRightX: 0.97,
                                                PlayheadKeyframes:
                                                [
                                                    new TablaturePlayheadKeyframe(0.0, 0.05),
                                                    new TablaturePlayheadKeyframe(1.0, 0.95)
                                                ])
                                        ])
                                ])
                        }
                    ]
                }
            ]
        };

        var json = JsonSerializer.Serialize(songData, SongDataReader.JsonOptions);
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var result = await SongDataReader.ReadAsync(stream);

        var tabMedia = Assert.IsType<TablatureMedia>(Assert.Single(result.Songs[0].Media));
        Assert.NotNull(tabMedia.ExtractionMetadata);
        Assert.Equal(videoMediaId, tabMedia.ExtractionMetadata!.SourceVideoMediaId);
        Assert.Equal("https://www.youtube.com/watch?v=example", tabMedia.ExtractionMetadata.SourceYouTubeUrl);

        var page = Assert.Single(tabMedia.ExtractionMetadata.Pages);
        Assert.Equal(pageId, page.ImageId);
        var line = Assert.Single(page.Lines);
        Assert.Equal(12.5, line.StartSeconds);
        Assert.Equal(24.0, line.EndSeconds);
        Assert.Equal(210.0, Assert.Single(line.AlternateOccurrences!).StartSeconds);
        Assert.Equal(13.0, line.ActiveStartSeconds);
        Assert.Equal(23.5, line.ActiveEndSeconds);
        Assert.Equal(0.03, line.NormalizedLeftX);
        Assert.Equal(0.97, line.NormalizedRightX);
        Assert.NotNull(line.PlayheadKeyframes);
        Assert.Equal(2, line.PlayheadKeyframes!.Count);
        Assert.Equal(0.05, line.PlayheadKeyframes[0].NormalizedX);
        Assert.Equal(0.95, line.PlayheadKeyframes[1].NormalizedX);
    }

    [Fact]
    public void ExtractionMetadata_WithoutPage_RemovesEntryAndReturnsNullWhenEmpty()
    {
        var id1 = Guid.NewGuid();
        var id2 = Guid.NewGuid();
        var meta = new TablatureExtractionMetadata(
            SourceVideoMediaId: Guid.NewGuid(),
            SourceYouTubeUrl: null,
            Pages:
            [
                new TablaturePageSyncInfo(id1, [new TablatureLineSyncInfo(0, 10, 0.1, 0.5)]),
                new TablaturePageSyncInfo(id2, [new TablatureLineSyncInfo(10, 20, 0.1, 0.5)])
            ]);

        var afterFirst = meta.WithoutPage(id1);
        Assert.NotNull(afterFirst);
        Assert.Equal(id2, Assert.Single(afterFirst!.Pages).ImageId);

        var afterSecond = afterFirst.WithoutPage(id2);
        Assert.Null(afterSecond);
    }

    [Fact]
    public void ExtractionMetadata_Merge_AppendsWhenSameSourceAndPreservesExistingWhenDifferentSource()
    {
        var videoA = Guid.NewGuid();
        var videoB = Guid.NewGuid();
        var p1 = new TablaturePageSyncInfo(Guid.NewGuid(), [new TablatureLineSyncInfo(0, 10, 0.1, 0.5)]);
        var p2 = new TablaturePageSyncInfo(Guid.NewGuid(), [new TablatureLineSyncInfo(10, 20, 0.1, 0.5)]);

        var first = new TablatureExtractionMetadata(videoA, "https://youtu.be/abc", [p1]);
        var sameSource = new TablatureExtractionMetadata(videoA, "https://youtu.be/abc", [p2]);
        var differentSource = new TablatureExtractionMetadata(videoB, "https://youtu.be/xyz", [p2]);

        var merged = TablatureExtractionMetadata.Merge(first, sameSource);
        Assert.NotNull(merged);
        Assert.Equal(2, merged!.Pages.Count);

        var keptOriginal = TablatureExtractionMetadata.Merge(first, differentSource);
        Assert.Same(first, keptOriginal);
    }
}
