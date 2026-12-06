using System.IO;
using Rehearse.Services.TablatureExtraction;
using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Tests.TablatureExtraction;

public class FfmpegFrameStreamReaderTests
{
    [Fact]
    public void OutputSize_WithCropAndScale_KeepsAspectRatio()
    {
        var request = new FrameStreamRequest(0, null, 2, 1920, 1080, new ImageRect(100, 800, 1600, 200), ScaleToWidth: 800);

        Assert.Equal((800, 100), request.OutputSize);
    }

    [Fact]
    public void OutputSize_ScaleWiderThanRegion_KeepsNativeSize()
    {
        var request = new FrameStreamRequest(0, null, 2, 1280, 720, ScaleToWidth: 1920);

        Assert.Equal((1280, 720), request.OutputSize);
    }

    [Fact]
    public void BuildArguments_CropAndRange_SamplesBeforeCroppingAndStreamsRawBgr()
    {
        var request = new FrameStreamRequest(
            StartSeconds: 30,
            EndSeconds: 90.5,
            FramesPerSecond: 2,
            SourceWidth: 1920,
            SourceHeight: 1080,
            Crop: new ImageRect(100, 800, 1600, 200));

        var args = FfmpegFrameStreamReader.BuildArguments("video.mp4", request);

        Assert.Equal("30", ValueAfter(args, "-ss"));
        Assert.Equal("60.5", ValueAfter(args, "-t"));
        Assert.Equal("video.mp4", ValueAfter(args, "-i"));
        Assert.Equal("fps=2,format=bgr24,crop=1600:200:100:800:exact=1", ValueAfter(args, "-vf"));
        Assert.Equal("rawvideo", ValueAfter(args, "-f"));
        Assert.Equal("bgr24", ValueAfter(args, "-pix_fmt"));
        Assert.Equal("pipe:1", args[^1]);
        Assert.True(Array.IndexOf(args.ToArray(), "-ss") < Array.IndexOf(args.ToArray(), "-i"));
    }

    [Fact]
    public void BuildArguments_ScaledWholeFrameFromStart_OmitsSeekAndCropButScales()
    {
        var request = new FrameStreamRequest(0, null, 0.5, 1920, 1080, ScaleToWidth: 1280);

        var args = FfmpegFrameStreamReader.BuildArguments("video.mp4", request);

        Assert.DoesNotContain("-ss", args);
        Assert.DoesNotContain("-t", args);
        Assert.Equal("fps=0.5,scale=1280:720:flags=area", ValueAfter(args, "-vf"));
    }

    [Fact]
    public async Task ReadFramesFromStreamAsync_SplitsStreamIntoTimestampedFramesAndDropsPartialTail()
    {
        const int width = 4;
        const int height = 2;
        var frameBytes = width * height * 3;

        var data = new byte[frameBytes * 3 + frameBytes / 2];
        for (var i = 0; i < data.Length; i++)
            data[i] = (byte)(i / frameBytes);

        // A stream that returns tiny chunks proves frames are reassembled across reads.
        await using var stream = new TrickleStream(data, chunkSize: 5);

        var frames = new List<VideoFrame>();
        await foreach (var frame in FfmpegFrameStreamReader.ReadFramesFromStreamAsync(stream, width, height, 2.0, 10.0))
            frames.Add(frame);

        Assert.Equal(3, frames.Count);
        Assert.Equal(new[] { 10.0, 10.5, 11.0 }, frames.Select(f => f.TimestampSeconds).ToArray());
        Assert.All(frames, f => Assert.Equal((width, height), (f.Image.Width, f.Image.Height)));
        Assert.Equal(new[] { 0, 1, 2 }, frames.Select(f => (int)f.Image.Pixels[0]).ToArray());
    }

    [Fact]
    public async Task ReadFramesFromStreamAsync_Cancelled_Throws()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await using var stream = new MemoryStream(new byte[24 * 4]);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in FfmpegFrameStreamReader.ReadFramesFromStreamAsync(stream, 4, 2, 1, 0, cts.Token))
            {
            }
        });
    }

    private static string ValueAfter(IReadOnlyList<string> args, string flag)
    {
        for (var i = 0; i < args.Count - 1; i++)
        {
            if (args[i] == flag)
                return args[i + 1];
        }

        throw new Xunit.Sdk.XunitException($"Argument {flag} not found.");
    }

    private sealed class TrickleStream(byte[] data, int chunkSize) : MemoryStream(data)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            return base.ReadAsync(buffer[..Math.Min(buffer.Length, chunkSize)], cancellationToken);
        }
    }
}
