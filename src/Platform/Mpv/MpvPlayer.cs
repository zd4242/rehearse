using System.Runtime.InteropServices;
using System.Threading;
using Rehearse.Services.Contracts;

namespace Rehearse.Platform.Mpv;

/// <summary>
/// Thread-safe managed wrapper around a libmpv instance with a background event loop
/// and coordinated OpenGL render-context teardown.
/// </summary>
public sealed class MpvPlayer : IDisposable
{
    private const ulong _obsTimePos = 1;
    private const ulong _obsDuration = 2;
    private const ulong _obsPause = 3;
    private const ulong _obsEofReached = 4;
    private const ulong _obsSeekable = 5;

    private readonly object _stateLock = new();
    private readonly ILoggingService _loggingService;
    private readonly Thread _eventThread;

    private readonly record struct PendingLoad(
        string FilePath,
        TimeSpan StartPosition,
        bool StartPaused,
        double Volume,
        double Speed);

    private nint _handle;
    private nint _renderContext;
    private PendingLoad? _pendingLoad;
    private bool _isAudioOnlyBackgroundLoad;
    private bool _isPaused = true;
    private TaskCompletionSource? _renderContextDetachedTcs;
    private Task? _releaseTask;
    private bool _isDisposed;

    // Pinned delegate references kept alive for the lifetime of the native render context.
    private MpvGetProcAddressDelegate? _getProcAddressDelegate;
    private MpvRenderUpdateCallback? _renderUpdateCallback;

    public event Action<TimeSpan>? TimePositionChanged;
    public event Action<TimeSpan>? DurationChanged;
    public event Action<bool>? PausedChanged;
    public event Action<bool>? EofReachedChanged;
    public event Action<bool>? SeekableChanged;
    public event Action? FileLoaded;
    public event Action<string>? PlaybackError;

    private MpvPlayer(nint handle, ILoggingService loggingService)
    {
        _handle = handle;
        _loggingService = loggingService;

        _eventThread = new Thread(RunEventLoop)
        {
            IsBackground = true,
            Name = "mpv-event-loop"
        };
        _eventThread.Start();
    }

    public static MpvPlayer Create(ILoggingService loggingService)
    {
        var handle = MpvNative.mpv_create();
        if (handle == nint.Zero)
            throw new InvalidOperationException("mpv_create returned null.");

        try
        {
            foreach (var (name, value) in MpvOptions.DefaultPlayerOptions)
            {
                var optErr = MpvNative.mpv_set_option_string(handle, name, value);
                if (optErr < 0)
                    loggingService.Warning($"mpv option '{name}={value}' failed: {MpvNative.GetErrorString(optErr)}");
            }

            MpvNative.mpv_request_log_messages(handle, "error");

            var initErr = MpvNative.mpv_initialize(handle);
            if (initErr < 0)
                throw new InvalidOperationException($"mpv_initialize failed: {MpvNative.GetErrorString(initErr)}");

            MpvNative.mpv_observe_property(handle, _obsTimePos, "time-pos", MpvFormat.Double);
            MpvNative.mpv_observe_property(handle, _obsDuration, "duration", MpvFormat.Double);
            MpvNative.mpv_observe_property(handle, _obsPause, "pause", MpvFormat.Flag);
            MpvNative.mpv_observe_property(handle, _obsEofReached, "eof-reached", MpvFormat.Flag);
            MpvNative.mpv_observe_property(handle, _obsSeekable, "seekable", MpvFormat.Flag);

            return new MpvPlayer(handle, loggingService);
        }
        catch
        {
            MpvNative.mpv_terminate_destroy(handle);
            throw;
        }
    }

    public void LoadFile(string filePath, TimeSpan startPosition, bool startPaused, double volume, double speed)
    {
        nint handle;
        bool loadAudioOnly;
        lock (_stateLock)
        {
            if (_isDisposed || _handle == nint.Zero)
                return;

            // vo=libmpv rejects video initialization if loadfile runs before mpv_render_context_create,
            // so load audio-only (vid=no) until the OpenGL surface attaches. Audio, duration, seeking,
            // and loops work immediately in the background (e.g. from the tablature tab).
            loadAudioOnly = _renderContext == nint.Zero;
            _isAudioOnlyBackgroundLoad = loadAudioOnly;
            _isPaused = startPaused;
            _pendingLoad = null;
            handle = _handle;
        }

        MpvNative.mpv_set_property_string(handle, "vid", loadAudioOnly ? "no" : "auto");
        LoadFileCore(handle, filePath, startPosition, startPaused, volume, speed);
    }

