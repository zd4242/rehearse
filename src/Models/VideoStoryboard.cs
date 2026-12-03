using Avalonia.Media.Imaging;
using Avalonia.Threading;
using System.Threading;

namespace Rehearse.Models;

public readonly record struct StoryboardFrameLocation(int FrameIndex, int SheetIndex, PixelRect SourceRect);

/// <summary>
/// Sprite-sheet video storyboard supporting both pre-loaded single sheets (local FFmpeg) and
/// lazy multi-sheet loading (YouTube storyboards). Frame lookups are O(1) and allocation-free.
/// </summary>
public sealed class VideoStoryboard : IDisposable
{
    private readonly object _lock = new();
    private readonly Bitmap?[] _sheets;
    private readonly HashSet<int> _inFlight = [];
    private readonly HashSet<int> _failed = [];
    private readonly Func<int, CancellationToken, Task<Bitmap?>>? _sheetLoader;
    private readonly CancellationTokenSource _disposeCts = new();
    private bool _disposed;

    public int TileWidth { get; }
    public int TileHeight { get; }
    public int Columns { get; }
    public int Rows { get; }
    public double IntervalSeconds { get; }
    public int FrameCount { get; }
    public int SheetCount => _sheets.Length;

    /// <summary>
    /// Raised on the UI thread when a lazily loaded sprite sheet becomes ready.
    /// </summary>
    public event EventHandler<int>? SheetLoaded;

    private VideoStoryboard(
        int tileWidth,
        int tileHeight,
        int columns,
        int rows,
        double intervalSeconds,
        int frameCount,
        Bitmap?[] initialSheets,
        Func<int, CancellationToken, Task<Bitmap?>>? sheetLoader)
    {
        TileWidth = tileWidth;
        TileHeight = tileHeight;
        Columns = columns;
        Rows = rows;
        IntervalSeconds = intervalSeconds;
        FrameCount = frameCount;
        _sheets = initialSheets;
        _sheetLoader = sheetLoader;
    }

    public static VideoStoryboard FromSingleSheet(
        Bitmap sheet,
        int tileWidth,
        int tileHeight,
        int columns,
        int rows,
        double intervalSeconds,
        int frameCount) =>
        new(tileWidth, tileHeight, columns, rows, intervalSeconds, frameCount, [sheet], sheetLoader: null);

    public static VideoStoryboard CreateLazy(
        int tileWidth,
        int tileHeight,
        int columns,
        int rows,
        double intervalSeconds,
        int frameCount,
        Func<int, CancellationToken, Task<Bitmap?>> sheetLoader)
    {
        var framesPerSheet = Math.Max(1, columns * rows);
        var sheetCount = Math.Max(1, (int)Math.Ceiling((double)frameCount / framesPerSheet));
        return new VideoStoryboard(
            tileWidth, tileHeight, columns, rows, intervalSeconds, frameCount,
            new Bitmap?[sheetCount], sheetLoader);
    }

    public static StoryboardFrameLocation ComputeFrameLocation(
        TimeSpan time,
        int tileWidth,
        int tileHeight,
        int columns,
        int rows,
        double intervalSeconds,
        int frameCount)
    {
        var safeInterval = Math.Max(1e-6, intervalSeconds);
        var safeCount = Math.Max(1, frameCount);
        var safeCols = Math.Max(1, columns);
        var safeRows = Math.Max(1, rows);

        var frameIndex = Math.Clamp((int)Math.Floor(Math.Max(0.0, time.TotalSeconds) / safeInterval), 0, safeCount - 1);
        var framesPerSheet = safeCols * safeRows;
        var sheetIndex = frameIndex / framesPerSheet;
        var indexInSheet = frameIndex % framesPerSheet;
        var row = indexInSheet / safeCols;
        var col = indexInSheet % safeCols;

        return new StoryboardFrameLocation(
            frameIndex,
            sheetIndex,
            new PixelRect(col * tileWidth, row * tileHeight, tileWidth, tileHeight));
    }

    public bool TryGetFrame(TimeSpan time, out Bitmap? sheet, out PixelRect sourceRect, out int sheetIndex)
    {
        var loc = ComputeFrameLocation(time, TileWidth, TileHeight, Columns, Rows, IntervalSeconds, FrameCount);
        sheetIndex = loc.SheetIndex;
        sourceRect = loc.SourceRect;

        lock (_lock)
        {
            if (_disposed || sheetIndex < 0 || sheetIndex >= _sheets.Length)
            {
                sheet = null;
                return false;
            }

            sheet = _sheets[sheetIndex];
            if (sheet != null)
            {
                // Clamp against actual sheet dimensions in case the final partial sheet is smaller.
                if (sourceRect.Right > sheet.PixelSize.Width || sourceRect.Bottom > sheet.PixelSize.Height)
                {
                    sheet = null;
                    return false;
                }

                return true;
            }

            if (_sheetLoader != null && !_failed.Contains(sheetIndex) && _inFlight.Add(sheetIndex))
                _ = LoadSheetInBackgroundAsync(sheetIndex);

            return false;
        }
    }

    private async Task LoadSheetInBackgroundAsync(int sheetIndex)
    {
        Bitmap? loaded = null;
        try
        {
            loaded = await _sheetLoader!(sheetIndex, _disposeCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch
        {
            loaded = null;
        }

        bool notify = false;
        lock (_lock)
        {
            _inFlight.Remove(sheetIndex);
            if (_disposed)
            {
                loaded?.Dispose();
                return;
            }

            if (loaded != null)
            {
                _sheets[sheetIndex] = loaded;
                notify = true;
            }
            else
            {
                _failed.Add(sheetIndex);
            }
        }

        if (notify)
            Dispatcher.UIThread.Post(() => SheetLoaded?.Invoke(this, sheetIndex));
    }

    public void Dispose()
    {
        Bitmap?[] toDispose;
        lock (_lock)
        {
            if (_disposed)
                return;

            _disposed = true;
            toDispose = new Bitmap?[_sheets.Length];
            Array.Copy(_sheets, toDispose, _sheets.Length);
            Array.Clear(_sheets);
        }

        _disposeCts.Cancel();
        _disposeCts.Dispose();

        for (int i = 0; i < toDispose.Length; i++)
            toDispose[i]?.Dispose();
    }
}
