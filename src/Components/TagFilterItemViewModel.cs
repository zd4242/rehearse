using ReactiveUI.Fody.Helpers;
using SongLibrary.Core;

namespace SongLibrary.Components;

public class TagFilterItemViewModel(string name) : ViewModelBase
{
    public string Name { get; } = name;
    [Reactive] public bool IsSelected { get; set; }
}