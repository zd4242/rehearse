using Avalonia.Media.Imaging;
using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Services.TablatureExtraction.Contracts;

/// <summary>
/// Turns extraction's raw pixels into bitmaps for display. Kept behind an interface because
/// creating a bitmap needs the UI platform, which unit tests don't have.
/// </summary>
public interface ITablatureBitmapFactory
{
    Bitmap? FromBgr(BgrImage image);
    Bitmap? FromPng(byte[] pngBytes);
}
