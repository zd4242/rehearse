using ReactiveUI.Fody.Helpers;

namespace SongLibrary.ViewModels.Components;

public class TagFilterItemViewModel(string name) : ViewModelBase
{
    public string Name { get; } = name;
    [Reactive] public bool IsSelected { get; set; }
}