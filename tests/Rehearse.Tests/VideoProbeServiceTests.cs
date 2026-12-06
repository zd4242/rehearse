using System.Text.Json;
using Rehearse.Models.Storage;
using Rehearse.Services;

namespace Rehearse.Tests;

public sealed class VideoProbeServiceTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "RehearseTests", Guid.NewGuid().ToString());

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void ParseFfprobeJsonExtractsVideoAndAudioMetadata()
    {
        const string json = """
            {
              "streams": [
                {
                  "codec_type": "video",
                  "codec_name": "h264",
                  "width": 1920,
                  "height": 1080,
                  "avg_frame_rate": "60000/1001"
                },
                {
                  "codec_type": "audio",
                  "codec_name": "opus",
                  "bit_rate": "160420"
                }
              ],
              "format": {
                "duration": "215.5"
              }
            }
            """;

        var meta = VideoProbeService.ParseFfprobeJson(json, sourceFileLength: 50_000_000, sourceLastWriteUtcTicks: 123456);

        Assert.NotNull(meta);
        Assert.Equal(1920, meta!.Width);
        Assert.Equal(1080, meta.Height);
        Assert.Equal(59.94, meta.FrameRate);
        Assert.Equal("1080p60", meta.QualityLabel);
        Assert.Equal("H.264", meta.FormatVideoCodecDisplay());
        Assert.Equal("160 kbps Opus", meta.FormatAudioSummary());
        Assert.Equal(215.5, meta.DurationSeconds);
    }

    [Fact]
    public void TryLoadFromCacheInvalidatesWhenSourceFileChanges()
    {
        Directory.CreateDirectory(_tempDir);
        var videoPath = Path.Combine(_tempDir, "video.mp4");
        var cachePath = Path.Combine(_tempDir, "cache.json");

        File.WriteAllBytes(videoPath, new byte[128]);
        var info = new FileInfo(videoPath);

        var cachedMeta = new VideoTechnicalMetadata(
            1280, 720, 30, "h264", "aac", 128, 60.0,
            info.Length, info.LastWriteTimeUtc.Ticks);
        File.WriteAllText(cachePath, JsonSerializer.Serialize(cachedMeta));

        Assert.NotNull(VideoProbeService.TryLoadFromCache(cachePath, info));

        File.WriteAllBytes(videoPath, new byte[256]);
        var updatedInfo = new FileInfo(videoPath);
        Assert.Null(VideoProbeService.TryLoadFromCache(cachePath, updatedInfo));
    }
}
