using System.Text.RegularExpressions;
using Rehearse.Models;
using Rehearse.Models.Media;

namespace Rehearse.Features.SongDetail.Tabs.TablatureDisplay;

/// <summary>
/// Resolves which video media tab in a song is compatible with a tablature's extraction metadata
/// (exact id match, linked video pair, or shared YouTube video id).
/// </summary>
public static partial class TablatureSourceVideoResolver
{
    public static SongTabViewModel? ResolveVideoTab(
        TablatureExtractionMetadata? metadata,
        IReadOnlyList<SongTabViewModel> videoTabs,
        SongTabViewModel? activeVideoTab)
    {
        if (metadata == null || videoTabs.Count == 0)
            return null;

        if (activeVideoTab != null && GetMatchPriority(metadata, activeVideoTab.Media as VideoMediaBase) > 0)
            return activeVideoTab;

        SongTabViewModel? bestTab = null;
        var bestScore = 0;

        foreach (var tab in videoTabs)
        {
            var priority = GetMatchPriority(metadata, tab.Media as VideoMediaBase);
            if (priority <= 0)
                continue;

            // Slight preference for local video over YouTube when two tabs share the same match tier.
            var score = priority * 10 + (tab.IsLocalVideo ? 1 : 0);
            if (score > bestScore)
            {
                bestScore = score;
                bestTab = tab;
            }
        }

        return bestTab;
    }

    public static int GetMatchPriority(TablatureExtractionMetadata metadata, VideoMediaBase? candidate)
    {
        if (candidate == null)
            return 0;

        if (metadata.SourceVideoMediaId is { } sourceId && sourceId != Guid.Empty)
        {
            if (candidate.Id == sourceId)
                return 3;

            if (candidate.LinkedMediaId == sourceId)
                return 2;
        }

        var sourceYtId = ExtractYouTubeVideoId(metadata.SourceYouTubeUrl);
        if (!string.IsNullOrEmpty(sourceYtId))
        {
            var candidateUrl = candidate switch
            {
                YouTubeVideoMedia yt => yt.YouTubeUrl,
                LocalVideoMedia local => local.SourceYouTubeUrl,
                _ => null
            };

            var candidateYtId = ExtractYouTubeVideoId(candidateUrl);
            if (!string.IsNullOrEmpty(candidateYtId)
                && string.Equals(sourceYtId, candidateYtId, StringComparison.OrdinalIgnoreCase))
            {
                return 1;
            }
        }

        return 0;
    }

    public static string? ExtractYouTubeVideoId(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return null;

        var match = YouTubeIdRegex().Match(url);
        return match.Success ? match.Groups[1].Value : null;
    }

    [GeneratedRegex(@"(?:youtube\.com/(?:watch\?(?:.*&)?v=|embed/|shorts/)|youtu\.be/)([A-Za-z0-9_-]{11})", RegexOptions.IgnoreCase)]
    private static partial Regex YouTubeIdRegex();
}
