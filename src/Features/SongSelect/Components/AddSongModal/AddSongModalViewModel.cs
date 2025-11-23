using System.Collections.ObjectModel;
using System.Reactive;
using System.Windows.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;

namespace Rehearse.Features.SongSelect.Components.AddSongModal;

public class AddSongModalViewModel : ViewModelBase
{
    [Reactive] public string Title { get; set; } = string.Empty;
    [Reactive] public string Artist { get; set; } = string.Empty;
    [Reactive] public string Notes { get; set; } = string.Empty;
    [Reactive] public string YoutubeUrl { get; set; } = string.Empty;


    [Reactive] public ObservableCollection<string> CurrentTags { get; set; } = [];
    [Reactive] public string NewTagText { get; set; } = string.Empty;
    public IEnumerable<string> AllKnownTagsForSuggestions { get; } = [];

    public ICommand AddTagCommand { get; }
    public ReactiveCommand<string, Unit> RemoveTagCommand { get; }
    public ICommand? ConfirmCommand { get; set; }
    public ICommand? CancelCommand { get; set; }

    public AddSongModalViewModel(IEnumerable<string>? allKnownTags = null)
    {
        CurrentTags = [];
        AllKnownTagsForSuggestions = allKnownTags ?? [];

        var canAddTag = this.WhenAnyValue(
            x => x.NewTagText,
            (newTag) => !string.IsNullOrWhiteSpace(newTag) &&
                        !CurrentTags.Contains(newTag.Trim(), StringComparer.OrdinalIgnoreCase)
        );

        AddTagCommand = ReactiveCommand.Create(AddTagFromInput, canAddTag);
        RemoveTagCommand = ReactiveCommand.Create<string>(RemoveTag);
    }

    private void AddTagFromInput()
    {
        var tag = NewTagText.Trim();
        if (!string.IsNullOrWhiteSpace(tag) && !CurrentTags.Contains(tag, StringComparer.OrdinalIgnoreCase))
        {
            CurrentTags.Add(tag);
        }
        NewTagText = string.Empty;
    }

    private void RemoveTag(string tag)
    {
        if (tag != null)
        {
            CurrentTags.Remove(tag);
        }
    }
}
