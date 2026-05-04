using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Services.Contracts;
using WebViewControl;

namespace Rehearse.Features.SongDetail.Tabs.YouTubeVideoPlayer.Helpers;

public class YoutubePlayerController : ReactiveObject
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
    [Reactive] public double Volume { get; set; } = YouTubeVideoPlayerViewModel._defaultVolume;

    public YoutubePlayerController(WebView webView, string videoId, ILoggingService loggingService)
    {
        _videoId = videoId; //_videoId = "QEJpZjg8GuA";
        _loggingService = loggingService;
        _webView = webView;

        // Register a bridge object between C# and .js
        _webView.RegisterJavascriptObject(_bridgeName, new JavascriptBridge(this, loggingService));

        // Subscribe to the resource loading event
        _webView.BeforeResourceLoad += OnBeforeResourceLoad;

        // Load the content from our fake origin
        _webView.LoadUrl(_fakeOrigin);

        // Wait a bit for the bridge to be ready before loading content
        // Task.Delay(200).ContinueWith(_ => LoadContent(), TaskScheduler.FromCurrentSynchronizationContext());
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
                                    'onStateChange': onPlayerStateChange
                                }},
                                playerVars: {{
                                    'autoplay': 1,
                                    'mute': 1,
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

                            event.target.unMute();
                            event.target.setVolume({YouTubeVideoPlayerViewModel._defaultVolume});
                            event.target.playVideo();
                            updatePlayerInfo();

                            // Start polling only after the player is ready and volume is set,
                            // so the interval never reports the player's default volume of 100.
                            setInterval(updatePlayerInfo, 250);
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
                            //  {_bridgeName}.{nameof(JavascriptBridge.log)}('playVideo called in .js', {(int)LogLevel.Debug});
                            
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
    public void SkipForwards(double seconds) => SeekTo(CurrentTime + seconds);
    public void SkipBackwards(double seconds) => SeekTo(CurrentTime - seconds);

    public void SetPlaybackRate(double rate)
    {
        rate = Math.Clamp(rate, 0.1, 2.0);

        ExecutePlayerCommand("setPlaybackRate", $"{rate}");
    }

    public void IncreasePlaybackRate(double increment = 0.1) => SetPlaybackRate(PlaybackRate + increment);
    public void DecreasePlaybackRate(double decrement = 0.1) => SetPlaybackRate(PlaybackRate - decrement);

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

    public void CloseDeveloperTools() 
        => _webView.CloseDeveloperTools();
}
