using ReactiveUI.Fody.Helpers;
using Rehearse.Core;

namespace Rehearse.Features.SongSelect.Components;

public class TagFilterItemViewModel(string name) : ViewModelBase
{
    public string Name { get; } = name;
    [Reactive] public bool IsSelected { get; set; }
}