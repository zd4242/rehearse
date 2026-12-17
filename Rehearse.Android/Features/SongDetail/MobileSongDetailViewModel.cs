using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Windows.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Features.SongDetail.Tabs.TablatureDisplay;
using Rehearse.Mobile.Services;
using Rehearse.Models;
using Rehearse.Models.Media;

namespace Rehearse.Mobile.Features.SongDetail;

public sealed class TablatureTabOptionViewModel : ReactiveObject
{
    public TablatureMedia Media { get; }
    public string Title => string.IsNullOrWhiteSpace(Media.Title) ? "Tablature" : Media.Title;
    public int PageCount => Media.ImageIds.Count;
    [Reactive] public bool IsSelected { get; set; }

    public TablatureTabOptionViewModel(TablatureMedia media)
    {
        Media = media;
    }
}

public sealed class MobileSongDetailViewModel : ViewModelBase
{
    private readonly MobileLibraryRepository _repository;
    private readonly MobileStateStore _stateStore;
    private readonly IMobilePlatformServices _platformServices;
    private readonly Subject<Unit> _navigateBack = new();
    private readonly string? _primaryYouTubeUrl;

    public Song Song { get; }
    public string Title => Song.Title;
    public string ArtistText => string.IsNullOrWhiteSpace(Song.Artist) ? string.Empty : Song.Artist;
    public bool HasArtist => !string.IsNullOrWhiteSpace(Song.Artist);
    public string Notes => Song.Notes;
    public bool HasNotes => !string.IsNullOrWhiteSpace(Song.Notes);
    public bool HasYouTubeUrl => !string.IsNullOrWhiteSpace(_primaryYouTubeUrl);

    public ObservableCollection<TablatureTabOptionViewModel> TabOptions { get; } = [];
    public bool HasMultipleTabs => TabOptions.Count > 1;
    public bool HasAnyTabMedia => TabOptions.Count > 0;

    [Reactive] public IReadOnlyList<TablatureImage> ActivePages { get; private set; } = [];
    [Reactive] public TablatureTabOptionViewModel? SelectedTab { get; private set; }
    [Reactive] public bool IsNotesOpen { get; set; }
    [Reactive] public bool IsChromeVisible { get; set; } = true;
    [Reactive] public int CurrentPageNumber { get; set; }
    [Reactive] public int TotalPageCount { get; private set; }
    [Reactive] public double Zoom { get; set; } = TablatureZoom.Min;
    [Reactive] public double ScrollFraction { get; set; }
    [Reactive] public bool HasPages { get; private set; }

    [ObservableAsProperty] public string PageBadgeText { get; } = string.Empty;
    [ObservableAsProperty] public bool IsZoomed { get; }
    [ObservableAsProperty] public string ZoomText { get; } = "100%";

    public IObservable<Unit> NavigateBack => _navigateBack.AsObservable();

    public ICommand BackCommand { get; }
    public ICommand ToggleNotesCommand { get; }
    public ICommand OpenYouTubeCommand { get; }
    public ICommand SelectTabCommand { get; }
    public ICommand ResetZoomCommand { get; }
    public ICommand ToggleChromeCommand { get; }

