using Rehearse.Models;

namespace Rehearse.Features.Shared;

public sealed record VideoPlaybackRestorePlan(
    IReadOnlyList<LoopSection> SelectedSections,
    bool LoopingActive,
    bool MultiLoopSectionModeActive,
    bool PlayLoopIntroTicks,
    int NumLoopIntroTicks,
    double PlaybackRate,
    double Volume,
    bool Autoplay,
    double? SavedPositionSeconds,
    TimeSpan? LoopStartTime)
{
    public const double NearEndResetThresholdSeconds = 2.0;
    public const int DefaultIntroTicks = 3;
    public const int MinIntroTicks = 1;
    public const int MaxIntroTicks = 8;

    public static VideoPlaybackRestorePlan Resolve(
        VideoMediaState? savedState,
        AppSettings settings,
        IReadOnlyList<LoopSection> availableSections,
        double defaultVolume,
        bool isInitiallySelectedTab,
        double maxVolume = PlaybackDefaults.NominalMaxVolume,
        double maxPlaybackRate = PlaybackDefaults.NominalMaxPlaybackRate)
    {
        var selectedSections = ResolveSelectedSections(savedState, availableSections);

        var loopStart = selectedSections.Count > 0 ? selectedSections.Min(s => s.StartTime) : null;
        var loopEnd = selectedSections.Count > 0 ? selectedSections.Max(s => s.EndTime) : null;
        var hasValidLoop = loopStart.HasValue && loopEnd.HasValue && loopStart < loopEnd;

        var loopingActive = (savedState?.LoopingActive ?? false) && hasValidLoop;
        var multiSelect = savedState?.MultiLoopSectionModeActive ?? false;
        var playIntroTicks = savedState?.PlayLoopIntroTicks ?? false;
        var numIntroTicks = Math.Clamp(savedState?.NumLoopIntroTicks ?? DefaultIntroTicks, MinIntroTicks, MaxIntroTicks);

        var rawRate = savedState?.PlaybackRate ?? settings.DefaultPlaybackSpeed;
        var playbackRate = Math.Round(
            Math.Clamp(rawRate, PlaybackDefaults.MinPlaybackRate, maxPlaybackRate),
            2,
            MidpointRounding.AwayFromZero);

        var volume = Math.Clamp(savedState?.Volume ?? defaultVolume, 0, maxVolume);
        var autoplay = settings.AutoplayOnSongOpen && isInitiallySelectedTab;

        return new VideoPlaybackRestorePlan(
            SelectedSections: selectedSections,
            LoopingActive: loopingActive,
            MultiLoopSectionModeActive: multiSelect,
            PlayLoopIntroTicks: playIntroTicks,
            NumLoopIntroTicks: numIntroTicks,
            PlaybackRate: playbackRate,
            Volume: volume,
            Autoplay: autoplay,
            SavedPositionSeconds: savedState?.PositionSeconds,
            LoopStartTime: hasValidLoop ? loopStart : null);
    }

    public TimeSpan ResolveStartPosition(TimeSpan duration)
    {
        if (LoopingActive && LoopStartTime is { } loopStart)
        {
            var clampedLoopStart = loopStart < TimeSpan.Zero ? TimeSpan.Zero : loopStart;
            if (duration > TimeSpan.Zero && clampedLoopStart > duration)
                return duration;

            return clampedLoopStart;
        }

        if (SavedPositionSeconds is not { } pos || pos <= 0 || double.IsNaN(pos) || double.IsInfinity(pos))
            return TimeSpan.Zero;

        if (duration > TimeSpan.Zero)
        {
            if (duration.TotalSeconds - pos <= NearEndResetThresholdSeconds)
                return TimeSpan.Zero;

            return TimeSpan.FromSeconds(Math.Clamp(pos, 0, duration.TotalSeconds));
        }

        return TimeSpan.FromSeconds(pos);
    }

    private static IReadOnlyList<LoopSection> ResolveSelectedSections(
        VideoMediaState? savedState,
        IReadOnlyList<LoopSection> availableSections)
    {
        if (savedState?.SelectedLoopSectionIds == null)
        {
            var first = availableSections.FirstOrDefault();
            return first != null ? [first] : [];
        }

        if (savedState.SelectedLoopSectionIds.Count == 0 || availableSections.Count == 0)
            return [];

        var byId = availableSections.ToDictionary(s => s.Id);
        var matched = new List<LoopSection>(savedState.SelectedLoopSectionIds.Count);
        foreach (var id in savedState.SelectedLoopSectionIds)
        {
            if (byId.TryGetValue(id, out var section) && !matched.Contains(section))
                matched.Add(section);
        }

        return matched;
    }
}
