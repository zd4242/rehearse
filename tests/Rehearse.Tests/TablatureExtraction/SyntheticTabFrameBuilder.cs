using Rehearse.Services.TablatureExtraction;
using Rehearse.Services.TablatureExtraction.Models;
using SkiaSharp;

namespace Rehearse.Tests.TablatureExtraction;

/// <summary>
/// Generates deterministic synthetic guitar tutorial frames (light mode, dark mode, fretboard
/// distractors, moving playheads, measure highlight boxes, and dual-alternating layouts) for CV tests.
/// </summary>
internal static class SyntheticTabFrameBuilder
{
    public sealed record FretNote(int Measure, double BeatOffset, int StringIndex, string FretText);

    public static BgrImage RenderTutorialFrame(
        int width,
        int height,
        bool darkMode,
        IReadOnlyList<FretNote> notes,
        bool includeFretboardDistractor = true,
        bool includeStandardNotation = true,
        double? verticalPlayheadXRatio = null,
        int? highlightedMeasureIndex = null,
        int tabTopY = 390,
        int lineSpacing = 14,
        SKColor? staffLineColorOverride = null)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(new SKColor(18, 18, 22));

        if (includeFretboardDistractor)
            DrawFretboardDistractor(canvas, width, Math.Min(height / 2 - 20, tabTopY - 120));

        var panelTop = includeStandardNotation ? tabTopY - 115 : tabTopY - 24;
        var panelBottom = tabTopY + 5 * lineSpacing + 28;
        var bgColor = darkMode ? new SKColor(14, 14, 18) : new SKColor(250, 250, 250);
        var inkColor = darkMode ? new SKColor(235, 235, 240) : new SKColor(24, 24, 28);

        using (var bgPaint = new SKPaint { Color = bgColor, Style = SKPaintStyle.Fill })
            canvas.DrawRect(0, panelTop, width, panelBottom - panelTop, bgPaint);

        var staffLeft = (int)(width * 0.08);
        var staffRight = (int)(width * 0.92);

        if (highlightedMeasureIndex is >= 0 and < 4)
        {
            var measureW = (staffRight - staffLeft) / 4f;
            var mx = staffLeft + highlightedMeasureIndex.Value * measureW;
            var highlightColor = darkMode
                ? new SKColor(18, 22, 95)
                : new SKColor(185, 210, 250);

            using var hlPaint = new SKPaint { Color = highlightColor, Style = SKPaintStyle.Fill };
            canvas.DrawRect(mx, panelTop + 6, measureW, panelBottom - panelTop - 12, hlPaint);
        }

        if (includeStandardNotation)
            DrawStandardNotationStaff(canvas, staffLeft, staffRight, tabTopY - 88, 10, inkColor);

        DrawTabStaff(canvas, staffLeft, staffRight, tabTopY, lineSpacing, inkColor, staffLineColorOverride ?? inkColor, bgColor, notes);

        if (verticalPlayheadXRatio is { } ratio)
        {
            var px = staffLeft + (float)((staffRight - staffLeft) * ratio);
            using var barPaint = new SKPaint
            {
                Color = new SKColor(90, 150, 245, 110),
                Style = SKPaintStyle.Fill
            };
            canvas.DrawRect(px - 10, panelTop + 4, 20, panelBottom - panelTop - 8, barPaint);
        }

