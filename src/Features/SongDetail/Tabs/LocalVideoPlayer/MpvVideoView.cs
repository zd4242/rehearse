using Avalonia.Input;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Rendering;
using Avalonia.Threading;
using Rehearse.Platform.Mpv;

namespace Rehearse.Features.SongDetail.Tabs.LocalVideoPlayer;

/// <summary>
/// Avalonia OpenGL video surface backed by libmpv's render API (ANGLE/EGL on Windows).
/// Renders directly inside Avalonia's visual tree with no Win32 HWND airspace limitations.
/// </summary>
public sealed class MpvVideoView : OpenGlControlBase, ICustomHitTest
{
    public static readonly StyledProperty<MpvPlayer?> PlayerProperty =
        AvaloniaProperty.Register<MpvVideoView, MpvPlayer?>(nameof(Player));

    private MpvPlayer? _attachedPlayer;
    private MpvPlayer? _pendingDetachPlayer;
    private bool _isGlInitialized;
    private int _renderRequested;

    public MpvPlayer? Player
    {
        get => GetValue(PlayerProperty);
        set => SetValue(PlayerProperty, value);
    }

    public event Action? VideoClicked;

    public MpvVideoView()
    {
        Cursor = new Cursor(StandardCursorType.Hand);
        Focusable = false;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property != PlayerProperty || !_isGlInitialized)
            return;

        if (_attachedPlayer != null && !ReferenceEquals(_attachedPlayer, Player))
        {
            _pendingDetachPlayer?.DetachRenderContext();
            _pendingDetachPlayer = _attachedPlayer;
            _attachedPlayer = null;
        }

        RequestNextFrameRendering();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            VideoClicked?.Invoke();
            e.Handled = true;
        }
    }

    public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

    protected override void OnOpenGlInit(GlInterface gl)
    {
        base.OnOpenGlInit(gl);
        _isGlInitialized = true;
        AttachCurrentPlayerIfNeeded(gl);
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        System.Threading.Interlocked.Exchange(ref _renderRequested, 0);

        if (_pendingDetachPlayer != null)
        {
            _pendingDetachPlayer.DetachRenderContext();
            _pendingDetachPlayer = null;
        }

        AttachCurrentPlayerIfNeeded(gl);

        if (_attachedPlayer == null)
            return;

        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        var width = (int)Math.Round(Bounds.Width * scaling);
        var height = (int)Math.Round(Bounds.Height * scaling);

        _attachedPlayer.RenderFrame(fb, width, height);
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        _isGlInitialized = false;

        if (_pendingDetachPlayer != null)
        {
            _pendingDetachPlayer.DetachRenderContext();
            _pendingDetachPlayer = null;
        }

        if (_attachedPlayer != null)
        {
            _attachedPlayer.DetachRenderContext();
            _attachedPlayer = null;
        }

        base.OnOpenGlDeinit(gl);
    }

    private void AttachCurrentPlayerIfNeeded(GlInterface gl)
    {
        var current = Player;
        if (current == null || ReferenceEquals(_attachedPlayer, current))
            return;

        if (current.AttachRenderContext(gl.GetProcAddress, OnMpvFrameUpdateRequested))
            _attachedPlayer = current;
    }

    private void OnMpvFrameUpdateRequested()
    {
        // Coalesce rapid native frame callbacks so we don't flood the UI dispatcher queue.
        if (System.Threading.Interlocked.Exchange(ref _renderRequested, 1) == 1)
            return;

        Dispatcher.UIThread.Post(RequestNextFrameRendering, DispatcherPriority.Render);
    }
}
