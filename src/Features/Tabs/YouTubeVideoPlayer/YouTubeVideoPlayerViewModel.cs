using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Text.RegularExpressions;
using System.Windows.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Components.Modals.Confirmation;
using Rehearse.Components.Modals.TextEdit;
using Rehearse.Core;
using Rehearse.Enums;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Services.Contracts;
using WebViewControl;

namespace Rehearse.Features.Tabs.YouTubeVideoPlayer;

public class YouTubeVideoPlayerViewModel : ViewModelBase
{
    private const int _minLoopIntroTicks = 1;
    private const int _maxLoopIntroTicks = 8;

    private readonly IModalService _modalService;
    private readonly ILoggingService _loggingService;
    private readonly ISongDataService _songDataService;
    private readonly INotificationService _notificationService;
    private readonly IAudioPlaybackService _audioPlaybackService;
    private bool _loopingInProgress = false;
    private bool _isInitializing = false;
    private bool _isDisposed = false;

    [Reactive] public WebView? WebView { get; set; }
    [Reactive] public YoutubePlayerController? YoutubePlayerController { get; private set; }

    [Reactive] public Song? Song { get; set; } // Need for saving
    [Reactive] public YouTubeVideoMedia? YoutubeVideoMedia { get; set; }
    [Reactive] public string? VideoUrl { get; set; }
    [Reactive] public string? InputUrl { get; set; }
    [Reactive] private string ParsedVideoId { get; set; } = string.Empty;
    [Reactive] private bool HasInitializedPlayer { get; set; }

    [Reactive] public ObservableCollection<LoopSection> SelectedLoopSections { get; set; } = [];
    [Reactive] public ObservableCollection<LoopSection> LoopSections { get; set; } = [];
    [Reactive] public TimeSpan? LoopingStartTime { get; set; }
    [Reactive] public TimeSpan? LoopingEndTime { get; set; }
    [Reactive] private bool LoopSectionTimesValid { get; set; }
    [Reactive] private bool SingleActiveLoopSection { get; set; }
    [Reactive] public bool MultiLoopSectionModeActive { get; set; }
    public SelectionMode CurrentLoopSectionSelectionMode =>
        MultiLoopSectionModeActive ? SelectionMode.Multiple | SelectionMode.Toggle : SelectionMode.Single;

    [Reactive] public TimeSpan CurrentTime { get; private set; }
    [Reactive] public TimeSpan Duration { get; private set; }
    [Reactive] public string? PlayerState { get; private set; }

    [Reactive] public bool ModalOpen { get; private set; } = false;
    [Reactive] public bool IsPlaying { get; private set; }
    [Reactive] public bool LoopingActive { get; private set; }
    [Reactive] public bool PlayLoopIntroTicks { get; internal set; }
    [Reactive] public int NumLoopIntroTicks { get; set; } = 3;
    [Reactive] public double PlaybackRate { get; private set; } = 1.0;

    [Reactive] public VideoPlayerDisplayState CurrentState { get; private set; } = VideoPlayerDisplayState.Loading;
    [ObservableAsProperty] public bool IsLoading { get; }
    [ObservableAsProperty] public bool CanShowPlayer { get; }
    [ObservableAsProperty] public bool ShowInvalidUrlMessage { get; }
    [ObservableAsProperty] public bool ShowErrorMessage { get; }
    [ObservableAsProperty] public bool IsControlsEnabled { get; } // For enabling/disabling player controls

    public ICommand PlayPauseVideoCommand { get; private set; }
    public ICommand ToggleLoopCommand { get; private set; }
    public ICommand SkipForwardCommand { get; private set; }
    public ICommand SkipBackwardCommand { get; private set; }
    public ICommand IncreasePlaybackRateCommand { get; private set; }
    public ICommand DecreasePlaybackRateCommand { get; private set; }

