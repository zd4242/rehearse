using System.Reactive.Disposables;
using System.Reactive.Linq;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Enums;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.Settings.SongList;

public class SongListSettingsViewModel : ViewModelBase
{
    private readonly ISettingsService _settingsService;

    [Reactive] public SongSortOption DefaultSortOption { get; set; }
    [Reactive] public bool DefaultSortDescending { get; set; }
    [Reactive] public SongViewType DefaultViewType { get; set; }
    [Reactive] public bool ShowFavoritedSongsFirst { get; set; }

    public IReadOnlyList<SongSortOption> SortOptions { get; } =
        [SongSortOption.LastPracticed, SongSortOption.Title, SongSortOption.Artist];

    public IReadOnlyList<SongViewType> ViewTypeOptions { get; } =
        [SongViewType.Grid, SongViewType.Details];

    public SongListSettingsViewModel(ISettingsService settingsService)
    {
        _settingsService = settingsService;

        var current = settingsService.Current;
        DefaultSortOption = current.DefaultSortOption;
        DefaultSortDescending = current.DefaultSortDescending;
        DefaultViewType = current.DefaultViewType;
        ShowFavoritedSongsFirst = current.ShowFavoritedSongsFirst;

        this.WhenAnyValue(x => x.DefaultSortOption)
            .Skip(1)
            .Subscribe(v => _settingsService.Update(s => s.DefaultSortOption = v))
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.DefaultSortDescending)
            .Skip(1)
            .Subscribe(v => _settingsService.Update(s => s.DefaultSortDescending = v))
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.DefaultViewType)
            .Skip(1)
            .Subscribe(v => _settingsService.Update(s => s.DefaultViewType = v))
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.ShowFavoritedSongsFirst)
            .Skip(1)
            .Subscribe(v => _settingsService.Update(s => s.ShowFavoritedSongsFirst = v))
            .DisposeWith(Disposables);
    }
}
