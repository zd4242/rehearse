using System.Reactive;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Enums;
using Rehearse.Models.Storage;
using Rehearse.Platform;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.MainWindow;

public enum AppUpdateState
{
    /// <summary>Nothing to show: up to date, not checked, or dismissed.</summary>
    None,

    /// <summary>A newer version is out.</summary>
    Available,

    /// <summary>Downloading it, to install once the app closes.</summary>
    Downloading,

    /// <summary>Downloaded and verified: it's installed as the app closes.</summary>
    Ready,
}

/// <summary>
/// Whether a newer version of the app is out, shown as a small pill in the title bar only while there is something
/// to say. Checked a few seconds after start and every few hours after, unless Settings turns it off. In Automatic
/// mode a small update is downloaded without a word, and a larger one waits to be asked for. Nothing is ever
/// installed until the app closes, and the songs and settings are copied aside first.
/// </summary>
public sealed class AppUpdateViewModel : ViewModelBase
{
    /// <summary>Updates up to this size are downloaded without asking in Automatic mode.</summary>
    public const long AutoDownloadMaxBytes = 25L * 1024 * 1024;

    private static readonly TimeSpan _toastTime = TimeSpan.FromSeconds(5);

    private readonly IAppUpdateService _updates;
    private readonly ISettingsService _settings;
    private readonly INotificationService _notifications;
    private readonly IBackupService _backups;
    private readonly ILoggingService _logging;
    private readonly Subject<Unit> _restartRequested = new();
    private CancellationTokenSource? _download;
    private bool _backedUp;

    public AppUpdateViewModel(
        IAppUpdateService updates,
        ISettingsService settings,
        INotificationService notifications,
        IBackupService backups,
        ILoggingService logging)
    {
        _updates = updates;
        _settings = settings;
        _notifications = notifications;
        _backups = backups;
        _logging = logging;

        var canAct = this.WhenAnyValue(vm => vm.IsChecking).Select(checking => !checking);
        CheckNowCommand = ReactiveCommand.CreateFromTask(() => CheckAsync(manual: true), canAct);
        DownloadCommand = ReactiveCommand.CreateFromTask(() => DownloadAsync(quiet: false));
        CancelDownloadCommand = ReactiveCommand.Create(() => _download?.Cancel());
        RestartNowCommand = ReactiveCommand.Create(() =>
        {
            _updates.RestartAfterExit();
            _restartRequested.OnNext(Unit.Default);
        });
        SkipVersionCommand = ReactiveCommand.Create(SkipVersion);
        HideCommand = ReactiveCommand.Create(() => Show(AppUpdateState.None));
        OpenReleaseNotesCommand = ReactiveCommand.Create(() => ShellIntegration.OpenUrl(ReleaseUrl));

        settings.SettingsChanged
            .Select(s => s.UpdateMode)
            .DistinctUntilChanged()
            .Where(mode => mode == AppUpdateMode.Off)
            .Subscribe(_ =>
            {
                if (State == AppUpdateState.Available)
                    Show(AppUpdateState.None);
            })
            .DisposeWith(Disposables);

        _restartRequested.DisposeWith(Disposables);
    }

    /// <summary>The newer release, while there's something to show about it.</summary>
    [Reactive] public AvailableAppUpdate? Available { get; private set; }

    [Reactive] public AppUpdateState State { get; private set; }

    /// <summary>A request to GitHub for the newest release is under way.</summary>
    [Reactive] public bool IsChecking { get; private set; }

    /// <summary>The version downloaded, which is installed once the app closes.</summary>
    [Reactive] public string? ReadyVersion { get; private set; }

    /// <summary>How much of the download has arrived, 0–100.</summary>
    [Reactive] public int Percent { get; private set; }

    public bool IsShown => State != AppUpdateState.None;
    public bool IsAvailable => State == AppUpdateState.Available;
    public bool IsDownloading => State == AppUpdateState.Downloading;
    public bool IsReady => State == AppUpdateState.Ready;

    /// <summary>"v1.2.0", "Updating 42%", "Restart to update": the pill's text.</summary>
    public string Label => State switch
    {
        AppUpdateState.Available => $"v{Available?.Version}",
        AppUpdateState.Downloading => $"Updating {Percent}%",
        AppUpdateState.Ready => "Restart to update",
        _ => "",
    };

    /// <summary>One sentence for the flyout about where things stand.</summary>
    public string Message => State switch
    {
        AppUpdateState.Available => $"Version {Available?.Version} is out · {SizeText}",
        AppUpdateState.Downloading => $"Downloading version {Available?.Version} in the background.",
        AppUpdateState.Ready => $"Version {ReadyVersion} is downloaded. It's installed when you close Rehearse, or restart now.",
        _ => "",
    };

    /// <summary>"2.4 MB update", "165 MB update".</summary>
    public string SizeText => Available is { } update
        ? $"{ByteSizeFormatter.Format(update.DownloadBytes)} {(update.IsDelta ? "update" : "full download")}"
        : "";

    public string ReleaseUrl => Available?.ReleaseUrl ?? AppVersion.ReleasesUrl;

    /// <summary>"1.2.0 (15b6f95) · Standard".</summary>
    public string VersionText => $"{AppVersion.Text} · {_updates.Edition}";

    public bool IsInstalled => _updates.IsInstalled;

    public ReactiveCommand<Unit, Unit> CheckNowCommand { get; }
    public ReactiveCommand<Unit, Unit> DownloadCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelDownloadCommand { get; }
    public ReactiveCommand<Unit, Unit> RestartNowCommand { get; }

    /// <summary>Don't mention this version again (a manual check still shows it).</summary>
    public ReactiveCommand<Unit, Unit> SkipVersionCommand { get; }

