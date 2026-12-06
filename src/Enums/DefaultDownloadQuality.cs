namespace Rehearse.Enums;

public enum DefaultDownloadQuality
{
    Highest,
    P1080,
    P720,
    P480,
    P360
}

public static class DefaultDownloadQualityExtensions
{
    public static int? GetMaxHeight(this DefaultDownloadQuality quality) => quality switch
    {
        DefaultDownloadQuality.P1080 => 1080,
        DefaultDownloadQuality.P720 => 720,
        DefaultDownloadQuality.P480 => 480,
        DefaultDownloadQuality.P360 => 360,
        _ => null
    };

    public static string ToDisplayName(this DefaultDownloadQuality quality) => quality switch
    {
        DefaultDownloadQuality.Highest => "Highest available",
        DefaultDownloadQuality.P1080 => "1080p",
        DefaultDownloadQuality.P720 => "720p",
        DefaultDownloadQuality.P480 => "480p",
        DefaultDownloadQuality.P360 => "360p",
        _ => quality.ToString()
    };
}
