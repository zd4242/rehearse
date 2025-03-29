using System.Windows.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using SongLibrary.Utils;
using WebViewControl;

namespace SongLibrary.ViewModels;

public class TestViewModel : ViewModelBase
{
    private string _videoId;
    private WebView? _webView;
    private const string BRIDGE_NAME = "bridge";

    [Reactive] public string? Address { get; set; }
    [Reactive] public double CurrentTime { get; set; }
    [Reactive] public double Duration { get; set; }
    [Reactive] public string PlayerState { get; set; }

    public ICommand PlayCommand { get; }
    public ICommand PauseCommand { get; }
    public ICommand StopCommand { get; }
    public ICommand SkipCommand { get; }

    public TestViewModel()
    {
        // Initialize commands
        PlayCommand = ReactiveCommand.Create(PlayVideo);
        PauseCommand = ReactiveCommand.Create(PauseVideo);
        StopCommand = ReactiveCommand.Create(StopVideo);
        SkipCommand = ReactiveCommand.Create(() =>
        {
            SeekTo(CurrentTime + 15);
        });

        _videoId = "QEJpZjg8GuA";
    }

    public void Initialize(WebView webView)
    {
        _webView = webView;

        // Register the bridge
        _webView.RegisterJavascriptObject(BRIDGE_NAME, new JavascriptBridge(this));

        // Wait a bit for the bridge to be ready before loading content
        Task.Delay(250).ContinueWith(_ => LoadContent());
    }

    public void LoadContent()
    {
        Console.WriteLine($"Load Content - {_webView == null}");

        if (_webView == null) return;

        string htmlContent = $@"
                <!DOCTYPE html>
                <html>
                <head>
                    <style>
                        body {{ margin: 0; overflow: hidden; }}
                        #player {{ width: 100%; height: 100vh; }}
                    </style>
                </head>
                <body>
                    <div id='player'></div>
                    <script>
                        // Wait for bridge to be available
                        function waitForBridge(callback) {{
                            if (typeof {BRIDGE_NAME} !== 'undefined') {{
                                console.log('Bridge found immediately');
                                callback();
                            }} else {{
                                console.log('Waiting for bridge...');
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
                            console.log('YouTube API Ready');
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
                                    'rel': 0
                                }}
                            }});
                        }}

                        function onPlayerReady(event) {{
                            console.log('Player is ready', player);
                            console.log('Player functions available:', 
                                typeof player.playVideo === 'function',
                                typeof player.pauseVideo === 'function');
                            updatePlayerInfo();
                        }}

                        function onPlayerStateChange(event) {{
                            if (typeof {BRIDGE_NAME} === 'undefined') {{
                                console.error('Bridge not available in state change');
                                return;
                            }}
                            console.log('Player state changed:', event.data);
                            {BRIDGE_NAME}.notifyState(event.data);
                            updatePlayerInfo();
                        }}

                        function updatePlayerInfo() {{
                            if (typeof {BRIDGE_NAME} === 'undefined') {{
                                console.error('Bridge not available in updatePlayerInfo');
                                return;
                            }}
                            if (player && player.getCurrentTime) {{
                                let currentTime = player.getCurrentTime();
                                let duration = player.getDuration();
                                console.log('Updating player info:', currentTime, duration);
                                {BRIDGE_NAME}.notifyTime(currentTime, duration);
                            }}
                        }}

                        // Update time every second when playing
                        setInterval(function() {{
                            if (typeof {BRIDGE_NAME} !== 'undefined') {{
                                updatePlayerInfo();
                            }}
                        }}, 1000);

                        window.playVideo = function() {{
                            console.log('window.playVideo called');
                            if (player && typeof player.playVideo === 'function') {{
                                player.playVideo();
                                return true;
                            }} else {{
                                console.error('Player not ready for playVideo');
                                return false;
                            }}
                        }};

                        window.pauseVideo = function() {{
                            console.log('window.pauseVideo called');
                            if (player && typeof player.pauseVideo === 'function') {{
                                player.pauseVideo();
                                return true;
                            }} else {{
                                console.error('Player not ready for pauseVideo');
                                return false;
                            }}
                        }};

                        window.stopVideo = function() {{
                            console.log('window.stopVideo called');
                            if (player && typeof player.stopVideo === 'function') {{
                                player.stopVideo();
                                return true;
                            }} else {{
                                console.error('Player not ready for stopVideo');
                                return false;
                            }}
                        }};

                        window.seekTo = function(seconds) {{
                            console.log('window.seekTo called with:', seconds);
                            if (player && typeof player.seekTo === 'function') {{
                                player.seekTo(seconds, true);
                                return true;
                            }} else {{
                                console.error('Player not ready for seekTo');
                                return false;
                            }}
                        }};

                        window.onerror = function(msg, url, line) {{
                            if (typeof {BRIDGE_NAME} !== 'undefined') {{
                                {BRIDGE_NAME}.notifyError(msg + ' at line ' + line);
                            }}
                            console.error('Error:', msg, 'at line:', line);
                            return false;
                        }};
                    </script>
                </body>
                </html>";

        try
        {
            _webView.LoadHtml(htmlContent);
            _webView.ShowDeveloperTools();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error loading content: {ex}");
        }
    }

    private void PlayVideo() => ExecutePlayerCommand("playVideo");
    private void PauseVideo() => ExecutePlayerCommand("pauseVideo");
    private void StopVideo() => ExecutePlayerCommand("stopVideo");
    private void SeekTo(double seconds) => ExecutePlayerCommand("seekTo", $"{seconds}");

    private void ExecutePlayerCommand(string functionName, string argsString = "")
    {
        if (_webView == null)
        {
            Console.WriteLine($"Error: WebView is null when trying to execute {functionName}");
            return;
        }

        try
        {
            _webView.ExecuteScript($"window.{functionName}({argsString});");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error executing {functionName} command: {ex}");
        }
    }

    public void HandleStateChange(int state)
    {
        Console.WriteLine($"HandleStateChange- {state}");
        PlayerState = state switch
        {
            -1 => "Unstarted",
            0 => "Ended",
            1 => "Playing",
            2 => "Paused",
            3 => "Buffering",
            5 => "Video Cued",
            _ => "Unknown"
        };
    }
}

