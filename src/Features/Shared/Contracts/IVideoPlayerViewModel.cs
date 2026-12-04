using Rehearse.Features.Shared.MediaControls;
using Rehearse.Models;

namespace Rehearse.Features.Shared.Contracts;

public interface IVideoPlayerViewModel
{
    MediaControlsViewModel MediaControlsViewModel { get; }

    void ConfigureInitialState(VideoMediaState? savedState, bool isInitiallySelectedTab);
    void CaptureState(VideoMediaState target);
}
