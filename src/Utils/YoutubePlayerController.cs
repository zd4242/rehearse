using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using SongLibrary.Services.Contracts;
using WebViewControl;

namespace SongLibrary.Utils;

public class YoutubePlayerController : ReactiveObject
{
    private const string BRIDGE_NAME = "bridge";

    private readonly ILoggingService _loggingService;
    private string _videoId;
    private WebView _webView;

    [Reactive] public string? Address { get; set; }
    [Reactive] public double CurrentTime { get; set; }
    [Reactive] public double Duration { get; set; }
    [Reactive] public string? PlayerState { get; set; }
    [Reactive] public bool IsPlayerReady { get; set; }
    [Reactive] public double PlaybackRate { get; set; } = 1.0;

    public YoutubePlayerController(WebView webView, string videoId, ILoggingService loggingService)
    {
        _videoId = videoId; //_videoId = "QEJpZjg8GuA";
        _loggingService = loggingService;
        _webView = webView;

        // Register a bridge object between C# and .js
        _webView.RegisterJavascriptObject(BRIDGE_NAME, new JavascriptBridge(this));

        // Wait a bit for the bridge to be ready before loading content
        Task.Delay(200).ContinueWith(_ => LoadContent(), TaskScheduler.FromCurrentSynchronizationContext());
    }

    public void LoadContent()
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
                            if (typeof {BRIDGE_NAME} !== 'undefined') {{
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
                                    'controls': 1,
                                    'enablejsapi': 1,
                                    'rel': 0,
                                    'modestbranding': 1,
                                    'origin': window.location.origin
                                }}
                            }});
                        }}

                        function onPlayerReady(event) {{
                            {BRIDGE_NAME}.{nameof(JavascriptBridge.notifyPlayerReady)}();

                            {BRIDGE_NAME}.{nameof(JavascriptBridge.log)}('on player ready');

                            event.target.setVolume(0); 
                            event.target.playVideo();                          
                            updatePlayerInfo();                         
                        }}

                        function onPlayerStateChange(event) {{
                            if (typeof {BRIDGE_NAME} === 'undefined')
                                return;

                            {BRIDGE_NAME}.{nameof(JavascriptBridge.notifyState)}(event.data);
                            updatePlayerInfo();
                        }}

                        function updatePlayerInfo() {{
                            if (typeof {BRIDGE_NAME} === 'undefined')
                                return;

                            if (player) {{
                                let currentTime = player.getCurrentTime();
                                let duration = player.getDuration();
                                let rate = player.getPlaybackRate();
                            
                                {BRIDGE_NAME}.{nameof(JavascriptBridge.notifyTime)}(currentTime, duration);
                                {BRIDGE_NAME}.{nameof(JavascriptBridge.notifyPlaybackRate)}(rate);
                            }}
                        }}

                        // --- Update every second ---
                        setInterval(function() {{
                            if (typeof {BRIDGE_NAME} !== 'undefined') {{
                                updatePlayerInfo();
                            }}
                        }}, 1000);

                        // --- Player Control Functions ---
                        window.playVideo = function() {{
                            {BRIDGE_NAME}.{nameof(JavascriptBridge.log)}('asdf');
                            if (player) player.playVideo();
                        }};

                        window.pauseVideo = function() {{
                            {BRIDGE_NAME}.{nameof(JavascriptBridge.log)}('qwer');
                            if (player) player.pauseVideo();
                        }};

                        window.stopVideo = function() {{
                            {BRIDGE_NAME}.{nameof(JavascriptBridge.log)}('123');
                            if (player) player.stopVideo();
                        }};

                        window.seekTo = function(seconds) {{
                            {BRIDGE_NAME}.{nameof(JavascriptBridge.log)}('4356');
                            if (player) player.seekTo(seconds, true);
                        }};

                        window.setVolume = function(volume) {{
                            if (player) player.setVolume(volume);
                        }};

                        window.setPlaybackRate = function(rate) {{
                            if (player) {{
                                player.setPlaybackRate(rate);
                                {BRIDGE_NAME}.{nameof(JavascriptBridge.notifyPlaybackRate)}(rate);
                            }}
                        }};

                        window.getPlaybackRate = function() {{
                            if (player) 
                                return player.getPlaybackRate();
                           return 1.0;
                        }};

                        window.onerror = function(msg, url, line) {{
                            if (typeof {BRIDGE_NAME} !== 'undefined') {{
                                {BRIDGE_NAME}.{nameof(JavascriptBridge.notifyError)}(msg + ' at line ' + line);
                            }}
                            
                            return false;
                        }};
                    </script>
                </body>
                </html>";

        try
        {
            // _webView.ShowDeveloperTools();
            _webView.LoadHtml(htmlContent);
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Error loading content: {ex}");
        }
    }

    public void PlayVideo() => ExecutePlayerCommand("playVideo");
    public void PauseVideo() => ExecutePlayerCommand("pauseVideo");
    public void StopVideo() => ExecutePlayerCommand("stopVideo");

    public void SeekTo(double seconds) => ExecutePlayerCommand("seekTo", $"{seconds}");
    public void SkipForwards(double seconds) => SeekTo(CurrentTime + seconds);
    public void SkipBackwards(double seconds) => SeekTo(CurrentTime - seconds);

    public void SetPlaybackRate(double rate) => ExecutePlayerCommand("setPlaybackRate", $"{rate}");
    public void IncreasePlaybackRate(double increment = 0.1) => SetPlaybackRate(PlaybackRate + increment);
    public void DecreasePlaybackRate(double decrement = 0.1) => SetPlaybackRate(Math.Max(0.1, PlaybackRate - decrement));

    private void ExecutePlayerCommand(string functionName, string argsString = "")
    {
        if (_webView == null)
        {
            _loggingService.Error($"Error: WebView is null when trying to execute {functionName}");
            return;
        }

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
}