    /// <summary>Put the pill away; a downloaded version is still installed when the app closes.</summary>
    public ReactiveCommand<Unit, Unit> HideCommand { get; }

    public ReactiveCommand<Unit, bool> OpenReleaseNotesCommand { get; }

    /// <summary>Restart now was pressed: the window is to close, and the new version starts once it has.</summary>
    public IObservable<Unit> RestartRequested => _restartRequested.AsObservable();

    /// <summary>
    /// The window is up: say so if this is the first start since an update, pick up a version already downloaded, and
    /// begin checking now and then.
    /// </summary>
    public void Start()
    {
        if (_updates.CurrentVersion is { } running && _settings.Current.LastRunVersion != running)
        {
            if (_settings.Current.LastRunVersion is not null)
                _notifications.ShowSuccess($"Updated to Rehearse v{running}.", _toastTime);
            _settings.Update(s => s.LastRunVersion = running);
        }

        if (_updates.PendingVersion is { } pending)
        {
            ReadyVersion = pending;
            Show(AppUpdateState.Ready);
        }

        var random = new Random();
        new UpdateScheduler(RxApp.MainThreadScheduler, random.NextDouble, () => _ = CheckAsync())
            .DisposeWith(Disposables)
            .Start();
    }

    /// <summary>
    /// One request to GitHub. Run on its own it says nothing unless asked for: a failed check isn't worth interrupting anyone over.
    /// </summary>
    /// <param name="manual">Asked for: says how it went, and shows a version that was skipped.</param>
    public async Task CheckAsync(bool manual = false)
    {
        var mode = _settings.Current.UpdateMode;
        if (!_updates.IsInstalled)
        {
            if (manual)
                _notifications.ShowInformation("This copy of Rehearse isn't an installed release, so it has no updates to look for.");
            return;
        }

        if (!manual && mode == AppUpdateMode.Off || IsChecking)
            return;

        if (State is AppUpdateState.Downloading or AppUpdateState.Ready)
        {
            if (manual)
                _notifications.ShowInformation(Message, _toastTime);
            return;
        }

        AvailableAppUpdate? latest;
        IsChecking = true;
        try
        {
            latest = await _updates.CheckAsync();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logging.Warning($"Update check failed: {ex.Message}");
            if (manual)
                _notifications.ShowError("Couldn't reach GitHub to check for a newer version. Try again later.", _toastTime);
            return;
        }
        finally
        {
            IsChecking = false;
        }

        _settings.Update(s => s.LastUpdateCheckAt = DateTimeOffset.Now);
        if (latest is null)
        {
            if (manual)
                _notifications.ShowSuccess($"You have the newest version, {_updates.CurrentVersion}.", _toastTime);
            return;
        }

        if (!manual && latest.Version == _settings.Current.SkippedAppVersion)
            return;

        Available = latest;
        Show(AppUpdateState.Available);
        if (!manual && mode == AppUpdateMode.Automatic && latest.DownloadBytes <= AutoDownloadMaxBytes)
            await DownloadAsync(quiet: true);
    }

    /// <summary>
    /// The app is closing with a downloaded version waiting: copy the songs, state and settings aside first, so that
    /// whatever the new version does to them, these stay as this one left them. Safe to call more than once.
    /// </summary>
    public void PrepareForExit()
    {
        var target = ReadyVersion ?? _updates.PendingVersion;
        if (target is null || _backedUp)
            return;

        _backedUp = true;
        _settings.FlushSynchronously();
        try
        {
            // Off this thread, so nothing waits on a UI that has stopped.
            Task.Run(() => _backups.CreatePreUpdateBackupAsync(_updates.CurrentVersion ?? AppVersion.Text, target)).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            _logging.Error("Failed to create the pre-update backup", ex);
        }
    }

    private async Task DownloadAsync(bool quiet)
    {
        if (Available is not { } release)
            return;

        using var download = _download = new CancellationTokenSource();
        Percent = 0;
        Show(AppUpdateState.Downloading);
        try
        {
            await _updates.DownloadAsync(release, new Progress<int>(OnProgress), download.Token);
            ReadyVersion = release.Version;
            Show(AppUpdateState.Ready);
            if (!quiet)
                _notifications.ShowSuccess($"Version {release.Version} is downloaded: restart now, or it's installed when you close Rehearse.", _toastTime);
        }
        catch (OperationCanceledException)
        {
            Show(AppUpdateState.Available);
        }
        catch (Exception ex)
        {
            _logging.Warning($"Update download failed: {ex.Message}");
            Show(AppUpdateState.Available);
            if (!quiet)
                _notifications.ShowError($"Couldn't download version {release.Version}: {ex.Message} Try again, or get it from the release page.", _toastTime);
        }
        finally
        {
            _download = null;
        }
    }

    private void OnProgress(int percent)
    {
        Percent = Math.Clamp(percent, 0, 100);
        this.RaisePropertyChanged(nameof(Label));
    }

    private void SkipVersion()
    {
        if (Available is { } release)
            _settings.Update(s => s.SkippedAppVersion = release.Version);
        Show(AppUpdateState.None);
    }

    private void Show(AppUpdateState state)
    {
        State = state;
        this.RaisePropertyChanged(nameof(IsShown));
        this.RaisePropertyChanged(nameof(IsAvailable));
        this.RaisePropertyChanged(nameof(IsDownloading));
        this.RaisePropertyChanged(nameof(IsReady));
        this.RaisePropertyChanged(nameof(Label));
        this.RaisePropertyChanged(nameof(Message));
        this.RaisePropertyChanged(nameof(SizeText));
        this.RaisePropertyChanged(nameof(ReleaseUrl));
    }
}
