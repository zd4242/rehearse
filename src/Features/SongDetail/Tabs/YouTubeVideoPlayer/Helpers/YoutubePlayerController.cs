using Avalonia.Threading;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Features.Shared;
using Rehearse.Services.Contracts;
using WebViewControl;

namespace Rehearse.Features.SongDetail.Tabs.YouTubeVideoPlayer.Helpers;

public class YoutubePlayerController : ReactiveObject, IDisposable
{
    private const string _bridgeName = "bridge";
    private const string _fakeOrigin = "https://youtube-player.local";

    private readonly ILoggingService _loggingService;
    private readonly string _videoId;
    private readonly WebView _webView;

    [Reactive] public double CurrentTime { get; set; }
    [Reactive] public double Duration { get; set; }
    [Reactive] public string? PlayerState { get; private set; }
    [Reactive] public bool IsPlayerReady { get; private set; }
    [Reactive] public double PlaybackRate { get; set; } = 1.0;
    [Reactive] public double Volume { get; set; } = PlaybackDefaults.Volume;

    public YoutubePlayerController(WebView webView, string videoId, ILoggingService loggingService)
    {
        _videoId = videoId;
        _loggingService = loggingService;
        _webView = webView;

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
            var htmlContent = $@"
                <!DOCTYPE html>
                <html>
                <head>
                    <style>
                        body {{ 
                            margin: 0; 
                            overflow: hidden; 
                            background-color: black;
                        }}
                        #player {{ 
                            width: 100%; 
                            height: 100vh; 
                        }}
                    </style>
                </head>
                <body>
                    <div id='player'></div>

                    <script>
                        // Wait for bridge to be available
                        function waitForBridge(callback) {{
                            if (typeof {_bridgeName} !== 'undefined') {{
                                callback();
                            }} else {{
                                setTimeout(function() {{
                                    waitForBridge(callback);
                                }}, 100);
                            }}
                        }}

                        // Initialize YouTube player only after bridge is available
                        waitForBridge(function() {{
                            var tag = document.createElement('script');
                            tag.src = 'https://www.youtube.com/iframe_api';
                            var firstScriptTag = document.getElementsByTagName('script')[0];
                            firstScriptTag.parentNode.insertBefore(tag, firstScriptTag);
                        }});

                        var player;
                        function onYouTubeIframeAPIReady() {{
                            player = new YT.Player('player', {{
                                height: '100%',
                                width: '100%',
                                videoId: '{_videoId}',
                                events: {{
                                    'onReady': onPlayerReady,
                                    'onStateChange': onPlayerStateChange,
                                    'onApiChange': onPlayerApiChange
                                }},
                                // Playback is started from onPlayerReady rather than through autoplay,
                                // since starting before the volume is applied would briefly play at full volume.
                                playerVars: {{
                                    'controls': 0,
                                    'enablejsapi': 1,
                                    'rel': 0,
                                    'modestbranding': 1,
                                    'origin': '{_fakeOrigin}',
                                    'disablekb': 1
                                }}
                            }});
                        }}

                        function onPlayerReady(event) {{
                            {_bridgeName}.{nameof(JavascriptBridge.notifyPlayerReady)}();

                            event.target.setVolume({PlaybackDefaults.Volume});
                            event.target.playVideo();
                            updatePlayerInfo();

                            // Start polling only after the player is ready and volume is set,
                            // so the interval never reports the player's default volume of 100.
                            setInterval(updatePlayerInfo, 250);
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

                            {_bridgeName}.{nameof(JavascriptBridge.notifyState)}(event.data);
                            updatePlayerInfo();
                        }}

                        function updatePlayerInfo() {{
                            if (typeof {_bridgeName} === 'undefined')
                                return;

                            if (player && typeof player.getCurrentTime === 'function') {{
                                let currentTime = player.getCurrentTime();
                                let duration = player.getDuration();
                                let rate = player.getPlaybackRate();
                                let volume = player.getVolume();

                                {_bridgeName}.{nameof(JavascriptBridge.notifyTime)}(currentTime, duration);
                                {_bridgeName}.{nameof(JavascriptBridge.notifyPlaybackRate)}(rate);
                                {_bridgeName}.{nameof(JavascriptBridge.notifyVolume)}(volume);
                            }}
                        }}

                        // --- Player Control Functions ---
                        window.playVideo = function() {{
                            if (player) 
                                player.playVideo();
                        }};

                        window.pauseVideo = function() {{
                            if (player)
                                player.pauseVideo();
                        }};

                        window.stopVideo = function() {{
                            if (player)
                                player.stopVideo();
                        }};

                        window.seekTo = function(seconds) {{
                            if (player)
                                player.seekTo(seconds, true);
                        }};

                        window.setVolume = function(volume) {{
                            if (player)
                                player.setVolume(volume);
                        }};

                        window.setPlaybackRate = function(rate) {{
                            if (player) {{
                                player.setPlaybackRate(rate);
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

    public void PlayVideo()  => ExecutePlayerCommand("playVideo");
    public void PauseVideo() => ExecutePlayerCommand("pauseVideo");
    public void StopVideo()  => ExecutePlayerCommand("stopVideo");

    public void SeekTo(double seconds) => ExecutePlayerCommand("seekTo", $"{seconds}");

    public void SetPlaybackRate(double rate)
    {
        rate = Math.Clamp(rate, PlaybackDefaults.MinPlaybackRate, PlaybackDefaults.MaxPlaybackRate);

        ExecutePlayerCommand("setPlaybackRate", $"{rate}");
    }

    public void SetVolume(double volume)
    {
        var clamped = Math.Clamp(volume, 0, 100);
        Volume = clamped;
        ExecutePlayerCommand("setVolume", $"{clamped}");
    }

    private void ExecutePlayerCommand(string functionName, string argsString = "")
    {
        try
        {
            _webView.ExecuteScript($"window.{functionName}({argsString});");
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Error executing {functionName} command: {ex}");
        }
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