    private void LoadFileCore(nint handle, string filePath, TimeSpan startPosition, bool startPaused, double volume, double speed)
    {
        // Apply initial properties before loadfile so mpv opens directly at startPosition with the desired state.
        MpvNative.mpv_set_property_string(handle, "start", MpvOptions.FormatSeconds(startPosition));

        int pauseFlag = startPaused ? 1 : 0;
        MpvNative.mpv_set_property(handle, "pause", MpvFormat.Flag, ref pauseFlag);

        double clampedVol = MpvOptions.ClampVolume(volume);
        MpvNative.mpv_set_property(handle, "volume", MpvFormat.Double, ref clampedVol);

        double clampedSpeed = MpvOptions.ClampPlaybackRate(speed);
        MpvNative.mpv_set_property(handle, "speed", MpvFormat.Double, ref clampedSpeed);

        var err = MpvNative.SendCommandAsync(handle, MpvOptions.BuildLoadFileCommand(filePath));
        if (err < 0)
            _loggingService.Error($"mpv loadfile failed: {MpvNative.GetErrorString(err)}");
    }

    public void Play() => SetPauseFlag(false);

    public void Pause() => SetPauseFlag(true);

    public void SeekExact(TimeSpan position)
    {
        nint handle;
        lock (_stateLock)
        {
            if (_isDisposed || _handle == nint.Zero)
                return;

            if (_pendingLoad is { } pending)
            {
                _pendingLoad = pending with { StartPosition = position };
                return;
            }

            handle = _handle;
        }

        MpvNative.SendCommandAsync(handle, MpvOptions.BuildSeekExactCommand(position));
    }

    public void SeekPausedExact(TimeSpan position)
    {
        SetPauseFlag(true);
        SeekExact(position);
    }

    public void SetSpeed(double rate)
    {
        nint handle;
        lock (_stateLock)
        {
            if (_isDisposed || _handle == nint.Zero)
                return;

            if (_pendingLoad is { } pending)
            {
                _pendingLoad = pending with { Speed = rate };
                return;
            }

            handle = _handle;
        }

        double clamped = MpvOptions.ClampPlaybackRate(rate);
        MpvNative.mpv_set_property_async(handle, 0, "speed", MpvFormat.Double, ref clamped);
    }

    public void SetVolume(double volume)
    {
        nint handle;
        lock (_stateLock)
        {
            if (_isDisposed || _handle == nint.Zero)
                return;

            if (_pendingLoad is { } pending)
            {
                _pendingLoad = pending with { Volume = volume };
                return;
            }

            handle = _handle;
        }

        double clamped = MpvOptions.ClampVolume(volume);
        MpvNative.mpv_set_property_async(handle, 0, "volume", MpvFormat.Double, ref clamped);
    }

    public bool AttachRenderContext(Func<string, nint> getProcAddress, Action onUpdateRequested)
    {
        nint handleForPendingLoad = nint.Zero;
        PendingLoad? pendingLoad = null;
        nint handleForVideoEnable = nint.Zero;
        bool refreshPausedFrame = false;

        lock (_stateLock)
        {
            if (_isDisposed || _handle == nint.Zero || _renderContext != nint.Zero)
                return false;

            _getProcAddressDelegate = (_, namePtr) =>
            {
                var name = Marshal.PtrToStringAnsi(namePtr);
                return string.IsNullOrEmpty(name) ? nint.Zero : getProcAddress(name);
            };
            _renderUpdateCallback = _ => onUpdateRequested();

            var apiTypePtr = nint.Zero;
            var initParamsPtr = nint.Zero;
            try
            {
                apiTypePtr = MpvNative.AllocUtf8(MpvNative.RenderApiTypeOpenGl);
                var initParams = new MpvOpenGlInitParams
                {
                    GetProcAddress = Marshal.GetFunctionPointerForDelegate(_getProcAddressDelegate),
                    GetProcAddressCtx = nint.Zero
                };
                initParamsPtr = Marshal.AllocHGlobal(Marshal.SizeOf<MpvOpenGlInitParams>());
                Marshal.StructureToPtr(initParams, initParamsPtr, false);

                var renderParams = new[]
                {
                    new MpvRenderParam { Type = MpvRenderParamType.ApiType, Data = apiTypePtr },
                    new MpvRenderParam { Type = MpvRenderParamType.OpenGlInitParams, Data = initParamsPtr },
                    new MpvRenderParam { Type = MpvRenderParamType.Invalid, Data = nint.Zero }
                };

                var err = MpvNative.mpv_render_context_create(out var ctx, _handle, renderParams);
                if (err < 0)
                {
                    _loggingService.Error($"mpv_render_context_create failed: {MpvNative.GetErrorString(err)}");
                    _getProcAddressDelegate = null;
                    _renderUpdateCallback = null;
                    return false;
                }

                _renderContext = ctx;
                _renderContextDetachedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                MpvNative.mpv_render_context_set_update_callback(
                    ctx,
                    Marshal.GetFunctionPointerForDelegate(_renderUpdateCallback),
                    nint.Zero);

                if (_pendingLoad is { } queued)
                {
                    pendingLoad = queued;
                    _pendingLoad = null;
                    handleForPendingLoad = _handle;
                }
                else if (_isAudioOnlyBackgroundLoad)
                {
                    _isAudioOnlyBackgroundLoad = false;
                    handleForVideoEnable = _handle;
                    refreshPausedFrame = _isPaused;
                }
            }
            finally
            {
                if (initParamsPtr != nint.Zero)
                    Marshal.FreeHGlobal(initParamsPtr);

                if (apiTypePtr != nint.Zero)
                    Marshal.FreeHGlobal(apiTypePtr);
            }
        }

        if (pendingLoad is { } load && handleForPendingLoad != nint.Zero)
        {
            MpvNative.mpv_set_property_string(handleForPendingLoad, "vid", "auto");
            LoadFileCore(handleForPendingLoad, load.FilePath, load.StartPosition, load.StartPaused, load.Volume, load.Speed);
        }
        else if (handleForVideoEnable != nint.Zero)
        {
            MpvNative.mpv_set_property_string(handleForVideoEnable, "vid", "auto");
            if (refreshPausedFrame)
                MpvNative.SendCommandAsync(handleForVideoEnable, ["seek", "0", "relative+exact"]);
        }

        return true;
    }