    public MobileSongDetailViewModel(
        Song song,
        MobileLibraryRepository repository,
        MobileStateStore stateStore,
        IMobilePlatformServices platformServices)
    {
        Song = song;
        _repository = repository;
        _stateStore = stateStore;
        _platformServices = platformServices;
        _primaryYouTubeUrl = ResolvePrimaryYouTubeUrl(song);

        foreach (var tab in song.Media.OfType<TablatureMedia>())
            TabOptions.Add(new TablatureTabOptionViewModel(tab));

        BackCommand = ReactiveCommand.Create(() =>
        {
            PersistCurrentTabState();
            _navigateBack.OnNext(Unit.Default);
        });

        ToggleNotesCommand = ReactiveCommand.Create(() =>
        {
            IsNotesOpen = !IsNotesOpen;
        });

        OpenYouTubeCommand = ReactiveCommand.Create(() =>
        {
            if (!string.IsNullOrWhiteSpace(_primaryYouTubeUrl))
                _platformServices.OpenExternalUrl(_primaryYouTubeUrl);
        });

        SelectTabCommand = ReactiveCommand.Create<TablatureTabOptionViewModel>(SelectTab);

        ResetZoomCommand = ReactiveCommand.Create(() =>
        {
            Zoom = TablatureZoom.Min;
        });

        ToggleChromeCommand = ReactiveCommand.Create(ToggleChrome);

        this.WhenAnyValue(x => x.IsChromeVisible)
            .Subscribe(visible =>
            {
                if (!visible)
                    IsNotesOpen = false;

                _platformServices.SetImmersiveMode(!visible);
            })
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.CurrentPageNumber, x => x.TotalPageCount,
                (page, total) => total > 0 ? $"Page {Math.Max(1, page)} / {total}" : string.Empty)
            .ToPropertyEx(this, x => x.PageBadgeText)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.Zoom)
            .Select(TablatureZoom.IsZoomed)
            .ToPropertyEx(this, x => x.IsZoomed)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.Zoom)
            .Select(z => $"{Math.Round(z * 100):0}%")
            .ToPropertyEx(this, x => x.ZoomText)
            .DisposeWith(Disposables);

        if (TabOptions.Count > 0)
            SelectTab(TabOptions[0]);
    }

    public void ToggleChrome()
    {
        if (!HasPages)
            return;

        IsChromeVisible = !IsChromeVisible;
    }

    public bool HandleHardwareBack()
    {
        if (IsNotesOpen)
        {
            IsNotesOpen = false;
            return true;
        }

        PersistCurrentTabState();
        _navigateBack.OnNext(Unit.Default);
        return true;
    }

    private void SelectTab(TablatureTabOptionViewModel option)
    {
        if (ReferenceEquals(SelectedTab, option))
            return;

        PersistCurrentTabState();
        DisposeActiveBitmaps();

        foreach (var item in TabOptions)
            item.IsSelected = ReferenceEquals(item, option);

        SelectedTab = option;

        var loaded = new List<TablatureImage>();
        foreach (var imageId in option.Media.ImageIds)
        {
            var bitmap = _repository.LoadTablatureImage(imageId);
            if (bitmap != null)
                loaded.Add(new TablatureImage(imageId, bitmap));
        }

        if (_stateStore.Current.TabStates.TryGetValue(option.Media.Id, out var savedState))
        {
            Zoom = TablatureZoom.Clamp(savedState.Zoom);
            ScrollFraction = Math.Clamp(savedState.ScrollFraction, 0, 1);
        }
        else
        {
            Zoom = TablatureZoom.Min;
            ScrollFraction = 0;
        }

        ActivePages = loaded;
        TotalPageCount = loaded.Count;
        HasPages = loaded.Count > 0;
        CurrentPageNumber = loaded.Count > 0 ? 1 : 0;
    }

    public void PersistCurrentTabState()
    {
        if (SelectedTab is null)
            return;

        var mediaId = SelectedTab.Media.Id;
        var zoom = Zoom;
        var fraction = ScrollFraction;
        _stateStore.Update(state =>
        {
            state.TabStates[mediaId] = new MobileTabViewState
            {
                Zoom = zoom,
                ScrollFraction = fraction
            };
        });
    }

    private static string? ResolvePrimaryYouTubeUrl(Song song)
    {
        var yt = song.Media.OfType<YouTubeVideoMedia>()
            .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v.YouTubeUrl));
        if (yt != null)
            return yt.YouTubeUrl;

        var local = song.Media.OfType<LocalVideoMedia>()
            .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v.SourceYouTubeUrl));
        return local?.SourceYouTubeUrl;
    }

    private void DisposeActiveBitmaps()
    {
        foreach (var page in ActivePages)
            page.Image.Dispose();

        ActivePages = [];
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            PersistCurrentTabState();
            DisposeActiveBitmaps();
        }

        base.Dispose(disposing);
    }
}
