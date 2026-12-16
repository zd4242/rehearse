using System.IO;
using System.Reactive;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Enums;
using Rehearse.Features.MainWindow;
using Rehearse.Platform;
using Rehearse.Services;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.Settings.Updates;

public class UpdatesSettingsViewModel : ViewModelBase
{
    private readonly ISettingsService _settings;
    private readonly IFfmpegPathService _ffmpeg;
    private int _ffmpegChecks;

    public UpdatesSettingsViewModel(
        ISettingsService settings,
        AppUpdateViewModel appUpdate,
        IFfmpegPathService ffmpeg,
        IFilePickerService filePicker,
        INotificationService notifications)
    {
        _settings = settings;
        _ffmpeg = ffmpeg;
        AppUpdate = appUpdate;
        FfmpegDirectory = settings.Current.FfmpegDirectory ?? string.Empty;

        SetModeCommand = ReactiveCommand.Create<AppUpdateMode>(mode => _settings.Update(s => s.UpdateMode = mode))
            .DisposeWith(Disposables);
        ViewReleasesCommand = ReactiveCommand.Create(() => ShellIntegration.OpenUrl(AppVersion.ReleasesUrl))
            .DisposeWith(Disposables);
        OpenLogsFolderCommand = ReactiveCommand.Create(() =>
        {
            var logs = AppDataPaths.Default.LogsDirectory;
            Directory.CreateDirectory(logs);
            ShellIntegration.OpenFolderInFileBrowser(logs);
        }).DisposeWith(Disposables);

        BrowseFfmpegCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            if (await filePicker.OpenFolderPickerAsync("Choose the folder containing ffmpeg and ffprobe") is { } folder)
                FfmpegDirectory = folder;
        }).DisposeWith(Disposables);
        ClearFfmpegCommand = ReactiveCommand.Create(() => { FfmpegDirectory = string.Empty; }).DisposeWith(Disposables);
        RecheckFfmpegCommand = ReactiveCommand.CreateFromTask(CheckFfmpegAsync).DisposeWith(Disposables);
        RecheckFfmpegCommand.ThrownExceptions
            .Subscribe(ex => notifications.ShowError($"Couldn't check FFmpeg: {ex.Message}", ex))
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.FfmpegDirectory)
            .Skip(1)
            .Subscribe(v => _settings.Update(s => s.FfmpegDirectory = string.IsNullOrWhiteSpace(v) ? null : v.Trim()))
            .DisposeWith(Disposables);

        // The settings save as it's typed; look again once typing has paused.
        this.WhenAnyValue(x => x.FfmpegDirectory)
            .Skip(1)
            .Throttle(TimeSpan.FromMilliseconds(500), RxApp.MainThreadScheduler)
            .Subscribe(_dir => { _ = CheckFfmpegAsync(); })
            .DisposeWith(Disposables);

        settings.SettingsChanged
            .Subscribe(_ =>
            {
                this.RaisePropertyChanged(nameof(IsAutomatic));
                this.RaisePropertyChanged(nameof(IsNotifyOnly));
                this.RaisePropertyChanged(nameof(IsOff));
                this.RaisePropertyChanged(nameof(ModeDescription));
                this.RaisePropertyChanged(nameof(LastCheckedText));
            })
            .DisposeWith(Disposables);

        RxApp.MainThreadScheduler.Schedule(() => _ = CheckFfmpegAsync());
    }

    public AppUpdateViewModel AppUpdate { get; }

    public ReactiveCommand<AppUpdateMode, Unit> SetModeCommand { get; }
    public ReactiveCommand<Unit, bool> ViewReleasesCommand { get; }
    public ReactiveCommand<Unit, Unit> OpenLogsFolderCommand { get; }
    public ReactiveCommand<Unit, Unit> BrowseFfmpegCommand { get; }
    public ReactiveCommand<Unit, Unit> ClearFfmpegCommand { get; }
    public ReactiveCommand<Unit, Unit> RecheckFfmpegCommand { get; }

    public bool IsAutomatic => _settings.Current.UpdateMode == AppUpdateMode.Automatic;
    public bool IsNotifyOnly => _settings.Current.UpdateMode == AppUpdateMode.NotifyOnly;
    public bool IsOff => _settings.Current.UpdateMode == AppUpdateMode.Off;

    public string ModeDescription => _settings.Current.UpdateMode switch
    {
        AppUpdateMode.Automatic =>
            "Checks on start and every few hours. Small updates download quietly in the background and install when you close Rehearse; larger ones ask first.",
        AppUpdateMode.NotifyOnly =>
            "Checks on start and every few hours, and says when an update is out. Nothing is downloaded until you click Download.",
        _ => "Never checks on its own. You can still check here whenever you like.",
    };

    public string LastCheckedText => _settings.Current.LastUpdateCheckAt is { } at ? $"Checked {Age(DateTimeOffset.Now - at)}" : "Not checked yet";

    /// <summary>The folder with ffmpeg and ffprobe, when not using the bundled copy or the PATH.</summary>
    [Reactive] public string FfmpegDirectory { get; set; }

    [Reactive] public bool IsFfmpegChecking { get; private set; }
    [Reactive] public bool IsFfmpegFound { get; private set; }
    [Reactive] public string FfmpegStatusText { get; private set; } = "Checking\u2026";
    [Reactive] public string FfmpegPathText { get; private set; } = string.Empty;

    private async Task CheckFfmpegAsync()
    {
        var check = ++_ffmpegChecks;
        IsFfmpegChecking = true;
        try
        {
            var status = await _ffmpeg.CheckStatusAsync();
            if (check != _ffmpegChecks)
                return;

            IsFfmpegFound = status.IsAvailable;
            FfmpegPathText = status.FfmpegPath ?? string.Empty;
            FfmpegStatusText = status switch
            {
                { IsAvailable: true } => $"Found ({SourceName(status.Source)}): {status.VersionLine}",
                { IsFfmpegAvailable: true } => "ffmpeg was found, but ffprobe wasn't. Both are needed.",
                _ => "Not found. FFmpeg is needed for YouTube downloads, video optimization and tablature extraction.",
            };
        }
        finally
        {
            if (check == _ffmpegChecks)
                IsFfmpegChecking = false;
        }
    }

    private static string SourceName(FfmpegSource source) => source switch
    {
        FfmpegSource.Custom => "your folder",
        FfmpegSource.Bundled => "bundled with Rehearse",
        FfmpegSource.SystemPath => "on the system PATH",
        _ => "not found",
    };

    private static string Age(TimeSpan age) => age switch
    {
        { TotalMinutes: < 1 } => "just now",
        { TotalMinutes: < 60 } => $"{(int)age.TotalMinutes}m ago",
        { TotalHours: < 48 } => $"{(int)age.TotalHours}h ago",
        _ => $"{(int)age.TotalDays}d ago",
    };
}
