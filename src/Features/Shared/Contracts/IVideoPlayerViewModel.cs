using Rehearse.Features.Shared.MediaControls;

namespace Rehearse.Features.Shared.Contracts;

public interface IVideoPlayerViewModel
{
    MediaControlsViewModel MediaControlsViewModel { get; }
}
