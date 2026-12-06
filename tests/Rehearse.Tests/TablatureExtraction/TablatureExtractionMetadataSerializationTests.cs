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
                                                AlternateOccurrences: [new TablatureTimeRange(210.0, 232.0)])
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
    }
}
