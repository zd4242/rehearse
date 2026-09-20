using Avalonia.Media.Imaging;

namespace Rehearse.Features.SongDetail.Tabs.TablatureDisplay;

/// <summary>
/// A single tablature page: the stored image's id paired with its decoded bitmap.
/// </summary>
public sealed record TablatureImage(Guid Id, Bitmap Image);