        return TablaturePageStitcher.CreateBgrFromSkBitmap(bitmap);
    }

    public static BgrImage RenderDualAlternatingFrame(
        int width,
        int height,
        bool darkMode,
        IReadOnlyList<FretNote> topNotes,
        IReadOnlyList<FretNote> bottomNotes,
        double? topPlayheadRatio = null,
        double? bottomPlayheadRatio = null)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bitmap);
        var bgColor = darkMode ? new SKColor(16, 16, 20) : new SKColor(250, 250, 250);
        var inkColor = darkMode ? new SKColor(235, 235, 240) : new SKColor(24, 24, 28);
        canvas.Clear(bgColor);

        var staffLeft = (int)(width * 0.08);
        var staffRight = (int)(width * 0.92);

        DrawTabStaff(canvas, staffLeft, staffRight, 70, 14, inkColor, inkColor, bgColor, topNotes);
        DrawTabStaff(canvas, staffLeft, staffRight, 230, 14, inkColor, inkColor, bgColor, bottomNotes);

        using var barPaint = new SKPaint { Color = new SKColor(90, 150, 245, 110), Style = SKPaintStyle.Fill };
        if (topPlayheadRatio is { } r1)
        {
            var px = staffLeft + (float)((staffRight - staffLeft) * r1);
            canvas.DrawRect(px - 10, 52, 20, 106, barPaint);
        }

        if (bottomPlayheadRatio is { } r2)
        {
            var px = staffLeft + (float)((staffRight - staffLeft) * r2);
            canvas.DrawRect(px - 10, 212, 20, 106, barPaint);
        }

        return TablaturePageStitcher.CreateBgrFromSkBitmap(bitmap);
    }

    public static BgrImage RenderNonTabFrame(int width, int height, int seed = 42)
    {
        var pixels = new byte[width * height * 3];
        var rng = new Random(seed);

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = (y * width + x) * 3;
                pixels[i] = (byte)Math.Clamp(40 + (x * 120 / width) + rng.Next(-15, 16), 0, 255);
                pixels[i + 1] = (byte)Math.Clamp(60 + (y * 100 / height) + rng.Next(-15, 16), 0, 255);
                pixels[i + 2] = (byte)Math.Clamp(90 + ((x + y) * 60 / (width + height)) + rng.Next(-15, 16), 0, 255);
            }
        }

        return new BgrImage(width, height, pixels);
    }

    public static IReadOnlyList<FretNote> PatternA =>
    [
        new(0, 0.15, 0, "3"), new(0, 0.45, 2, "5"), new(0, 0.75, 4, "2"),
        new(1, 0.20, 1, "0"), new(1, 0.55, 3, "4"), new(1, 0.85, 5, "3"),
        new(2, 0.25, 0, "7"), new(2, 0.60, 2, "7"), new(2, 0.85, 4, "5"),
        new(3, 0.15, 1, "8"), new(3, 0.50, 3, "9"), new(3, 0.80, 5, "0")
    ];

    public static IReadOnlyList<FretNote> PatternAWithOneChangedDigit =>
    [
        new(0, 0.15, 0, "3"), new(0, 0.45, 2, "5"), new(0, 0.75, 4, "2"),
        new(1, 0.20, 1, "0"), new(1, 0.55, 3, "4"), new(1, 0.85, 5, "3"),
        new(2, 0.25, 0, "12"), new(2, 0.60, 2, "10"), new(2, 0.85, 4, "9"),
        new(3, 0.15, 1, "8"), new(3, 0.50, 3, "9"), new(3, 0.80, 5, "0")
    ];

    public static IReadOnlyList<FretNote> PatternB =>
    [
        new(0, 0.20, 5, "0"), new(0, 0.50, 3, "2"), new(0, 0.80, 1, "1"),
        new(1, 0.15, 4, "3"), new(1, 0.45, 2, "2"), new(1, 0.75, 0, "0"),
        new(2, 0.30, 5, "1"), new(2, 0.65, 2, "0"), new(2, 0.88, 0, "3"),
        new(3, 0.25, 4, "2"), new(3, 0.60, 1, "3"), new(3, 0.85, 0, "5")
    ];

    public static IReadOnlyList<FretNote> PatternC =>
    [
        new(0, 0.10, 0, "12"), new(0, 0.35, 1, "10"), new(0, 0.70, 2, "9"),
        new(1, 0.25, 0, "8"), new(1, 0.55, 1, "7"), new(1, 0.85, 2, "5"),
        new(2, 0.15, 3, "7"), new(2, 0.45, 4, "7"), new(2, 0.75, 5, "5"),
        new(3, 0.20, 0, "5"), new(3, 0.50, 2, "5"), new(3, 0.80, 4, "7")
    ];

    public static IReadOnlyList<FretNote> PatternD =>
    [
        new(0, 0.22, 1, "5"), new(0, 0.62, 3, "7"), new(0, 0.85, 5, "5"),
        new(1, 0.18, 0, "3"), new(1, 0.50, 2, "4"), new(1, 0.82, 4, "5"),
        new(2, 0.28, 1, "1"), new(2, 0.58, 3, "2"), new(2, 0.84, 5, "0"),
        new(3, 0.20, 0, "0"), new(3, 0.55, 2, "2"), new(3, 0.85, 5, "3")
    ];

    private static void DrawFretboardDistractor(SKCanvas canvas, int width, int neckHeight)
    {
        if (neckHeight < 80)
            return;

        var neckTop = 30;
        var neckBottom = Math.Min(neckTop + 130, neckHeight);
        var rng = new Random(7);

        // Textured wooden fretboard background with lighting variation.
        for (var y = neckTop; y < neckBottom; y++)
        {
            for (var x = 20; x < width - 20; x += 4)
            {
                var shade = (byte)Math.Clamp(62 + (x * 45 / width) + rng.Next(-14, 15), 20, 150);
                using var p = new SKPaint { Color = new SKColor(shade, (byte)(shade * 0.65), (byte)(shade * 0.4)) };
                canvas.DrawRect(x, y, 4, 1, p);
            }
        }

        // Dense vertical metallic frets across the neck.
        using var fretPaint = new SKPaint { Color = new SKColor(200, 200, 210), StrokeWidth = 2f };
        for (var fx = 50; fx < width - 40; fx += 46)
            canvas.DrawLine(fx, neckTop, fx, neckBottom, fretPaint);

        // 6 slightly tapered/sloped guitar strings.
        using var stringPaint = new SKPaint { Color = new SKColor(225, 220, 210), StrokeWidth = 1.5f };
        for (var s = 0; s < 6; s++)
        {
            var yLeft = neckTop + 14 + s * 17;
            var yRight = neckTop + 10 + s * 19;
            canvas.DrawLine(20, yLeft, width - 20, yRight, stringPaint);
        }

        // Hand/finger occlusions.
        using var handPaint = new SKPaint { Color = new SKColor(215, 175, 150), Style = SKPaintStyle.Fill };
        canvas.DrawOval(width * 0.62f, neckTop + 70, 38, 44, handPaint);
    }

    private static void DrawStandardNotationStaff(
        SKCanvas canvas,
        int left,
        int right,
        int topY,
        int spacing,
        SKColor inkColor)
    {
        using var linePaint = new SKPaint { Color = inkColor, StrokeWidth = 1f, IsAntialias = false };
        for (var i = 0; i < 5; i++)
        {
            var y = topY + i * spacing;
            canvas.DrawLine(left, y, right, y, linePaint);
        }

        var bottomY = topY + 4 * spacing;
        var measureW = (right - left) / 4f;
        for (var m = 0; m <= 4; m++)
        {
            var x = left + m * measureW;
            canvas.DrawLine(x, topY, x, bottomY, linePaint);
        }
    }

    private static void DrawTabStaff(
        SKCanvas canvas,
        int left,
        int right,
        int topY,
        int spacing,
        SKColor inkColor,
        SKColor staffLineColor,
        SKColor bgColor,
        IReadOnlyList<FretNote> notes)
    {
        using var linePaint = new SKPaint { Color = staffLineColor, StrokeWidth = 1f, IsAntialias = false };
        for (var s = 0; s < 6; s++)
        {
            var y = topY + s * spacing;
            canvas.DrawLine(left, y, right, y, linePaint);
        }

        var bottomY = topY + 5 * spacing;
        var measureW = (right - left) / 4f;
        for (var m = 0; m <= 4; m++)
        {
            var x = left + m * measureW;
            canvas.DrawLine(x, topY, x, bottomY, linePaint);
        }

        using var textPaint = new SKPaint
        {
            Color = inkColor,
            TextSize = Math.Max(11f, spacing * 0.92f),
            IsAntialias = true,
            FakeBoldText = true,
            TextAlign = SKTextAlign.Center
        };

        using var clearPaint = new SKPaint { Color = bgColor, Style = SKPaintStyle.Fill };

        // Draw T A B clef on left.
        canvas.DrawText("T", left + 10, topY + spacing * 1.4f, textPaint);
        canvas.DrawText("A", left + 10, topY + spacing * 3.0f, textPaint);
        canvas.DrawText("B", left + 10, topY + spacing * 4.6f, textPaint);

        foreach (var note in notes)
        {
            var nx = left + (note.Measure + (float)note.BeatOffset) * measureW;
            var ny = topY + note.StringIndex * spacing;
            var boxW = note.FretText.Length > 1 ? 16f : 11f;
            canvas.DrawRect(nx - boxW / 2, ny - 6, boxW, 12, clearPaint);
            canvas.DrawText(note.FretText, nx, ny + 4.5f, textPaint);
        }
    }
}
