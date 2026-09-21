using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Rehearse.Platform;

/// <summary>
/// Puts an image on the Windows clipboard.
///
/// Avalonia's IClipboard cannot: its Win32 backend writes only TYMED_HGLOBAL and resolves every
/// format name other than text and file lists through RegisterClipboardFormat, which mints a new
/// format id rather than returning the predefined CF_DIB. A registered "PNG" on its own reaches
/// browsers and chat clients but is invisible to Paint and other classic apps, which read CF_DIB.
///
/// Both formats therefore go on in one clipboard session: CF_DIB for broad compatibility, since
/// Windows synthesizes CF_BITMAP and CF_DIBV5 from it, and PNG for apps that prefer a lossless
/// image with its alpha channel intact.
/// </summary>
internal static class ClipboardImage
{
    private const uint CF_DIB = 8;
    private const uint GMEM_MOVEABLE = 0x0002;
    private const int BitmapInfoHeaderSize = 40;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(nint hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetClipboardData(uint uFormat, nint hMem);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint RegisterClipboardFormatW(string lpszFormat);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint GlobalAlloc(uint uFlags, nuint dwBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint GlobalFree(nint hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint GlobalLock(nint hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalUnlock(nint hMem);

    /// <summary>
    /// Replaces the clipboard contents with the given image. Returns false when the platform has
    /// no Win32 clipboard, or when another process would not release it.
    /// </summary>
    public static bool TrySetImage(Bitmap bitmap)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return false;

        var size = bitmap.PixelSize;
        if (size.Width <= 0 || size.Height <= 0)
            return false;

        var deviceIndependentBitmap = CreateDeviceIndependentBitmap(bitmap);
        var png = EncodePng(bitmap);
        var pngFormat = RegisterClipboardFormatW("PNG");

        if (!TryOpenClipboard())
            return false;

        try
        {
            if (!EmptyClipboard())
                return false;

            if (!TryPublish(CF_DIB, deviceIndependentBitmap))
                return false;

            if (pngFormat != 0)
                TryPublish(pngFormat, png);

            return true;
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// <summary>
    /// Another process can hold the clipboard open a moment at a time, so a few quick retries
    /// cover the contention without stalling the caller for long.
    /// </summary>
    private static bool TryOpenClipboard()
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (OpenClipboard(nint.Zero))
                return true;

            Thread.Sleep(25);
        }

        return false;
    }

    private static bool TryPublish(uint format, byte[] data)
    {
        var handle = GlobalAlloc(GMEM_MOVEABLE, (nuint)data.Length);
        if (handle == nint.Zero)
            return false;

        var ownershipTransferred = false;

        try
        {
            var target = GlobalLock(handle);
            if (target == nint.Zero)
                return false;

            try
            {
                Marshal.Copy(data, 0, target, data.Length);
            }
            finally
            {
                GlobalUnlock(handle);
            }

            // SetClipboardData takes ownership of the handle, so a successful call must not free it.
            ownershipTransferred = SetClipboardData(format, handle) != nint.Zero;
            return ownershipTransferred;
        }
        finally
        {
            if (!ownershipTransferred)
                GlobalFree(handle);
        }
    }

    private static byte[] EncodePng(Bitmap bitmap)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream);

        return stream.ToArray();
    }

    /// <summary>
    /// Packs the bitmap into a CF_DIB payload: a BITMAPINFOHEADER followed by bottom-up 24bpp
    /// rows, and deliberately no BITMAPFILEHEADER, which is the difference between a clipboard
    /// DIB and a .bmp file. 24bpp sidesteps how inconsistently apps read alpha out of a DIB, so
    /// transparency is composited onto white here and apps that want the real alpha read the PNG.
    /// </summary>
    private static byte[] CreateDeviceIndependentBitmap(Bitmap bitmap)
    {
        var size = bitmap.PixelSize;

        // Converting through a known format beats reading the source bitmap's native one, which
        // varies with how the image was decoded.
        using var converted = new WriteableBitmap(size, bitmap.Dpi, PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using var framebuffer = converted.Lock();

        bitmap.CopyPixels(framebuffer, AlphaFormat.Unpremul);

        var sourceStride = framebuffer.RowBytes;
        var source = new byte[sourceStride * size.Height];
        Marshal.Copy(framebuffer.Address, source, 0, source.Length);

        // DIB rows are padded to a 4-byte boundary.
        var destinationStride = (size.Width * 3 + 3) & ~3;
        var pixelDataSize = destinationStride * size.Height;
        var destination = new byte[BitmapInfoHeaderSize + pixelDataSize];

        WriteBitmapInfoHeader(destination, size, pixelDataSize);

        for (var y = 0; y < size.Height; y++)
        {
            // Bottom-up: the last source row lands first.
            var sourceRow = (size.Height - 1 - y) * sourceStride;
            var destinationRow = BitmapInfoHeaderSize + y * destinationStride;

            for (var x = 0; x < size.Width; x++)
            {
                var from = sourceRow + x * 4;
                var to = destinationRow + x * 3;
                var alpha = source[from + 3];

                // Bgra8888 and 24bpp DIB agree on channel order, so these map straight across.
                destination[to] = CompositeOntoWhite(source[from], alpha);
                destination[to + 1] = CompositeOntoWhite(source[from + 1], alpha);
                destination[to + 2] = CompositeOntoWhite(source[from + 2], alpha);
            }
        }

        return destination;
    }

    private static byte CompositeOntoWhite(byte channel, byte alpha)
    {
        return (byte)(channel * alpha / 255 + (255 - alpha));
    }

    private static void WriteBitmapInfoHeader(Span<byte> destination, PixelSize size, int pixelDataSize)
    {
        BinaryPrimitives.WriteInt32LittleEndian(destination[..4], BitmapInfoHeaderSize);
        BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(4, 4), size.Width);
        BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(8, 4), size.Height);
        BinaryPrimitives.WriteInt16LittleEndian(destination.Slice(12, 2), 1);
        BinaryPrimitives.WriteInt16LittleEndian(destination.Slice(14, 2), 24);
        BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(16, 4), 0);
        BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(20, 4), pixelDataSize);

        // The remaining fields - pixels-per-metre and palette counts - stay zero.
    }
}
