using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Subjects;
using System.Windows.Input;
using Avalonia.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Core.Input;
using Rehearse.Features.MainWindow;
using Rehearse.Features.Settings.Appearance;
using Rehearse.Features.Settings.Backup;
using Rehearse.Features.Settings.MobileSync;
using Rehearse.Features.Settings.Playback;
using Rehearse.Features.Settings.PracticeState;
using Rehearse.Features.Settings.SongList;
using Rehearse.Features.Settings.Storage;
using Rehearse.Features.Settings.Updates;
using Rehearse.Models;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.Settings;

public class SettingsViewModel : ViewModelBase
{
    [Reactive] public ViewModelBase SelectedCategoryViewModel { get; private set; }

    public AppearanceSettingsViewModel Appearance { get; }
    public PlaybackSettingsViewModel Playback { get; }
    public PracticeStateSettingsViewModel PracticeState { get; }
    public StorageSettingsViewModel Storage { get; }
    public BackupSettingsViewModel Backup { get; }
    public UpdatesSettingsViewModel Updates { get; }
    public SongListSettingsViewModel SongList { get; }
    public MobileSyncSettingsViewModel MobileSync { get; }

    public IReadOnlyList<SettingsCategoryItem> Categories { get; }

    private SettingsCategoryItem _selectedCategory;
    public SettingsCategoryItem SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedCategory, value);
            SelectedCategoryViewModel = value.ViewModel;
        }
    }

    public ICommand NavigateBackCommand { get; }

    private readonly Subject<Unit> _navigateBack = new();
    public IObservable<Unit> NavigateBack => _navigateBack;
    public IObservable<Song> OpenSongRequested => Storage.OpenSongRequested;

    public Func<Guid, Task>? PrepareForSongModificationAsync
    {
        get => Storage.PrepareForSongModificationAsync;
        set => Storage.PrepareForSongModificationAsync = value;
    }

    public SettingsViewModel(
        ISettingsService settingsService,
        ISongStateService songStateService,
        IStorageAnalysisService storageAnalysisService,
        IVideoOptimizationService videoOptimizationService,
        IYouTubeVideoDownloaderService youTubeDownloaderService,
        IBackupService backupService,
        IModalService modalService,
        INotificationService notificationService,
        IHotkeyService hotkeyService,
        AppUpdateViewModel appUpdate,
        IFfmpegPathService ffmpegPathService,
        IFilePickerService filePickerService,
        IMobileSyncServer mobileSyncServer)
    {
        Appearance = new AppearanceSettingsViewModel(settingsService).DisposeWith(Disposables);
        Playback = new PlaybackSettingsViewModel(settingsService).DisposeWith(Disposables);
        PracticeState = new PracticeStateSettingsViewModel(
            settingsService, songStateService, modalService, notificationService).DisposeWith(Disposables);
        Backup = new BackupSettingsViewModel(settingsService, backupService, filePickerService).DisposeWith(Disposables);
        Updates = new UpdatesSettingsViewModel(
            settingsService, appUpdate, ffmpegPathService, filePickerService, notificationService).DisposeWith(Disposables);
        Storage = new StorageSettingsViewModel(
            storageAnalysisService,
            videoOptimizationService,
            youTubeDownloaderService,
            backupService,
            settingsService,
            modalService,
            notificationService,
            NavigateToBackupCategory).DisposeWith(Disposables);
        SongList = new SongListSettingsViewModel(settingsService).DisposeWith(Disposables);
        MobileSync = new MobileSyncSettingsViewModel(settingsService, mobileSyncServer).DisposeWith(Disposables);

        Categories =
        [
            new SettingsCategoryItem("Appearance", Appearance),
            new SettingsCategoryItem("Playback", Playback),
            new SettingsCategoryItem("Practice State", PracticeState),
            new SettingsCategoryItem("Storage", Storage),
            new SettingsCategoryItem("Backup", Backup),
            new SettingsCategoryItem("Song List", SongList),
            new SettingsCategoryItem("Mobile Sync", MobileSync),
            new SettingsCategoryItem("Updates & Tools", Updates),
        ];

        _selectedCategory = Categories[0];
        SelectedCategoryViewModel = Categories[0].ViewModel;

        _navigateBack.DisposeWith(Disposables);
        NavigateBackCommand = ReactiveCommand.Create(() => _navigateBack.OnNext(Unit.Default));

        hotkeyService.PushExclusiveScope(this)
            .DisposeWith(Disposables);

        hotkeyService.RegisterMouse(new MouseGesture(MouseButton.XButton1), NavigateBackCommand, scope: this)
            .DisposeWith(Disposables);
    }

    private void NavigateToBackupCategory()
    {
        var backupItem = Categories.FirstOrDefault(c => c.ViewModel == Backup);
        if (backupItem != null)
            SelectedCategory = backupItem;
    }
}

public record SettingsCategoryItem(string Name, ViewModelBase ViewModel);
