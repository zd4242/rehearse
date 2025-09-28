using ReactiveUI;
using SongLibrary.Core;

namespace SongLibrary.Features.Components.Modals;

public class ModalViewModel : ViewModelBase
{
    private bool _isVisible;
    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            this.RaiseAndSetIfChanged(ref _isVisible, value);
        }
    }

    private object? _content;
    public object? Content
    {
        get => _content;
        set
        {
            this.RaiseAndSetIfChanged(ref _content, value);
        }

    }
}