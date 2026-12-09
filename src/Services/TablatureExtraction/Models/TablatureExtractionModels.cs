namespace Rehearse.Services.TablatureExtraction.Models;

public readonly record struct RgbColor(byte R, byte G, byte B)
{
    public double Luma => 0.299 * R + 0.587 * G + 0.114 * B;

    public int ChromaSpread => Math.Max(R, Math.Max(G, B)) - Math.Min(R, Math.Min(G, B));
}

public readonly record struct ImageRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public ImageRect Clamp(int maxWidth, int maxHeight)
    {
        var x = Math.Clamp(X, 0, Math.Max(0, maxWidth));
        var y = Math.Clamp(Y, 0, Math.Max(0, maxHeight));
        var right = Math.Clamp(Right, x, Math.Max(0, maxWidth));
        var bottom = Math.Clamp(Bottom, y, Math.Max(0, maxHeight));
        return new ImageRect(x, y, right - x, bottom - y);
    }

    public NormalizedRect ToNormalized(int imageWidth, int imageHeight)
    {
        if (imageWidth <= 0 || imageHeight <= 0)
            return default;

        return new NormalizedRect(
            (double)X / imageWidth,
            (double)Y / imageHeight,
            (double)Width / imageWidth,
            (double)Height / imageHeight);
    }

    public static ImageRect Union(ImageRect a, ImageRect b)
    {
        if (a.IsEmpty)
            return b;

        if (b.IsEmpty)
            return a;

        var left = Math.Min(a.X, b.X);
        var top = Math.Min(a.Y, b.Y);
        var right = Math.Max(a.Right, b.Right);
        var bottom = Math.Max(a.Bottom, b.Bottom);
        return new ImageRect(left, top, right - left, bottom - top);
    }
}

public readonly record struct NormalizedRect(double X, double Y, double Width, double Height)
{
    public ImageRect ToImageRect(int imageWidth, int imageHeight)
    {
        var x = (int)Math.Round(X * imageWidth);
        var y = (int)Math.Round(Y * imageHeight);
        var w = (int)Math.Round(Width * imageWidth);
        var h = (int)Math.Round(Height * imageHeight);
        return new ImageRect(x, y, w, h).Clamp(imageWidth, imageHeight);
    }
}

/// <summary>
/// Packed 24-bit BGR pixel buffer (3 bytes per pixel, row-major, no row padding).
/// </summary>
public sealed class BgrImage
{
    public int Width { get; }
    public int Height { get; }
    public int Stride => Width * 3;
    public byte[] Pixels { get; }

    public BgrImage(int width, int height, byte[] pixels)
    {
        if (width <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));

        if (height <= 0)
            throw new ArgumentOutOfRangeException(nameof(height));

        var expectedLength = width * height * 3;
        if (pixels.Length < expectedLength)
            throw new ArgumentException($"Pixel buffer too small: expected at least {expectedLength} bytes, got {pixels.Length}.", nameof(pixels));

        Width = width;
        Height = height;
        Pixels = pixels;
    }

    public BgrImage Crop(ImageRect rect)
    {
        var clamped = rect.Clamp(Width, Height);
        if (clamped.IsEmpty)
            throw new ArgumentException("Crop rectangle is empty after clamping to image bounds.", nameof(rect));

        var dst = new byte[clamped.Width * clamped.Height * 3];
        var srcStride = Stride;
        var dstStride = clamped.Width * 3;
        var srcOffsetX = clamped.X * 3;

        for (var y = 0; y < clamped.Height; y++)
        {
            var srcStart = (clamped.Y + y) * srcStride + srcOffsetX;
            var dstStart = y * dstStride;
            Buffer.BlockCopy(Pixels, srcStart, dst, dstStart, dstStride);
        }

        return new BgrImage(clamped.Width, clamped.Height, dst);
    }
}

public sealed record VideoFrame(double TimestampSeconds, BgrImage Image);

public enum TablatureLayoutMode
{
    None,
    SingleLine,
    DualAlternating
}

public enum TablatureColorMode
{
    Original,
    Light,
    Dark
}

public enum DuplicateClassification
{
    Unique,
    DuplicateConsecutive,
    DuplicateRepeatedBlock,
    DuplicateOccluded,
    MusicalRepeat
}

public sealed record StaffBand(
    ImageRect Bounds,
    IReadOnlyList<int> LineRows,
    double LineSpacing,
    double Confidence,
    int LineCount);

public sealed record TablatureRegionProposal(
    bool Found,
    TablatureLayoutMode LayoutMode,
    ImageRect TabOnlyRect,
    ImageRect? FullSystemRect,
    ImageRect? SecondaryTabRect,
    ImageRect? SecondaryFullSystemRect,
    double BestPreviewTimestampSeconds,
    int BestPreviewFrameIndex,
    double Confidence)
{
    public static TablatureRegionProposal NotFound { get; } = new(
        Found: false,
        LayoutMode: TablatureLayoutMode.None,
        TabOnlyRect: default,
        FullSystemRect: null,
        SecondaryTabRect: null,
        SecondaryFullSystemRect: null,
        BestPreviewTimestampSeconds: 0,
        BestPreviewFrameIndex: -1,
        Confidence: 0);
}

public sealed record LineExtractionOptions(
    double TransitionSimilarityThreshold = 0.80,
    int MinStableFrames = 2,
    int MaxFramesPerSegment = 25,
    double PresenceConfidenceThreshold = 0.30,
    double TransitionInkNccThreshold = 0.72);

public sealed record ExtractedLineSegment(
    int SlotIndex,
    double StartSeconds,
    double EndSeconds,
    double ActiveStartSeconds,
    double ActiveEndSeconds,
    IReadOnlyList<BgrImage> Frames,
    BgrImage? MeasureHeaderSample = null,
    IReadOnlyList<double>? FrameTimestampsSeconds = null);

public sealed record CleanedTabLine(
    int Index,
    int SlotIndex,
    double StartSeconds,
    double EndSeconds,
    BgrImage CleanedImage,
    BgrImage RawImage,
    bool IsDarkMode,
    RgbColor BackgroundColor,
    IReadOnlyList<int> StaffRows,
    BgrImage? MeasureHeaderSample = null,
    double ActiveStartSeconds = 0,
    ImageRect? StaffBounds = null,
    double? ActiveEndSeconds = null,
    IReadOnlyList<Rehearse.Models.TablaturePlayheadKeyframe>? PlayheadKeyframes = null);

public sealed record DeduplicatedTabLine(
    CleanedTabLine Line,
    int MatchGroupId,
    int? MatchesLineIndex,
    double MatchConfidence,
    DuplicateClassification Classification,
    bool DefaultIncluded);

public sealed record PageStitchOptions(
    int LinesPerPage = 5,
    int LineSpacingPx = 16,
    int PagePaddingPx = 24,
    TablatureColorMode ColorMode = TablatureColorMode.Original,
    bool Sharpen = true,
    IReadOnlySet<int>? ManualPageBreakBeforeIndices = null);

public sealed record StitchedTablaturePage(
    byte[] PngBytes,
    int Width,
    int Height,
    List<Rehearse.Models.TablatureLineSyncInfo> LineSyncInfos);
