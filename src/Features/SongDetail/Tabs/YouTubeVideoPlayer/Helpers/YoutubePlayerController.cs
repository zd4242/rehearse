using System.Globalization;
using Avalonia.Threading;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Features.Shared;
using Rehearse.Services.Contracts;
using WebViewControl;

namespace Rehearse.Features.SongDetail.Tabs.YouTubeVideoPlayer.Helpers;

public sealed record InitialYouTubePlayerOptions(
    double StartSeconds,
    double PlaybackRate,
    double Volume,
    bool Autoplay);

public class YoutubePlayerController : ReactiveObject, IDisposable
{
    private const string _bridgeName = "bridge";
    private const string _fakeOrigin = "https://youtube-player.local";

    private readonly ILoggingService _loggingService;
    private readonly string _videoId;
    private readonly WebView _webView;
    private readonly InitialYouTubePlayerOptions _initialOptions;

    [Reactive] public double CurrentTime { get; set; }
    [Reactive] public double Duration { get; set; }
    [Reactive] public string? PlayerState { get; private set; }
    [Reactive] public bool IsHostReady { get; private set; }
    [Reactive] public bool IsPlayerReady { get; private set; }
    [Reactive] public double PlaybackRate { get; set; } = 1.0;
    [Reactive] public double Volume { get; set; } = PlaybackDefaults.Volume;

    public YoutubePlayerController(
        WebView webView,
        string videoId,
        ILoggingService loggingService,
        InitialYouTubePlayerOptions? initialOptions = null)
    {
        _videoId = videoId;
        _loggingService = loggingService;
        _webView = webView;
        _initialOptions = initialOptions ?? new InitialYouTubePlayerOptions(0, 1.0, PlaybackDefaults.Volume, Autoplay: false);

        CurrentTime = _initialOptions.StartSeconds;
        PlaybackRate = _initialOptions.PlaybackRate;
        Volume = _initialOptions.Volume;

        // Bridge calls arrive on a browser thread. Every bridge method is a fire-and-forget
        // notification, so each is posted to the UI thread before it touches any state.
        var registered = _webView.RegisterJavascriptObject(
            _bridgeName,
            new JavascriptBridge(this, loggingService),
            interceptCall: call =>
            {
                Dispatcher.UIThread.Post(() => call());
                return null!;
            });

        if (!registered)
            _loggingService.Warning($"A JavaScript bridge named '{_bridgeName}' was already registered on this WebView");

        _webView.BeforeResourceLoad += OnBeforeResourceLoad;

        // Load the content from our fake origin
        _webView.LoadUrl(_fakeOrigin);
    }

    /// <summary>
    /// Detaches from the WebView so a later controller on the same WebView can register its own
    /// bridge and serve its own page.
    /// </summary>
    public void Dispose()
    {
        _webView.BeforeResourceLoad -= OnBeforeResourceLoad;
        _webView.UnregisterJavascriptObject(_bridgeName);
    }

