using System.Text.Json.Serialization;
using Rehearse.Enums;

namespace Rehearse.Models;

public class SongStateStore
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;
    public Dictionary<Guid, SongState> Songs { get; set; } = [];
}

public class SongState
{
    // Tabs & Layout
    public Guid? SelectedTabMediaId { get; set; }
    public bool? IsHomeTabSelected { get; set; }
    public Guid? ActiveVideoMediaId { get; set; }
    public Guid? DockedTablatureMediaId { get; set; }
    public bool? HasExplicitDockedState { get; set; }
    public bool? IsSidebarOpen { get; set; }
    public SidebarPanel? SidebarPanel { get; set; }
    public bool? IsTransportBarOpen { get; set; }

    // Per-media state keyed by MediaBase.Id
    public Dictionary<Guid, VideoMediaState>? Videos { get; set; }
    public Dictionary<Guid, TablatureMediaState>? Tablatures { get; set; }

    public VideoMediaState GetOrCreateVideoState(Guid mediaId)
    {
        Videos ??= [];
        if (!Videos.TryGetValue(mediaId, out var state))
        {
            state = new VideoMediaState();
            Videos[mediaId] = state;
        }

        return state;
    }

    public TablatureMediaState GetOrCreateTablatureState(Guid mediaId)
    {
        Tablatures ??= [];
        if (!Tablatures.TryGetValue(mediaId, out var state))
        {
            state = new TablatureMediaState();
            Tablatures[mediaId] = state;
        }

        return state;
    }

    [JsonIgnore]
    public bool IsEmpty =>
        SelectedTabMediaId == null
        && IsHomeTabSelected == null
        && ActiveVideoMediaId == null
        && DockedTablatureMediaId == null
        && HasExplicitDockedState == null
        && IsSidebarOpen == null
        && SidebarPanel == null
        && IsTransportBarOpen == null
        && (Videos == null || Videos.Count == 0)
        && (Tablatures == null || Tablatures.Count == 0);

    public SongState Clone()
    {
        var copy = new SongState
        {
            SelectedTabMediaId = SelectedTabMediaId,
            IsHomeTabSelected = IsHomeTabSelected,
            ActiveVideoMediaId = ActiveVideoMediaId,
            DockedTablatureMediaId = DockedTablatureMediaId,
            HasExplicitDockedState = HasExplicitDockedState,
            IsSidebarOpen = IsSidebarOpen,
            SidebarPanel = SidebarPanel,
            IsTransportBarOpen = IsTransportBarOpen
        };

        if (Videos != null && Videos.Count > 0)
        {
            var videos = new Dictionary<Guid, VideoMediaState>(Videos.Count);
            foreach (var (id, videoState) in Videos)
            {
                if (!videoState.IsEmpty)
                    videos[id] = videoState.Clone();
            }

            if (videos.Count > 0)
                copy.Videos = videos;
        }

        if (Tablatures != null && Tablatures.Count > 0)
        {
            var tablatures = new Dictionary<Guid, TablatureMediaState>(Tablatures.Count);
            foreach (var (id, tabState) in Tablatures)
            {
                if (!tabState.IsEmpty)
                    tablatures[id] = tabState.Clone();
            }

            if (tablatures.Count > 0)
                copy.Tablatures = tablatures;
        }

        return copy;
    }
}

public class VideoMediaState
{
    public double? PositionSeconds { get; set; }
    public double? PlaybackRate { get; set; }
    public double? Volume { get; set; }

    public bool? LoopingActive { get; set; }
    public bool? MultiLoopSectionModeActive { get; set; }
    public List<Guid>? SelectedLoopSectionIds { get; set; }
    public bool? PlayLoopIntroTicks { get; set; }
    public int? NumLoopIntroTicks { get; set; }

    [JsonIgnore]
    public bool IsEmpty =>
        PositionSeconds == null
        && PlaybackRate == null
        && Volume == null
        && LoopingActive == null
        && MultiLoopSectionModeActive == null
        && SelectedLoopSectionIds == null
        && PlayLoopIntroTicks == null
        && NumLoopIntroTicks == null;

    public VideoMediaState Clone() => new()
    {
        PositionSeconds = PositionSeconds,
        PlaybackRate = PlaybackRate,
        Volume = Volume,
        LoopingActive = LoopingActive,
        MultiLoopSectionModeActive = MultiLoopSectionModeActive,
        SelectedLoopSectionIds = SelectedLoopSectionIds != null ? [.. SelectedLoopSectionIds] : null,
        PlayLoopIntroTicks = PlayLoopIntroTicks,
        NumLoopIntroTicks = NumLoopIntroTicks
    };
}

public class TablatureMediaState
{
    public Guid? SelectedImageId { get; set; }
    public double? Zoom { get; set; }
    public bool? FollowVideo { get; set; }
    public bool? ShowLineHighlight { get; set; }
    public bool? ShowPlayhead { get; set; }

    [JsonIgnore]
    public bool IsEmpty =>
        SelectedImageId == null
        && Zoom == null
        && FollowVideo == null
        && ShowLineHighlight == null
        && ShowPlayhead == null;

    public TablatureMediaState Clone() => new()
    {
        SelectedImageId = SelectedImageId,
        Zoom = Zoom,
        FollowVideo = FollowVideo,
        ShowLineHighlight = ShowLineHighlight,
        ShowPlayhead = ShowPlayhead
    };
}
