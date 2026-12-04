using System.Text;
using System.Text.Json;
using Rehearse.Enums;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Services;

namespace Rehearse.Tests;

public class SongDataReaderTests
{
    private const string _songId = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";
    private const string _imageId = "9a7b2c1d-0000-4000-8000-000000000001";

    private const string _v1Song = $$"""
        {
          "Id": "{{_songId}}",
          "Title": "Blackbird",
          "Artist": "The Beatles",
          "YouTubeUrl": "https://youtu.be/Man4Xw8Xypo",
          "Tags": ["Acoustic"],
          "ImageIds": ["{{_imageId}}"],
          "LoopSections": [
            { "Name": "Intro", "StartTime": "00:00:01", "EndTime": "00:00:05" }
          ]
        }
        """;

    [Fact]
    public async Task ReadsUnversionedArrayAsV1AndMigratesMedia()
    {
        var result = await ReadAsync($"[{_v1Song}]");

        Assert.Equal(SongVersion.V1, result.SourceVersion);
        Assert.True(result.WasMigrated);
        AssertMigratedV1Song(Assert.Single(result.Songs));
    }

    [Fact]
    public async Task ReadsUnversionedObjectAsV1()
    {
        var result = await ReadAsync($$"""{ "Songs": [{{_v1Song}}] }""");

        Assert.Equal(SongVersion.V1, result.SourceVersion);
        AssertMigratedV1Song(Assert.Single(result.Songs));
    }

    [Fact]
    public async Task RewritesV2LoopSectionsIntoItems()
    {
        var result = await ReadAsync($$"""
            {
              "Version": 2,
              "Songs": [{
                "Id": "{{_songId}}",
                "Title": "Blackbird",
                "Media": [{
                  "$type": "youtube",
                  "Id": "{{Guid.NewGuid()}}",
                  "YouTubeUrl": "https://youtu.be/Man4Xw8Xypo",
                  "LoopSections": [
                    { "Name": "Verse", "StartTime": "00:00:10", "EndTime": "00:00:20" },
                    { "Name": "Chorus", "StartTime": "00:00:30", "EndTime": "00:00:40" }
                  ]
                }]
              }]
            }
            """);

        Assert.Equal(SongVersion.V2, result.SourceVersion);
        var video = Assert.IsType<YouTubeVideoMedia>(Assert.Single(Assert.Single(result.Songs).Media));
        Assert.Collection(video.Items,
            item => Assert.Equal("Verse", Assert.IsType<LoopSection>(item).Name),
            item => Assert.Equal("Chorus", Assert.IsType<LoopSection>(item).Name));
    }

    [Fact]
    public async Task RoundTripsCurrentVersionWithoutMigrating()
    {
        var group = new LoopSectionGroup { Name = "Solo", IsCollapsed = true };
        group.Sections.Add(new LoopSection { Name = "Bend", StartTime = TimeSpan.FromSeconds(3), EndTime = TimeSpan.FromSeconds(4) });

        var video = new LocalVideoMedia { VideoId = Guid.NewGuid() };
        video.Items.Add(new LoopSection { Name = "Riff", StartTime = TimeSpan.FromSeconds(1), EndTime = TimeSpan.FromSeconds(2) });
        video.Items.Add(group);

        var song = new Song { Title = "Round Trip" };
        song.Media.Add(video);

        var json = JsonSerializer.Serialize(new SongData { Songs = [song] }, SongDataReader.JsonOptions);
        var result = await ReadAsync(json);

        Assert.Equal(SongData.CurrentVersion, result.SourceVersion);
        Assert.False(result.NeedsSave);

        var readVideo = Assert.IsType<LocalVideoMedia>(Assert.Single(Assert.Single(result.Songs).Media));
        Assert.Equal(video.VideoId, readVideo.VideoId);
        Assert.IsType<LoopSection>(readVideo.Items[0]);
        var readGroup = Assert.IsType<LoopSectionGroup>(readVideo.Items[1]);
        Assert.True(readGroup.IsCollapsed);
        Assert.Equal(TimeSpan.FromSeconds(3), Assert.Single(readGroup.Sections).StartTime);
    }

    [Fact]
    public async Task AssignsIdsToMediaWithoutOne()
    {
        var result = await ReadAsync($$"""
            {
              "Version": 3,
              "Songs": [{
                "Title": "No Ids",
                "Media": [{ "$type": "tablature", "Id": "{{Guid.Empty}}" }]
              }]
            }
            """);

        Assert.True(result.AssignedMissingMediaIds);
        Assert.True(result.NeedsSave);
        Assert.NotEqual(Guid.Empty, Assert.Single(Assert.Single(result.Songs).Media).Id);
    }

    [Fact]
    public async Task AssignsIdsToLegacyV3LoopSectionsWithoutOne()
    {
        var result = await ReadAsync($$"""
            {
              "Version": 3,
              "Songs": [{
                "Id": "{{_songId}}",
                "Title": "Legacy V3",
                "Media": [{
                  "$type": "youtube",
                  "Id": "{{Guid.NewGuid()}}",
                  "YouTubeUrl": "https://youtu.be/Man4Xw8Xypo",
                  "Items": [
                    { "$type": "section", "Name": "Intro", "StartTime": "00:00:01", "EndTime": "00:00:05" },
                    {
                      "$type": "group",
                      "Id": "{{Guid.NewGuid()}}",
                      "Name": "Solo",
                      "Sections": [
                        { "Name": "Lick 1", "StartTime": "00:00:10", "EndTime": "00:00:15" }
                      ]
                    }
                  ]
                }]
              }]
            }
            """);

        Assert.Equal(SongVersion.V3, result.SourceVersion);
        Assert.False(result.WasMigrated);
        Assert.True(result.AssignedMissingLoopSectionIds);
        Assert.True(result.NeedsSave);

        var video = Assert.IsType<YouTubeVideoMedia>(Assert.Single(Assert.Single(result.Songs).Media));
        var sections = video.AllLoopSections.ToList();
        Assert.Equal(2, sections.Count);
        Assert.All(sections, s => Assert.NotEqual(Guid.Empty, s.Id));
        Assert.NotEqual(sections[0].Id, sections[1].Id);
    }

    [Fact]
    public async Task RejectsUnknownVersion()
    {
        await Assert.ThrowsAsync<NotSupportedException>(() => ReadAsync("""{ "Version": 99, "Songs": [] }"""));
    }

    private static void AssertMigratedV1Song(Song song)
    {
        Assert.Equal(Guid.Parse(_songId), song.Id);
        Assert.Equal("The Beatles", song.Artist);
        Assert.Equal(["Acoustic"], song.Tags);

        var video = Assert.IsType<YouTubeVideoMedia>(song.Media[0]);
        var section = Assert.IsType<LoopSection>(Assert.Single(video.Items));
        Assert.Equal("Intro", section.Name);
        Assert.Equal(TimeSpan.FromSeconds(5), section.EndTime);

        var tablature = Assert.IsType<TablatureMedia>(song.Media[1]);
        Assert.Equal(Guid.Parse(_imageId), Assert.Single(tablature.ImageIds));
    }

    private static async Task<SongDataReader.Result> ReadAsync(string json)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return await SongDataReader.ReadAsync(stream);
    }
}
