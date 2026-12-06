namespace Rehearse.Enums;

public enum VideoTranscodePreset
{
    High,
    Balanced,
    Compact
}

public static class VideoTranscodePresetExtensions
{
    public static int GetCrf(this VideoTranscodePreset preset) => preset switch
    {
        VideoTranscodePreset.High => 20,
        VideoTranscodePreset.Balanced => 23,
        VideoTranscodePreset.Compact => 28,
        _ => 23
    };

    public static string ToDisplayName(this VideoTranscodePreset preset) => preset switch
    {
        VideoTranscodePreset.High => "High quality (larger)",
        VideoTranscodePreset.Balanced => "Balanced (recommended)",
        VideoTranscodePreset.Compact => "Compact (smallest)",
        _ => preset.ToString()
    };
}