    private void OnBeforeResourceLoad(ResourceHandler resourceHandler)
    {
        // Check if the request is for our fake origin
        if (resourceHandler.Url.StartsWith(_fakeOrigin))
        {
            var initialStartSeconds = Math.Max(0, _initialOptions.StartSeconds);
            var initialStartStr = initialStartSeconds.ToString(CultureInfo.InvariantCulture);
            var initialRateStr = Math.Clamp(_initialOptions.PlaybackRate, PlaybackDefaults.MinPlaybackRate, PlaybackDefaults.NominalMaxPlaybackRate)
                .ToString(CultureInfo.InvariantCulture);
            var initialVolumeStr = Math.Clamp(_initialOptions.Volume, 0, 100)
                .ToString(CultureInfo.InvariantCulture);
            var autoplayStr = _initialOptions.Autoplay ? "true" : "false";
            var debugLogLevel = (int)LogLevel.Debug;

            var htmlContent = $@"
                <!DOCTYPE html>
                <html>
                <head>
                    <style>
                        html, body {{
                            margin: 0;
                            padding: 0;
                            width: 100%;
                            height: 100%;
                            overflow: hidden;
                            background-color: #1D1A18;
                            font-family: 'Inter', 'Segoe UI', system-ui, -apple-system, sans-serif;
                        }}
                        #player {{
                            width: 100%;
                            height: 100vh;
                            display: block;
                        }}
                        #loading-cover {{
                            position: fixed;
                            inset: 0;
                            z-index: 10;
                            display: flex;
                            align-items: center;
                            justify-content: center;
                            background: radial-gradient(circle at 50% 48%, rgba(196, 132, 58, 0.05) 0%, rgba(29, 26, 24, 0) 55%), #1D1A18;
                            opacity: 1;
                            transition: opacity 220ms cubic-bezier(0.22, 1, 0.36, 1);
                            user-select: none;
                        }}
                        #loading-cover.revealed {{
                            opacity: 0;
                            pointer-events: none;
                        }}
                        .loader {{
                            display: flex;
                            flex-direction: column;
                            align-items: center;
                            gap: 12px;
                            opacity: 0;
                            animation: loaderFadeIn 220ms ease-out 180ms forwards;
                        }}
                        #loading-cover.revealed .loader {{
                            opacity: 0;
                            transform: scale(0.95);
                            transition: opacity 150ms ease-out, transform 150ms ease-out;
                        }}
                        .spinner {{
                            width: 30px;
                            height: 30px;
                            animation: spinnerRotate 1.05s linear infinite;
                        }}
                        .spinner-track {{
                            fill: none;
                            stroke: rgba(255, 255, 255, 0.08);
                            stroke-width: 2.25;
                        }}
                        .spinner-arc {{
                            fill: none;
                            stroke: #C4843A;
                            stroke-width: 2.25;
                            stroke-linecap: round;
                            stroke-dasharray: 45 76;
                        }}
                        .loader-label {{
                            font-size: 12.5px;
                            font-weight: 500;
                            letter-spacing: 0.02em;
                            color: #8E8883;
                        }}
                        @keyframes loaderFadeIn {{
                            from {{
                                opacity: 0;
                                transform: translateY(3px);
                            }}
                            to {{
                                opacity: 1;
                                transform: translateY(0);
                            }}
                        }}
                        @keyframes spinnerRotate {{
                            to {{
                                transform: rotate(360deg);
                            }}
                        }}
                    </style>
                </head>
                <body>
                    <div id='player'></div>
                    <div id='loading-cover'>
                        <div class='loader'>
                            <svg class='spinner' viewBox='0 0 30 30' aria-hidden='true'>
                                <circle class='spinner-track' cx='15' cy='15' r='12'></circle>
                                <circle class='spinner-arc' cx='15' cy='15' r='12'></circle>
                            </svg>
                            <span class='loader-label'>Loading video</span>
                        </div>
                    </div>

                    <script>
                        const initialStartSeconds = {initialStartStr};
                        let primeTargetSeconds = initialStartSeconds;
                        let pendingPlaybackRate = {initialRateStr};
                        let pendingVolume = {initialVolumeStr};
                        const shouldAutoplay = {autoplayStr};

                        // Startup phase: 'loading' -> 'waiting-viewport' | 'priming-play' -> 'priming-pause'
                        // -> 'priming-settle' -> 'ready' (or 'autoplay-starting' -> 'ready').
                        let startupPhase = 'loading';
                        let hasAppliedPlaybackSettingsOnPlay = false;
                        let hasRetriedPrimeFromZero = false;
                        let settingsSettleUntilMs = 0;
                        let seekSettleUntilMs = 0;
                        let primeTimeoutId = null;
                        let primeDelayId = null;
                        const loadStartMs = performance.now();
                        let primeStartMs = 0;

                        function isPriming() {{
                            return startupPhase === 'priming-play'
                                || startupPhase === 'priming-pause'
                                || startupPhase === 'priming-settle';
                        }}

                        function isHoldingStartupState() {{
                            return isPriming() || startupPhase === 'waiting-viewport';
                        }}

                        function hasVisibleViewport() {{
                            return window.innerWidth > 0 && window.innerHeight > 0 && !document.hidden;
                        }}

                        function logDebug(msg) {{
                            if (typeof {_bridgeName} !== 'undefined') {{
                                {_bridgeName}.{nameof(JavascriptBridge.log)}(msg, {debugLogLevel});
                            }}
                        }}

                        function clearPrimeTimers() {{
                            if (primeTimeoutId !== null) {{
                                clearTimeout(primeTimeoutId);
                                primeTimeoutId = null;
                            }}
                            if (primeDelayId !== null) {{
                                clearTimeout(primeDelayId);
                                primeDelayId = null;
                            }}
                        }}

                        function applyPendingPlaybackSettings() {{
                            if (!player)
                                return;

                            player.unMute();
                            player.setVolume(pendingVolume);
                            player.setPlaybackRate(pendingPlaybackRate);
                            settingsSettleUntilMs = performance.now() + 800;
                        }}

                        function revealPlayer() {{
                            const cover = document.getElementById('loading-cover');
                            if (!cover || cover.classList.contains('revealed'))
                                return;

                            cover.classList.add('revealed');
                            cover.addEventListener('transitionend', function() {{
                                cover.style.display = 'none';
                            }}, {{ once: true }});
                            setTimeout(function() {{
                                cover.style.display = 'none';
                            }}, 320);
                        }}

                        // Muted play-then-pause forces YouTube's embed to dismiss its static thumbnail
                        // overlay and decode the actual frame at primeTargetSeconds without audible blip.
                        function beginPrime() {{
                            if (!player || startupPhase === 'ready' || isPriming())
                                return;

                            startupPhase = 'priming-play';
                            primeStartMs = performance.now();
                            clearPrimeTimers();

                            player.mute();
                            player.setVolume(0);

                            if (primeTargetSeconds > 0) {{
                                player.seekTo(primeTargetSeconds, true);
                            }}
                            player.playVideo();

                            primeTimeoutId = setTimeout(function() {{
                                if (isPriming()) {{
                                    logDebug('YouTube prime timed out after ' + Math.round(performance.now() - primeStartMs) + 'ms (total ' + Math.round(performance.now() - loadStartMs) + 'ms)');
                                    finishPrime(false);
                                }}
                            }}, 4500);
                        }}

                        function finishPrime(didPause) {{
                            clearPrimeTimers();
                            startupPhase = 'ready';

                            if (player) {{
                                if (!didPause) {{
                                    player.pauseVideo();
                                }}
                                applyPendingPlaybackSettings();
                            }}

                            revealPlayer();

                            if (typeof {_bridgeName} !== 'undefined') {{
                                if (didPause) {{
                                    {_bridgeName}.{nameof(JavascriptBridge.notifyState)}(2);
                                }} else if (player && typeof player.getPlayerState === 'function') {{
                                    {_bridgeName}.{nameof(JavascriptBridge.notifyState)}(player.getPlayerState());
                                }}
                                updatePlayerInfo();
                            }}
                        }}

                        function waitForBridge(callback) {{
                            if (typeof {_bridgeName} !== 'undefined') {{
                                callback();
                            }} else {{
                                setTimeout(function() {{
                                    waitForBridge(callback);
                                }}, 25);
                            }}
                        }}

                        waitForBridge(function() {{
                            logDebug('YouTube host ready at +' + Math.round(performance.now() - loadStartMs) + 'ms');
                            {_bridgeName}.{nameof(JavascriptBridge.notifyHostReady)}();

                            var tag = document.createElement('script');
                            tag.src = 'https://www.youtube.com/iframe_api';
                            var firstScriptTag = document.getElementsByTagName('script')[0];
                            firstScriptTag.parentNode.insertBefore(tag, firstScriptTag);
                        }});

                        var player;
                        function onYouTubeIframeAPIReady() {{
                            const playerVars = {{
                                'controls': 0,
                                'enablejsapi': 1,
                                'rel': 0,
                                'modestbranding': 1,
                                'origin': '{_fakeOrigin}',
                                'disablekb': 1
                            }};
                            if (initialStartSeconds >= 1) {{
                                playerVars.start = Math.floor(initialStartSeconds);
                            }}

                            player = new YT.Player('player', {{
                                height: '100%',
                                width: '100%',
                                videoId: '{_videoId}',
                                events: {{
                                    'onReady': onPlayerReady,
                                    'onStateChange': onPlayerStateChange,
                                    'onApiChange': onPlayerApiChange,
                                    'onError': onPlayerError
                                }},
                                // Playback is controlled from onPlayerReady rather than playerVars.autoplay
                                // so volume, playback rate, and saved position are applied before audio starts.
                                playerVars: playerVars
                            }});
                        }}

                        function onPlayerReady(event) {{
                            logDebug('YouTube onPlayerReady at +' + Math.round(performance.now() - loadStartMs) + 'ms (viewport=' + window.innerWidth + 'x' + window.innerHeight + ', autoplay=' + shouldAutoplay + ', start=' + primeTargetSeconds + 's)');

                            if (shouldAutoplay) {{
                                startupPhase = 'autoplay-starting';
                                applyPendingPlaybackSettings();
                                if (primeTargetSeconds > 0) {{
                                    event.target.seekTo(primeTargetSeconds, true);
                                }}
                                event.target.playVideo();

                                primeTimeoutId = setTimeout(function() {{
                                    if (startupPhase === 'autoplay-starting') {{
                                        startupPhase = 'ready';
                                        revealPlayer();
                                    }}
                                }}, 2500);
                            }} else if (hasVisibleViewport()) {{
                                beginPrime();
                            }} else {{
                                // Background tab: defer priming until the tab has a visible viewport so
                                // hidden tabs don't fetch streams or time out before being opened.
                                startupPhase = 'waiting-viewport';
                                event.target.mute();
                            }}

                            {_bridgeName}.{nameof(JavascriptBridge.notifyPlayerReady)}();
                            updatePlayerInfo();

                            // Start polling only after the player is ready so the interval
                            // never reports YouTube's default volume of 100.
                            setInterval(updatePlayerInfo, 250);
                        }}

                        function onPlayerError(event) {{
                            logDebug('YouTube onPlayerError code=' + event.data + ' at +' + Math.round(performance.now() - loadStartMs) + 'ms');
                            clearPrimeTimers();
                            startupPhase = 'ready';
                            revealPlayer();
                        }}

                        // YouTube can enable captions on its own (e.g. auto-generated '[Music]' tracks) and the
                        // embed has no parameter to prevent it. Selecting an empty track is the API equivalent of
                        // choosing 'Off' in the CC menu; onApiChange fires once the captions module has loaded.
                        function onPlayerApiChange() {{
                            if (player.getOptions().indexOf('captions') === -1)
                                return;

                            player.setOption('captions', 'track', {{}});
                        }}

                        function onPlayerStateChange(event) {{
                            if (typeof {_bridgeName} === 'undefined')
                                return;

                            if (startupPhase === 'priming-play') {{
                                if (event.data === 1) {{
                                    const now = performance.now();
                                    logDebug('YouTube prime PLAYING at +' + Math.round(now - primeStartMs) + 'ms (total ' + Math.round(now - loadStartMs) + 'ms)');
                                    startupPhase = 'priming-pause';
                                    primeDelayId = setTimeout(function() {{
                                        primeDelayId = null;
                                        if (startupPhase === 'priming-pause' && player) {{
                                            player.pauseVideo();
                                        }}
                                    }}, 50);
                                }} else if (event.data === 0 && !hasRetriedPrimeFromZero && primeTargetSeconds > 0) {{
                                    hasRetriedPrimeFromZero = true;
                                    primeTargetSeconds = 0;
                                    player.seekTo(0, true);
                                    player.playVideo();
                                }}
                                return;
                            }}

                            if (startupPhase === 'priming-pause') {{
                                if (event.data === 2) {{
                                    const now = performance.now();
                                    const actualTime = typeof player.getCurrentTime === 'function'
                                        ? player.getCurrentTime()
                                        : primeTargetSeconds;
                                    const driftThreshold = primeTargetSeconds === 0 ? 0.05 : 0.15;
                                    const needsCorrectiveSeek = Math.abs(actualTime - primeTargetSeconds) > driftThreshold;

                                    logDebug('YouTube prime PAUSED at +' + Math.round(now - primeStartMs) + 'ms (total ' + Math.round(now - loadStartMs) + 'ms, time=' + actualTime.toFixed(2) + 's, target=' + primeTargetSeconds.toFixed(2) + 's, correctiveSeek=' + needsCorrectiveSeek + ')');

                                    if (needsCorrectiveSeek) {{
                                        startupPhase = 'priming-settle';
                                        player.seekTo(primeTargetSeconds, true);
                                        seekSettleUntilMs = performance.now() + 600;
                                        primeDelayId = setTimeout(function() {{
                                            primeDelayId = null;
                                            if (startupPhase === 'priming-settle') {{
                                                finishPrime(true);
                                            }}
                                        }}, 60);
                                    }} else {{
                                        finishPrime(true);
                                    }}
                                }} else if (event.data === 1) {{
                                    player.pauseVideo();
                                }}
                                return;
                            }}

                            if (startupPhase === 'priming-settle') {{
                                if (event.data === 1) {{
                                    player.pauseVideo();
                                }}
                                return;
                            }}

                            if (startupPhase === 'autoplay-starting') {{
                                if (event.data === 1 || event.data === 2 || event.data === 0) {{
                                    logDebug('YouTube autoplay state=' + event.data + ' at total ' + Math.round(performance.now() - loadStartMs) + 'ms');
                                    clearPrimeTimers();
                                    startupPhase = 'ready';
                                    revealPlayer();
                                }}
                            }}

                            if (event.data === 1) {{
                                seekSettleUntilMs = 0;
                                if (!hasAppliedPlaybackSettingsOnPlay) {{
                                    hasAppliedPlaybackSettingsOnPlay = true;
                                    applyPendingPlaybackSettings();
                                }}
                            }}

                            {_bridgeName}.{nameof(JavascriptBridge.notifyState)}(event.data);
                            updatePlayerInfo();
                        }}

                        function updatePlayerInfo() {{
                            if (typeof {_bridgeName} === 'undefined')
                                return;

                            if (player && typeof player.getCurrentTime === 'function') {{
                                const now = performance.now();
                                let currentTime = player.getCurrentTime();
                                if (isHoldingStartupState() || now < seekSettleUntilMs) {{
                                    currentTime = primeTargetSeconds;
                                }}

                                let duration = player.getDuration();
                                const usePendingSettings = isHoldingStartupState() || now < settingsSettleUntilMs;
                                let rate = usePendingSettings ? pendingPlaybackRate : player.getPlaybackRate();
                                let volume = usePendingSettings ? pendingVolume : player.getVolume();

                                {_bridgeName}.{nameof(JavascriptBridge.notifyTime)}(currentTime, duration);
                                {_bridgeName}.{nameof(JavascriptBridge.notifyPlaybackRate)}(rate);
                                {_bridgeName}.{nameof(JavascriptBridge.notifyVolume)}(volume);
                            }}
                        }}

                        // --- Player Control Functions ---
                        window.notifyViewportVisible = function() {{
                            if (startupPhase === 'waiting-viewport' && hasVisibleViewport()) {{
                                beginPrime();
                            }}
                        }};

                        window.addEventListener('resize', window.notifyViewportVisible);
                        document.addEventListener('visibilitychange', window.notifyViewportVisible);

                        window.playVideo = function() {{
                            if (!player)
                                return;

                            if (isHoldingStartupState()) {{
                                const wasWaitingViewport = startupPhase === 'waiting-viewport';
                                clearPrimeTimers();
                                startupPhase = 'ready';
                                seekSettleUntilMs = 0;
                                hasAppliedPlaybackSettingsOnPlay = true;
                                applyPendingPlaybackSettings();
                                revealPlayer();

                                if (wasWaitingViewport && primeTargetSeconds > 0) {{
                                    player.seekTo(primeTargetSeconds, true);
                                }}
                            }}

                            player.playVideo();
                        }};

                        window.pauseVideo = function() {{
                            if (!player || isHoldingStartupState())
                                return;

                            player.pauseVideo();
                        }};

                        window.stopVideo = function() {{
                            clearPrimeTimers();
                            if (player)
                                player.stopVideo();
                        }};

                        window.seekTo = function(seconds) {{
                            if (!player)
                                return;

                            if (isHoldingStartupState()) {{
                                primeTargetSeconds = seconds;
                                if (isPriming()) {{
                                    player.seekTo(seconds, true);
                                }}
                                return;
                            }}

                            seekSettleUntilMs = 0;
                            player.seekTo(seconds, true);
                        }};

                        window.seekPausedTo = function(seconds) {{
                            if (!player)
                                return;

                            if (isHoldingStartupState()) {{
                                primeTargetSeconds = seconds;
                                if (isPriming()) {{
                                    player.seekTo(seconds, true);
                                }}
                                return;
                            }}

                            seekSettleUntilMs = 0;
                            const state = typeof player.getPlayerState === 'function' ? player.getPlayerState() : -1;
                            if (state === 1 || state === 2) {{
                                player.seekTo(seconds, true);
                            }} else {{
                                player.cueVideoById({{
                                    videoId: '{_videoId}',
                                    startSeconds: seconds
                                }});
                            }}
                        }};

                        window.setVolume = function(volume) {{
                            pendingVolume = volume;
                            if (player && !isHoldingStartupState()) {{
                                player.setVolume(volume);
                                settingsSettleUntilMs = performance.now() + 600;
                            }}
                        }};

                        window.setPlaybackRate = function(rate) {{
                            pendingPlaybackRate = rate;
                            if (player) {{
                                if (!isHoldingStartupState()) {{
                                    player.setPlaybackRate(rate);
                                    settingsSettleUntilMs = performance.now() + 600;
                                }}
                                {_bridgeName}.{nameof(JavascriptBridge.notifyPlaybackRate)}(rate);
                            }}
                        }};

                        window.getPlaybackRate = function() {{
                            if (player)
                                return player.getPlaybackRate();
                            return 1.0;
                        }};

                        window.onerror = function(msg, url, line) {{
                            if (typeof {_bridgeName} !== 'undefined') {{
                                {_bridgeName}.{nameof(JavascriptBridge.notifyError)}(msg + ' at line ' + line);
                            }}

                            return false;
                        }};
                    </script>
                </body>
                </html>";

            // Serve the HTML content for the fake URL request
            resourceHandler.RespondWithText(htmlContent);
        }
    }

    public void PlayVideo() => ExecutePlayerCommand("playVideo");
    public void PauseVideo() => ExecutePlayerCommand("pauseVideo");
    public void StopVideo() => ExecutePlayerCommand("stopVideo");

    public void SeekTo(double seconds) =>
        ExecutePlayerCommand("seekTo", Math.Max(0, seconds).ToString(CultureInfo.InvariantCulture));

    public void SeekPausedTo(double seconds) =>
        ExecutePlayerCommand("seekPausedTo", Math.Max(0, seconds).ToString(CultureInfo.InvariantCulture));

    public void NotifyViewportVisible() => ExecutePlayerCommand("notifyViewportVisible");

    public void SetPlaybackRate(double rate)
    {
        rate = Math.Clamp(rate, PlaybackDefaults.MinPlaybackRate, PlaybackDefaults.NominalMaxPlaybackRate);
        PlaybackRate = rate;
        ExecutePlayerCommand("setPlaybackRate", rate.ToString(CultureInfo.InvariantCulture));
    }

    public void SetVolume(double volume)
    {
        var clamped = Math.Clamp(volume, 0, 100);
        Volume = clamped;
        ExecutePlayerCommand("setVolume", clamped.ToString(CultureInfo.InvariantCulture));
    }

    private void ExecutePlayerCommand(string functionName, string argsString = "")
    {
        try
        {
            _webView.ExecuteScript($"if (typeof window.{functionName} === 'function') window.{functionName}({argsString});");
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Error executing {functionName} command: {ex}");
        }
    }

    public void HandleHostReady()
    {
        IsHostReady = true;
    }

    public void HandlePlayerReady()
    {
        IsPlayerReady = true;
    }

    public void HandleStateChange(int state)
    {
        PlayerState = state switch
        {
            -1 => "Unstarted", // YT.PlayerState.UNSTARTED
            0 => "Ended",      // YT.PlayerState.ENDED
            1 => "Playing",    // YT.PlayerState.PLAYING
            2 => "Paused",     // YT.PlayerState.PAUSED
            3 => "Buffering",  // YT.PlayerState.BUFFERING
            5 => "Video Cued", // YT.PlayerState.CUED
            _ => "Unknown"
        };
    }

    public void ShowDeveloperTools()
        => _webView.ShowDeveloperTools();
}