    public void RenderFrame(int fbo, int width, int height)
    {
        if (width <= 0 || height <= 0)
            return;

        nint ctx;
        lock (_stateLock)
        {
            if (_isDisposed || _renderContext == nint.Zero)
                return;

            ctx = _renderContext;
        }

        // Clear mpv's pending-update flag; render unconditionally because Avalonia may repaint the FBO.
        MpvNative.mpv_render_context_update(ctx);

        var fboStruct = new MpvOpenGlFbo
        {
            Fbo = fbo,
            W = width,
            H = height,
            InternalFormat = 0
        };
        int flipY = 1;
        int blockForTargetTime = 0;

        var fboHandle = GCHandle.Alloc(fboStruct, GCHandleType.Pinned);
        var flipHandle = GCHandle.Alloc(flipY, GCHandleType.Pinned);
        var blockHandle = GCHandle.Alloc(blockForTargetTime, GCHandleType.Pinned);
        try
        {
            var renderParams = new[]
            {
                new MpvRenderParam { Type = MpvRenderParamType.OpenGlFbo, Data = fboHandle.AddrOfPinnedObject() },
                new MpvRenderParam { Type = MpvRenderParamType.FlipY, Data = flipHandle.AddrOfPinnedObject() },
                new MpvRenderParam { Type = MpvRenderParamType.BlockForTargetTime, Data = blockHandle.AddrOfPinnedObject() },
                new MpvRenderParam { Type = MpvRenderParamType.Invalid, Data = nint.Zero }
            };

            MpvNative.mpv_render_context_render(ctx, renderParams);
            MpvNative.mpv_render_context_report_swap(ctx);
        }
        finally
        {
            blockHandle.Free();
            flipHandle.Free();
            fboHandle.Free();
        }
    }

    public void DetachRenderContext()
    {
        nint ctx;
        TaskCompletionSource? tcs;
        lock (_stateLock)
        {
            ctx = _renderContext;
            _renderContext = nint.Zero;
            tcs = _renderContextDetachedTcs;
            _renderContextDetachedTcs = null;
        }

        if (ctx != nint.Zero)
        {
            MpvNative.mpv_render_context_set_update_callback(ctx, nint.Zero, nint.Zero);
            MpvNative.mpv_render_context_free(ctx);
        }

        lock (_stateLock)
        {
            _getProcAddressDelegate = null;
            _renderUpdateCallback = null;
        }

        tcs?.TrySetResult();
    }

    /// <summary>
    /// Stops playback and destroys the native mpv instance on a background thread once any
    /// attached OpenGL render context has been freed. Await this before touching the video file.
    /// </summary>
    public Task ReleaseAsync()
    {
        nint handle;
        TaskCompletionSource? waitForRenderDetach;

        lock (_stateLock)
        {
            if (_releaseTask != null)
                return _releaseTask;

            _isDisposed = true;
            handle = _handle;
            _handle = nint.Zero;
            waitForRenderDetach = _renderContext != nint.Zero ? _renderContextDetachedTcs : null;

            if (handle == nint.Zero)
            {
                _releaseTask = Task.CompletedTask;
                return _releaseTask;
            }

            // Stop decoding immediately and wake the event loop before background teardown.
            MpvNative.SendCommandAsync(handle, "stop");
            MpvNative.mpv_wakeup(handle);

            _releaseTask = Task.Run(async () =>
            {
                try
                {
                    if (waitForRenderDetach != null)
                        await Task.WhenAny(waitForRenderDetach.Task, Task.Delay(TimeSpan.FromSeconds(2)));

                    MpvNative.mpv_terminate_destroy(handle);

                    if (_eventThread.IsAlive && Thread.CurrentThread != _eventThread)
                        _eventThread.Join(TimeSpan.FromSeconds(2));
                }
                catch (Exception ex)
                {
                    _loggingService.Error("Failed to release libmpv player", ex);
                }
            });

            return _releaseTask;
        }
    }

