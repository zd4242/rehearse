using System.IO;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Rehearse.Services.Contracts;
using Rehearse.Services.TablatureExtraction.Contracts;
using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Services.TablatureExtraction;

public sealed class AvaloniaTablatureBitmapFactory(ILoggingService loggingService) : ITablatureBitmapFactory
{
    public Bitmap? FromBgr(BgrImage image)
    {
        try
        {
            var bitmap = new WriteableBitmap(
                new PixelSize(image.Width, image.Height),
                new Vector(96, 96),
                PixelFormat.Bgra8888,
                AlphaFormat.Opaque);

            using var framebuffer = bitmap.Lock();
            var rowBytes = new byte[image.Width * 4];

            for (var y = 0; y < image.Height; y++)
            {
                var source = y * image.Stride;
                for (int x = 0, s = source, d = 0; x < image.Width; x++, s += 3, d += 4)
                {
                    rowBytes[d] = image.Pixels[s];
                    rowBytes[d + 1] = image.Pixels[s + 1];
                    rowBytes[d + 2] = image.Pixels[s + 2];
                    rowBytes[d + 3] = 255;
                }

                System.Runtime.InteropServices.Marshal.Copy(
                    rowBytes, 0, framebuffer.Address + y * framebuffer.RowBytes, rowBytes.Length);
            }

            return bitmap;
        }
        catch (Exception ex)
        {
            loggingService.Error("Failed to create a bitmap from extracted tablature pixels", ex);
            return null;
        }
    }

    public Bitmap? FromPng(byte[] pngBytes)
    {
        try
        {
            using var stream = new MemoryStream(pngBytes);
            return new Bitmap(stream);
        }
        catch (Exception ex)
        {
            loggingService.Error("Failed to decode a stitched tablature page", ex);
            return null;
        }
    }
}