    public ICommand SetLoopStartCommand { get; private set; }
    public ICommand SetLoopEndCommand { get; private set; }
    public ICommand AddNewLoopSectionCommand { get; private set; }
    public ICommand RestartLoopCommand { get; private set; }
    public ICommand SaveUrlCommand { get; private set; }
    public ReactiveCommand<LoopSection, Unit> EditLoopSectionNameCommand { get; private set; }
    public ReactiveCommand<LoopSection, Unit> DeleteLoopSectionCommand { get; private set; }

    public YouTubeVideoPlayerViewModel(
        IModalService modalService,
        ILoggingService loggingService,
        ISongDataService songDataService,
        INotificationService notificationService,
        IAudioPlaybackService audioPlaybackService)
    {
        _modalService = modalService;
        _loggingService = loggingService;
        _songDataService = songDataService;
        _notificationService = notificationService;
        _audioPlaybackService = audioPlaybackService;

        SaveUrlCommand = ReactiveCommand.CreateFromTask(SaveUrlAsync);

        PlayPauseVideoCommand = ReactiveCommand.Create(() =>
        {
            if (YoutubePlayerController == null)
                return;

            if (IsPlaying)
                YoutubePlayerController.PauseVideo();
            else
                YoutubePlayerController.PlayVideo();
        });

        ToggleLoopCommand = ReactiveCommand.Create(() => LoopingActive = !LoopingActive);
        SkipForwardCommand = ReactiveCommand.Create(() => YoutubePlayerController?.SkipForwards(5));
        SkipBackwardCommand = ReactiveCommand.Create(() => YoutubePlayerController?.SkipBackwards(5));
        IncreasePlaybackRateCommand = ReactiveCommand.Create(() => YoutubePlayerController?.IncreasePlaybackRate(0.1));
        DecreasePlaybackRateCommand = ReactiveCommand.Create(() => YoutubePlayerController?.DecreasePlaybackRate(0.1));

        var canSetLoopTimes = this.WhenAnyValue(x => x.SingleActiveLoopSection, x => x.LoopingStartTime, x => x.LoopingEndTime)
                                .Select(tuple => tuple is { Item1: true, Item2: not null, Item3: not null })
                                .ObserveOn(RxApp.MainThreadScheduler);

        SetLoopStartCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            if (SelectedLoopSections.Count == 1 && YoutubePlayerController != null)
            {
                SelectedLoopSections[0].StartTime = TimeSpan.FromSeconds(YoutubePlayerController.CurrentTime);
                UpdateLoopSectionTimings(SelectedLoopSections);
                await SaveLoopSectionsAsync();
            }
        }, canSetLoopTimes);

        SetLoopEndCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            if (SelectedLoopSections.Count == 1 && YoutubePlayerController != null)
            {
                SelectedLoopSections[0].EndTime = TimeSpan.FromSeconds(YoutubePlayerController.CurrentTime);
                UpdateLoopSectionTimings(SelectedLoopSections);
                await SaveLoopSectionsAsync();
            }
        }, canSetLoopTimes);

        var anyLoopSectionSelected = this.WhenAnyValue(x => x.LoopSectionTimesValid)
                                         .Select(isValid => isValid)
                                         .ObserveOn(RxApp.MainThreadScheduler);

        RestartLoopCommand = ReactiveCommand.Create(RestartLoopAsync, anyLoopSectionSelected);
        AddNewLoopSectionCommand = ReactiveCommand.Create(AddNewLoopSectionAsync);
        EditLoopSectionNameCommand = ReactiveCommand.Create<LoopSection>(EditLoopSectionName);
        DeleteLoopSectionCommand = ReactiveCommand.Create<LoopSection>(TryDeleteLoopSection);

        SetUpObservables();
    }

    private void SetUpObservables()
    {
        BindToVideoPlayerState();

        this.WhenAnyValue(x => x.YoutubePlayerController)
            .WhereNotNull()
            .Subscribe(BindToYoutubePlayerController)
            .DisposeWith(Disposables);

        _modalService.WhenAnyValue(x => x.IsModalOpen)
            .ObserveOn(RxApp.MainThreadScheduler)
            .BindTo(this, vm => vm.ModalOpen)
            .DisposeWith(Disposables);

        // When WebView is set OR ParsedVideoId changes, re-initialize the player
        this.WhenAnyValue(x => x.WebView, x => x.ParsedVideoId)
            .DistinctUntilChanged()
            .Where(tuple => tuple.Item1 != null
                            && !string.IsNullOrWhiteSpace(tuple.Item2)
                            && !HasInitializedPlayer)
            .Throttle(TimeSpan.FromMilliseconds(100), RxApp.MainThreadScheduler)
            .Subscribe(tuple => InitializePlayerInstance(tuple.Item1!, tuple.Item2!))
            .DisposeWith(Disposables);

        // Update LoopSections when VideoMedia changes
        this.WhenAnyValue(x => x.YoutubeVideoMedia)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(tab =>
            {
                if (tab != null)
                {
                    LoopSections = tab.LoopSections;
                    SelectedLoopSections = (LoopSections.Count > 0) ? [LoopSections.First()] : [];
                }
                else
                {
                    LoopSections.Clear();
                    SelectedLoopSections = [];
                }
            })
            .DisposeWith(Disposables);

        // Bind to VideoMedia's video URL
        this.WhenAnyValue(x => x.YoutubeVideoMedia)
             .Select(tab => tab == null ? Observable.Return<string?>(null) : tab.WhenAnyValue(t => t.YouTubeUrl))
             .Switch()
             .ObserveOn(RxApp.MainThreadScheduler)
             .BindTo(this, vm => vm.VideoUrl)
             .DisposeWith(Disposables);

        // When VideoUrl changes, parse it and update state
        this.WhenAnyValue(x => x.VideoUrl)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(HandleYoutubeUrlChange)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.CurrentTime, x => x.LoopingActive, x => x.LoopingStartTime, x => x.LoopingEndTime)
            .Where(tuple => tuple.Item2 && tuple.Item3 != null && tuple.Item4 != null)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(async tuple =>
            {
                var (currentTime, _, startTime, endTime) = tuple;
                if (currentTime > endTime || currentTime < startTime)
                {
                    await RestartLoopAsync();
                }
            })
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.MultiLoopSectionModeActive)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(_ => this.RaisePropertyChanged(nameof(CurrentLoopSectionSelectionMode)))
            .DisposeWith(Disposables);

        // Bind to selected loop section changes
        this.WhenAnyValue(x => x.SelectedLoopSections)
            .Select(sections =>
            {
                if (sections == null)
                {
                    return Observable.Return(Enumerable.Empty<LoopSection>().ToList() as IReadOnlyList<LoopSection>);
                }

                return Observable.FromEventPattern<NotifyCollectionChangedEventHandler, NotifyCollectionChangedEventArgs>(
                        handler => sections.CollectionChanged += handler,
                        handler => sections.CollectionChanged -= handler)
                    .Select(_ => sections.ToList() as IReadOnlyList<LoopSection>)
                    .StartWith(sections.ToList());
            })
            .Switch()
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(UpdateLoopSectionTimings)
            .DisposeWith(Disposables);
    }

    private void BindToVideoPlayerState()
    {
        // Initialize derived reactive properties
        this.WhenAnyValue(x => x.CurrentState)
            .Select(state => state == VideoPlayerDisplayState.Loading)
            .ToPropertyEx(this, x => x.IsLoading)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.CurrentState)
            .Select(state => state == VideoPlayerDisplayState.InvalidUrl)
            .ToPropertyEx(this, x => x.ShowInvalidUrlMessage)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.CurrentState)
            .Select(state => state == VideoPlayerDisplayState.Error)
            .ToPropertyEx(this, x => x.ShowErrorMessage)
            .DisposeWith(Disposables);

        // CanShowPlayer depends on player being Ready AND modal not being open
        this.WhenAnyValue(x => x.CurrentState, x => x.ModalOpen)
            .Select(tuple => tuple.Item1 == VideoPlayerDisplayState.Ready && !tuple.Item2)
            .ToPropertyEx(this, x => x.CanShowPlayer)
            .DisposeWith(Disposables);

        // Controls are enabled only when player is ready
        this.WhenAnyValue(x => x.CurrentState)
            .Select(state => state == VideoPlayerDisplayState.Ready)
            .ToPropertyEx(this, x => x.IsControlsEnabled)
            .DisposeWith(Disposables);
    }

    private void BindToYoutubePlayerController(YoutubePlayerController controller)
    {
        controller.WhenAnyValue(x => x.CurrentTime)
                  .Select(TimeSpan.FromSeconds)
                  .ObserveOn(RxApp.MainThreadScheduler)
                  .BindTo(this, vm => vm.CurrentTime)
                  .DisposeWith(Disposables);

        controller.WhenAnyValue(x => x.Duration)
                  .Select(TimeSpan.FromSeconds)
                  .ObserveOn(RxApp.MainThreadScheduler)
                  .BindTo(this, vm => vm.Duration)
                  .DisposeWith(Disposables);

        controller.WhenAnyValue(x => x.PlaybackRate)
                  .ObserveOn(RxApp.MainThreadScheduler)
                  .BindTo(this, vm => vm.PlaybackRate)
                  .DisposeWith(Disposables);

        controller.WhenAnyValue(x => x.PlayerState)
                  .ObserveOn(RxApp.MainThreadScheduler)
                  .BindTo(this, vm => vm.PlayerState)
                  .DisposeWith(Disposables);

        controller.WhenAnyValue(x => x.PlayerState)
                  .Select(state => state == "Playing")
                  .ObserveOn(RxApp.MainThreadScheduler)
                  .BindTo(this, vm => vm.IsPlaying)
                  .DisposeWith(Disposables);

        controller.WhenAnyValue(x => x.IsPlayerReady)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(isReady =>
            {
                if (isReady)
                {
                    CurrentState = VideoPlayerDisplayState.Ready;
                }
            })
            .DisposeWith(Disposables);
    }

    private void HandleYoutubeUrlChange(string? url)
    {
        // Only reset if the URL actually changed to a different video
        var newVideoId = string.IsNullOrWhiteSpace(url) ? string.Empty : GetYoutubeVideoId(url);

        if (newVideoId == ParsedVideoId && HasInitializedPlayer)
        {
            // Same video, keep the existing player
            return;
        }

        // Only stop and clear if we're actually changing videos
        if (YoutubePlayerController != null && newVideoId != ParsedVideoId)
        {
            YoutubePlayerController.StopVideo();
            YoutubePlayerController = null;
            HasInitializedPlayer = false;
        }

        InputUrl = url;
        ParsedVideoId = string.Empty;

        if (string.IsNullOrWhiteSpace(url))
        {
            CurrentState = VideoPlayerDisplayState.InvalidUrl;
            return;
        }

        var videoId = GetYoutubeVideoId(url);
        if (string.IsNullOrWhiteSpace(videoId))
        {
            CurrentState = VideoPlayerDisplayState.InvalidUrl;
        }
        else
        {
            ParsedVideoId = videoId;
            if (!HasInitializedPlayer)
            {
                CurrentState = VideoPlayerDisplayState.Loading;
            }
        }
    }

    private void InitializePlayerInstance(WebView webView, string videoId)
    {
        if (_isInitializing || HasInitializedPlayer) // Add the second condition
        {
            _loggingService.Debug($"VideoPlayerVM: InitializePlayerInstance skipped.");
            return;
        }

        _isInitializing = true;

        try
        {
            YoutubePlayerController?.StopVideo();
            YoutubePlayerController = new YoutubePlayerController(webView, videoId, _loggingService);
            HasInitializedPlayer = true;
        }
        catch (Exception ex)
        {
            _loggingService.Error($"VideoPlayerVM: Failed to create YoutubePlayerController. Exception: {ex.Message}", ex);
            YoutubePlayerController = null;
            CurrentState = VideoPlayerDisplayState.Error;
            HasInitializedPlayer = false;
        }
        finally
        {
            _isInitializing = false;
        }
    }

    private static string? GetYoutubeVideoId(string? url)
    {
        if (url == null)
            return null;

        const string pattern = @"(?:https?:\/\/)?(?:www\.)?(?:youtube\.com\/(?:[^\/\n\s]+\/\S+\/|(?:v|e(?:mbed)?)\/|\S*?[?&]v=)|youtu\.be\/)([a-zA-Z0-9_-]{11})";
        var regex = new Regex(pattern, RegexOptions.Compiled);
        var match = regex.Match(url);

        if (match.Success && match.Groups.Count > 1)
            return match.Groups[1].Value;

        return null;
    }

    private async Task SaveUrlAsync()
    {
        if (YoutubeVideoMedia != null && !string.IsNullOrWhiteSpace(InputUrl))
        {
            YoutubeVideoMedia.YouTubeUrl = InputUrl;
            if (Song != null)
            {
                await _songDataService.SaveSongAsync(Song, false);
            }
        }
    }

    private async Task RestartLoopAsync()
    {
        if (_loopingInProgress)
        {
            return;
        }
        else if (SelectedLoopSections.Count == 0)
        {
            _loggingService.Warning($"No active loop sections in {nameof(RestartLoopAsync)}.");
            return;
        }

        var seekTime = SelectedLoopSections.Min(x => x.StartTime)?.TotalSeconds;
        if (seekTime == null)
        {
            _loggingService.Warning($"null start time in {nameof(RestartLoopAsync)}.");
            return;
        }

        _loopingInProgress = true;

        YoutubePlayerController?.SeekTo(seekTime.Value);
        if (PlayLoopIntroTicks && NumLoopIntroTicks > 0)
        {
            YoutubePlayerController?.PauseVideo();
            await _audioPlaybackService.PlayMetronomeTicksAsync(NumLoopIntroTicks, 700);
            YoutubePlayerController?.PlayVideo();
        }

        _loopingInProgress = false;
    }

    public void IncreaseNumLoopIntroTicks(int amount = 1)
    {
        NumLoopIntroTicks = Math.Max(_minLoopIntroTicks, Math.Min(_maxLoopIntroTicks, NumLoopIntroTicks + amount));
    }

    public void DecreaseNumLoopIntroTicks(int amount = 1)
    {
        NumLoopIntroTicks = Math.Max(_minLoopIntroTicks, Math.Min(_maxLoopIntroTicks, NumLoopIntroTicks - amount));
    }

    public async Task AdjustActiveLoopStartTime(double delta)
    {
        await AdjustActiveLoopTime(delta,
            section => section.StartTime,
            (section, time) => section.StartTime = time,
            (section, clampedTime) => section.EndTime.HasValue
                ? Math.Min(clampedTime, section.EndTime.Value.TotalSeconds)
                : clampedTime);
    }

    public async Task AdjustActiveLoopEndTime(double delta)
    {
        await AdjustActiveLoopTime(delta,
            section => section.EndTime,
            (section, time) => section.EndTime = time,
            (section, clampedTime) => section.StartTime.HasValue
                ? Math.Max(clampedTime, section.StartTime.Value.TotalSeconds)
                : clampedTime);
    }

    private async Task AdjustActiveLoopTime(
        double delta,
        Func<LoopSection, TimeSpan?> timeGetter,
        Action<LoopSection, TimeSpan> timeSetter,
        Func<LoopSection, double, double> boundaryConstraint)
    {
        if (SelectedLoopSections.Count != 1)
            return;

        var loopSection = SelectedLoopSections[0];
        var currentTime = timeGetter(loopSection);

        if (!currentTime.HasValue)
            return;

        var newTimeSeconds = currentTime.Value.TotalSeconds + delta;
        var clampedTimeSeconds = Math.Max(0, Math.Min(newTimeSeconds, Duration.TotalSeconds));

        // Apply boundary constraint (e.g., start < end)
        clampedTimeSeconds = boundaryConstraint(loopSection, clampedTimeSeconds);

        if (clampedTimeSeconds != currentTime.Value.TotalSeconds)
        {
            timeSetter(loopSection, TimeSpan.FromSeconds(clampedTimeSeconds));
            UpdateLoopSectionTimings(SelectedLoopSections);
            await SaveLoopSectionsAsync();
        }
    }


    private async Task AddNewLoopSectionAsync()
    {
        if (YoutubePlayerController != null)
        {
            var currentTime = TimeSpan.FromSeconds(YoutubePlayerController.CurrentTime);
            var newSection = new LoopSection
            {
                Name = $"Section {LoopSections.Count + 1}",
                StartTime = currentTime,
                EndTime = currentTime.Add(TimeSpan.FromSeconds(5)) // Default 5 second duration
            };

            LoopSections.Add(newSection);
            SelectedLoopSections = [newSection];
            await SaveLoopSectionsAsync();
        }
    }

    private async Task SaveLoopSectionsAsync()
    {
        if (YoutubeVideoMedia != null && Song != null)
        {
            YoutubeVideoMedia.LoopSections = LoopSections;

            try
            {
                await _songDataService.SaveSongAsync(Song, false);
            }
            catch (Exception ex)
            {
                _loggingService.Error("Failed to save loop sections", ex);
            }
        }
    }

    private void EditLoopSectionName(LoopSection section)
    {
        var vm = new TextEditModalViewModel("Loop Section Name:", section.Name);
        vm.CancelCommand = ReactiveCommand.Create(_modalService.CloseModal);
        vm.ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(vm.Value) && vm.Value.Trim() != section.Name)
                {
                    section.Name = vm.Value.Trim();
                    await SaveLoopSectionsAsync();
                }
                _modalService.CloseModal();
            }
            catch (Exception ex)
            {
                _notificationService.ShowError($"Failed to rename loop section: {ex.Message}");
                _loggingService.Error("Failed to save loop section name", ex);
            }
        });

        _modalService.ShowModal(vm);
    }

    private void TryDeleteLoopSection(LoopSection section)
    {
        var confirmationVm = new ConfirmationModalViewModel
        {
            Prompt = $"Are you sure you want to delete the loop section \"{section.Name}\"?",
            CancelCommand = ReactiveCommand.Create(_modalService.CloseModal),
            ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
                {
                    try
                    {
                        LoopSections.Remove(section);
                        SelectedLoopSections.Remove(section);

                        await SaveLoopSectionsAsync();
                        _modalService.CloseModal();
                    }
                    catch (Exception ex)
                    {
                        _notificationService.ShowError($"Failed to delete: {ex.Message}");
                        _loggingService.Error("Failed to delete loop section", ex);
                    }
                })
        };

        _modalService.ShowModal(confirmationVm);
    }

    private void UpdateLoopSectionTimings(IEnumerable<LoopSection> selectedLoopSections)
    {
        if (selectedLoopSections != null && selectedLoopSections.Any())
        {
            LoopingStartTime = selectedLoopSections.Min(s => s.StartTime);
            LoopingEndTime = selectedLoopSections.Max(s => s.EndTime);
            LoopSectionTimesValid = LoopingStartTime != null && LoopingEndTime != null && LoopingStartTime < LoopingEndTime;
            SingleActiveLoopSection = selectedLoopSections.Count() == 1;
        }
        else
        {
            LoopingStartTime = null;
            LoopingEndTime = null;
            LoopSectionTimesValid = false;
            SingleActiveLoopSection = false;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (_isDisposed)
            return;

        if (disposing)
        {
            YoutubePlayerController?.StopVideo();
            YoutubePlayerController = null;

            // WebView cleanup
            try
            {
                if (WebView != null)
                {
                    WebView.LoadHtml(string.Empty);
                    _loggingService.Debug("WebView reference exists during ViewModel dispose.");
                }
            }
            catch (ObjectDisposedException ode)
            {
                _loggingService.Warning($"WebView was already disposed during cleanup: {ode.Message}");
            }
            catch (Exception ex)
            {
                _loggingService.Error($"Error clearing WebView content during Dispose: {ex.Message}", ex);
            }

            WebView = null; // release reference
        }

        _isDisposed = true;
        base.Dispose(disposing);
        _loggingService.Debug("YouTubeVideoPlayerViewModel disposed.");
    }
}