    public void Dispose() => _ = ReleaseAsync();

    private void SetPauseFlag(bool paused)
    {
        nint handle;
        lock (_stateLock)
        {
            if (_isDisposed || _handle == nint.Zero)
                return;

            if (_pendingLoad is { } pending)
            {
                _pendingLoad = pending with { StartPaused = paused };
                return;
            }

            _isPaused = paused;
            handle = _handle;
        }

        int flag = paused ? 1 : 0;
        MpvNative.mpv_set_property_async(handle, 0, "pause", MpvFormat.Flag, ref flag);
    }

    private void RunEventLoop()
    {
        while (true)
        {
            nint handle;
            lock (_stateLock)
            {
                if (_isDisposed || _handle == nint.Zero)
                    return;

                handle = _handle;
            }

            var eventPtr = MpvNative.mpv_wait_event(handle, -1);
            if (eventPtr == nint.Zero)
                continue;

            var ev = Marshal.PtrToStructure<MpvEvent>(eventPtr);
            if (ev.EventId == MpvEventId.None)
                continue;

            if (ev.EventId == MpvEventId.Shutdown)
                return;

            HandleEvent(ev);
        }
    }

    private void HandleEvent(MpvEvent ev)
    {
        switch (ev.EventId)
        {
            case MpvEventId.FileLoaded:
                FileLoaded?.Invoke();
                break;

            case MpvEventId.EndFile:
                if (ev.Data != nint.Zero)
                {
                    var endFile = Marshal.PtrToStructure<MpvEventEndFile>(ev.Data);
                    if (endFile.Reason == MpvEndFileReason.Error)
                        PlaybackError?.Invoke(MpvNative.GetErrorString(endFile.Error));
                }
                break;

            case MpvEventId.LogMessage:
                if (ev.Data != nint.Zero)
                {
                    var log = Marshal.PtrToStructure<MpvEventLogMessage>(ev.Data);
                    var prefix = Marshal.PtrToStringUTF8(log.Prefix) ?? "mpv";
                    var text = (Marshal.PtrToStringUTF8(log.Text) ?? string.Empty).TrimEnd();
                    if (text.Length > 0)
                        _loggingService.Error($"[mpv/{prefix}] {text}");
                }
                break;

            case MpvEventId.PropertyChange:
                if (ev.Data != nint.Zero)
                {
                    var prop = Marshal.PtrToStructure<MpvEventProperty>(ev.Data);
                    HandlePropertyChange(ev.ReplyUserdata, prop);
                }
                break;
        }
    }

    private void HandlePropertyChange(ulong id, MpvEventProperty prop)
    {
        if (prop.Data == nint.Zero)
            return;

        switch (id)
        {
            case _obsTimePos when prop.Format == MpvFormat.Double:
            {
                var seconds = Marshal.PtrToStructure<double>(prop.Data);
                if (!double.IsNaN(seconds) && !double.IsInfinity(seconds))
                    TimePositionChanged?.Invoke(TimeSpan.FromSeconds(Math.Max(0, seconds)));
                break;
            }
            case _obsDuration when prop.Format == MpvFormat.Double:
            {
                var seconds = Marshal.PtrToStructure<double>(prop.Data);
                if (seconds > 0 && !double.IsNaN(seconds) && !double.IsInfinity(seconds))
                    DurationChanged?.Invoke(TimeSpan.FromSeconds(seconds));
                break;
            }
            case _obsPause when prop.Format == MpvFormat.Flag:
            {
                var paused = Marshal.ReadInt32(prop.Data) != 0;
                lock (_stateLock)
                {
                    _isPaused = paused;
                }

                PausedChanged?.Invoke(paused);
                break;
            }
            case _obsEofReached when prop.Format == MpvFormat.Flag:
            {
                var eof = Marshal.ReadInt32(prop.Data) != 0;
                EofReachedChanged?.Invoke(eof);
                break;
            }
            case _obsSeekable when prop.Format == MpvFormat.Flag:
            {
                var seekable = Marshal.ReadInt32(prop.Data) != 0;
                SeekableChanged?.Invoke(seekable);
                break;
            }
        }
    }
}
