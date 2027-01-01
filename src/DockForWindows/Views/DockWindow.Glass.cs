using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DockForWindows.Models;
using DockForWindows.Services;

namespace DockForWindows.Views;

public sealed partial class DockWindow
{
    private delegate void WinEventDelegate(nint hWinEventHook, uint eventType, nint hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint eventMin, uint eventMax, nint hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hWinEventHook);
    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("combase.dll")] private static extern int RoInitialize(uint mode);
    [DllImport("combase.dll")] private static extern void RoUninitialize();

    private const uint EventSystemForeground = 0x0003;
    private const uint EventSystemMoveSizeStart = 0x000A;
    private const uint EventSystemMoveSizeEnd = 0x000B;
    private const uint EventObjectLocationChange = 0x800B;
    private const uint WinEventOutOfContext = 0x0000;
    private const uint WinEventSkipOwnProcess = 0x0002;

    private readonly object _glassSwapGate = new();
    private readonly AutoResetEvent _glassWake = new(false);
    private Thread? _glassWorker;
    private bool _glassWorkerStarted;
    private volatile bool _glassWakeDisposed;
    private volatile bool _glassRenderingAttached;
    private volatile bool _externalWindowDragging;
    private int _glassWakeDispatchQueued;
    private long _lastSourceProbeTick;

    // Request slot (UI -> capture thread)
    private nint _glassReqHandle;
    private System.Drawing.Rectangle _glassReqBounds;
    private double _glassReqDpi = 1;
    private bool _glassReqPending;
    private bool _glassTrimPending;
    private bool _glassTrimDropBuffers;

    // Explicit double-buffered ownership: worker writes _glassBackBuf, swaps into _glassReadyBuf,
    // UI swaps _glassReadyBuf with _glassUploadBuf before WritePixels so buffers are never shared concurrently.
    private byte[] _glassBackBuf = Array.Empty<byte>();
    private byte[] _glassReadyBuf = Array.Empty<byte>();
    private byte[] _glassUploadBuf = Array.Empty<byte>();
    private int _glassReadyW, _glassReadyH;
    private Rect _glassReadyScreenBounds;
    private bool _glassReadyChanged;
    private bool _glassHasReady;
    private double _glassReadyCaptureMs;
    private Exception? _glassWorkerError;
    private double _glassLastContrastAt = double.NegativeInfinity;

    private WinEventDelegate? _winEventDelegate;
    private nint _winEventStateHook;
    private nint _winEventMoveHook;
    private nint _lastMovedNearDockHwnd;
    private double _glassBuffersTrimmedAt;

    private bool GlassCaptureEnabled =>
        ViewSettings.Theme is DockTheme.Glass or DockTheme.Frosted &&
        !SystemParameters.IsRemoteSession &&
        !SystemParameters.HighContrast;

    private void InitializeGlassHooks()
    {
        _glassBackdrop.FrameArrived += OnGlassSourceFrameArrived;
        _winEventDelegate = OnExternalWindowEvent;
        _winEventStateHook = SetWinEventHook(EventSystemForeground, EventSystemMoveSizeEnd, 0, _winEventDelegate, 0, 0, WinEventOutOfContext | WinEventSkipOwnProcess);
        _winEventMoveHook = SetWinEventHook(EventObjectLocationChange, EventObjectLocationChange, 0, _winEventDelegate, 0, 0, WinEventOutOfContext | WinEventSkipOwnProcess);
    }

    private void ShutdownGlassPipeline()
    {
        StopGlassRendering();
        _glassBackdrop.FrameArrived -= OnGlassSourceFrameArrived;
        if (_winEventStateHook != 0) { UnhookWinEvent(_winEventStateHook); _winEventStateHook = 0; }
        if (_winEventMoveHook != 0) { UnhookWinEvent(_winEventMoveHook); _winEventMoveHook = 0; }
        _winEventDelegate = null;

        Thread? worker;
        lock (_glassSwapGate) worker = _glassWorker;
        if (worker is not null)
        {
            if (!_glassWakeDisposed) try { _glassWake.Set(); } catch { }
            worker.Join(250);
        }
        else
        {
            _glassBackdrop.Dispose();
        }
        if (!_glassWakeDisposed)
        {
            _glassWakeDisposed = true;
            _glassWake.Dispose();
        }
        _glassBackBuf = _glassReadyBuf = _glassUploadBuf = Array.Empty<byte>();
    }

    private void OnExternalWindowEvent(nint hook, uint eventType, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (_closing || hwnd == 0 || hwnd == _hwnd) return;
        // For location changes, track only top-level window moves/resizes (ignore child controls/carets).
        if (eventType == EventObjectLocationChange)
        {
            if (idObject != 0 || idChild != 0) return;
            // Only wake 144Hz Dock capture when the moving window is near/overlapping the Dock (or just left it).
            if (_hwnd != 0 && NativeMethods.GetWindowRect(_hwnd, out var dockRect) && NativeMethods.GetWindowRect(hwnd, out var movedRect))
            {
                const int approachPad = 64;
                bool near = movedRect.Right >= dockRect.Left - approachPad &&
                            movedRect.Left <= dockRect.Right + approachPad &&
                            movedRect.Bottom >= dockRect.Top - approachPad &&
                            movedRect.Top <= dockRect.Bottom + approachPad;
                if (!near && _lastMovedNearDockHwnd != hwnd) return;
                _lastMovedNearDockHwnd = near ? hwnd : 0;
            }
        }
        else if (eventType == EventSystemMoveSizeStart) _externalWindowDragging = true;
        else if (eventType == EventSystemMoveSizeEnd) { _externalWindowDragging = false; _lastMovedNearDockHwnd = 0; }
        WakeGlassRealtime();
    }

    private void OnGlassSourceFrameArrived()
    {
        if (_closing || _hidden || !GlassCaptureEnabled || !_glassTimer.IsEnabled) return;
        // When already in VSync active mode, OnGlassRendering already paces the worker every VSync.
        if (_glassRenderingAttached) return;
        // While settled, probe on the worker without resetting _glassChangedAt or attaching 144Hz VSync
        // unless pixels INSIDE the Dock strip actually changed (prevents unrelated typing/animations from spinning CPU).
        long nowTick = Environment.TickCount64;
        if (nowTick - Interlocked.Read(ref _lastSourceProbeTick) < 24) return;
        Interlocked.Exchange(ref _lastSourceProbeTick, nowTick);
        if (Interlocked.Exchange(ref _glassWakeDispatchQueued, 1) != 0) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            Interlocked.Exchange(ref _glassWakeDispatchQueued, 0);
            if (!_closing && !_hidden && IsVisible && GlassCaptureEnabled && _glassTimer.IsEnabled)
                QueueGlassCaptureRequest();
        });
    }

    private void WakeGlassRealtime()
    {
        if (_closing || _hidden || !IsVisible || !GlassCaptureEnabled || !_glassTimer.IsEnabled) return;
        double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        _glassChangedAt = now;
        if (_glassTimer.Interval != GlassSettledInterval) _glassTimer.Interval = GlassSettledInterval;
        StartGlassRendering();
        QueueGlassCaptureRequest();
    }

    private void StartGlassRendering()
    {
        if (_glassRenderingAttached || _closing) return;
        _glassRenderingAttached = true;
        CompositionTarget.Rendering += OnGlassRendering;
    }

    private void StopGlassRendering()
    {
        if (!_glassRenderingAttached) return;
        _glassRenderingAttached = false;
        CompositionTarget.Rendering -= OnGlassRendering;
    }

    private void EnsureGlassWorker()
    {
        if (_glassWorkerStarted || _closing) return;
        lock (_glassSwapGate)
        {
            if (_glassWorkerStarted || _closing) return;
            _glassWorkerStarted = true;
            _glassWorker = new Thread(GlassWorkerLoop)
            {
                IsBackground = true,
                Priority = ThreadPriority.AboveNormal,
                Name = "DockGlassCapture"
            };
            _glassWorker.Start();
        }
    }

    private void QueueGlassCaptureRequest()
    {
        if (_closing || _hidden || !IsVisible || _surface.ActualWidth <= 0 || _surface.ActualHeight <= 0) return;
        var handle = _hwnd != 0 ? _hwnd : (_hwnd = new WindowInteropHelper(this).Handle);
        if (handle == 0 || !NativeMethods.GetWindowRect(handle, out var nativeBounds)) return;
        var rectangle = System.Drawing.Rectangle.FromLTRB(nativeBounds.Left, nativeBounds.Top, nativeBounds.Right, nativeBounds.Bottom);
        if (rectangle.Width <= 0 || rectangle.Height <= 0) return;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        EnsureGlassWorker();
        lock (_glassSwapGate)
        {
            _glassReqHandle = handle;
            _glassReqBounds = rectangle;
            _glassReqDpi = dpi;
            _glassReqPending = true;
        }
        if (!_glassWakeDisposed) try { _glassWake.Set(); } catch { }
    }

    private void RequestGlassTrim(bool dropBuffers)
    {
        lock (_glassSwapGate)
        {
            if (!_glassWorkerStarted)
            {
                _glassBackdrop.TrimIdle(dropBuffers);
                return;
            }
            _glassTrimPending = true;
            _glassTrimDropBuffers |= dropBuffers;
        }
        if (!_glassWakeDisposed) try { _glassWake.Set(); } catch { }
    }

    private void GlassWorkerLoop()
    {
        nint oldDpi = SetThreadDpiAwarenessContext(new nint(-4));
        int ro = RoInitialize(1);
        try
        {
            while (!_closing)
            {
                try { _glassWake.WaitOne(250); }
                catch (ObjectDisposedException) { break; }
                if (_closing) break;

                nint handle = 0;
                System.Drawing.Rectangle bounds = default;
                double dpi = 1;
                bool runCapture = false;
                bool doTrim = false;
                bool dropBuffers = false;

                lock (_glassSwapGate)
                {
                    if (_glassTrimPending)
                    {
                        doTrim = true;
                        dropBuffers = _glassTrimDropBuffers;
                        _glassTrimPending = false;
                        _glassTrimDropBuffers = false;
                    }
                    if (_glassReqPending)
                    {
                        handle = _glassReqHandle;
                        bounds = _glassReqBounds;
                        dpi = _glassReqDpi;
                        _glassReqPending = false;
                        runCapture = true;
                    }
                }

                if (doTrim)
                {
                    try { _glassBackdrop.TrimIdle(dropBuffers); } catch { }
                }
                if (!runCapture || _closing) continue;

                try
                {
                    long started = Stopwatch.GetTimestamp();
                    var read = _glassBackdrop.ReadPixels(handle, bounds, dpi, scale: 1, threadInitialized: true);
                    double elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                    if (_closing || read is not { } pixels) continue;

                    int pad = (int)Math.Ceiling(24 * dpi);
                    var captureBounds = System.Drawing.Rectangle.Inflate(bounds, pad, pad);
                    var screenBounds = new Rect(captureBounds.X, captureBounds.Y, captureBounds.Width, captureBounds.Height);
                    int byteLen = checked(pixels.Width * pixels.Height * 4);
                    bool needCopy = pixels.Changed || _glassBackBuf.Length < byteLen;
                    if (needCopy)
                    {
                        if (_glassBackBuf.Length < byteLen) _glassBackBuf = new byte[byteLen];
                        Buffer.BlockCopy(pixels.Pixels, 0, _glassBackBuf, 0, byteLen);
                    }

                    bool wakeUi;
                    lock (_glassSwapGate)
                    {
                        if (needCopy)
                            (_glassBackBuf, _glassReadyBuf) = (_glassReadyBuf, _glassBackBuf);
                        _glassReadyW = pixels.Width;
                        _glassReadyH = pixels.Height;
                        _glassReadyScreenBounds = screenBounds;
                        _glassReadyChanged = _glassHasReady ? (_glassReadyChanged || pixels.Changed) : (pixels.Changed || needCopy);
                        _glassReadyCaptureMs = elapsedMs;
                        _glassHasReady = true;
                        wakeUi = pixels.Changed && !_glassRenderingAttached;
                    }

                    if (wakeUi && !_closing)
                    {
                        if (Interlocked.Exchange(ref _glassWakeDispatchQueued, 1) == 0)
                        {
                            Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
                            {
                                Interlocked.Exchange(ref _glassWakeDispatchQueued, 0);
                                ConsumeReadyGlassFrame(fromProbe: true);
                            });
                        }
                    }
                }
                catch (Exception ex)
                {
                    lock (_glassSwapGate) _glassWorkerError = ex;
                }
            }
        }
        finally
        {
            _glassBackdrop.Dispose();
            if (ro >= 0) RoUninitialize();
            SetThreadDpiAwarenessContext(oldDpi);
        }
    }

    private void OnGlassRendering(object? sender, EventArgs e)
    {
        if (_closing || !_glassTimer.IsEnabled)
        {
            StopGlassRendering();
            return;
        }
        if (!GlassCaptureEnabled)
        {
            HandleGlassDisabled();
            return;
        }
        if (_hidden || !IsVisible || _surface.ActualWidth <= 0 || _surface.ActualHeight <= 0)
        {
            StopGlassRendering();
            return;
        }

        ConsumeReadyGlassFrame(fromProbe: false);

        double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        if (now - _glassChangedAt >= GlassSettleSeconds && !_externalWindowDragging)
        {
            StopGlassRendering();
            if (_glassTimer.Interval != GlassSettledInterval) _glassTimer.Interval = GlassSettledInterval;
            return;
        }

        QueueGlassCaptureRequest();
    }

    private void ConsumeReadyGlassFrame(bool fromProbe)
    {
        if (_closing || !GlassCaptureEnabled) return;

        Exception? error;
        bool hasReady;
        int width = 0, height = 0;
        Rect screenBounds = Rect.Empty;
        bool pixelsChanged = false;
        double captureMs = 0;

        lock (_glassSwapGate)
        {
            error = _glassWorkerError;
            _glassWorkerError = null;
            hasReady = _glassHasReady;
            if (hasReady)
            {
                _glassHasReady = false;
                width = _glassReadyW;
                height = _glassReadyH;
                screenBounds = _glassReadyScreenBounds;
                pixelsChanged = _glassReadyChanged;
                captureMs = _glassReadyCaptureMs;
                if (pixelsChanged || _dockBitmap is null || _dockBitmap.PixelWidth != width || _dockBitmap.PixelHeight != height)
                {
                    int need = width * height * 4;
                    if (_glassReadyBuf.Length >= need)
                        (_glassReadyBuf, _glassUploadBuf) = (_glassUploadBuf, _glassReadyBuf);
                    else
                        pixelsChanged = false;
                }
            }
        }

        if (error is not null && !_glassErrorLogged)
        {
            _model.LogDiagnostic(LocalizedText.Get("玻璃背景采样回退"), error);
            _glassErrorLogged = true;
        }
        if (!hasReady || width <= 0 || height <= 0) return;

        _glassCaptureMs = captureMs;
        bool resized = _dockBitmap is null || _dockBitmap.PixelWidth != width || _dockBitmap.PixelHeight != height;
        if (resized)
        {
            _dockBitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
            pixelsChanged = true;
        }
        if (pixelsChanged && _glassUploadBuf.Length >= width * height * 4)
        {
            _dockBitmap!.WritePixels(new Int32Rect(0, 0, width, height), _glassUploadBuf, width * 4, 0);
        }

        var frame = _dockBitmap;
        if (frame is null) return;

        double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        bool boundsChanged = screenBounds != _surface.BackdropScreenBounds || !ReferenceEquals(frame, _surface.Backdrop);
        bool same = !pixelsChanged && !boundsChanged;

        if (!same)
        {
            _glassChangedAt = now;
            if (fromProbe && !_hidden && _glassTimer.IsEnabled)
                StartGlassRendering();
        }

        bool settled = same && now - _glassChangedAt >= GlassSettleSeconds && !_externalWindowDragging;
        if (settled) return;

        _glassFrameCount++;
        bool updateContrast = boundsChanged || now - _glassLastContrastAt >= 0.05;
        if (boundsChanged)
        {
            _surface.BackdropScreenBounds = screenBounds;
            _surface.Backdrop = frame;
            _surface.InvalidateVisual();
        }
        else if (updateContrast)
        {
            // WritePixels already pushes the live texture update to WPF's GPU shader on this exact VSync;
            // refresh adaptive tint/highlight/dots at ~20 Hz so 120-240 Hz dragging stays buttery with low UI CPU.
            _surface.InvalidateVisual();
        }

        if (updateContrast)
        {
            _glassLastContrastAt = now;
            double tint = ViewSettings.Theme == DockTheme.Frosted
                ? 0
                : (_surface.Fill is SolidColorBrush currentFill && currentFill.Color.A > 0 ? _surface.EffectiveGlassTint * ViewSettings.GlassOpacity : 0);
            bool animateContrast = ViewSettings.Animations && !_palette.ReducedMotion;
            var children = _strip.Children;
            for (int i = 0; i < children.Count; i++)
                if (children[i] is DockTile tile)
                    tile.UpdateIndicatorBackdrop(frame, _surface.BackdropScreenBounds, tint, now, animateContrast);
            UpdateSeparatorBackdrop(frame, _surface.BackdropScreenBounds, tint, now, animateContrast);
            UpdateLaunchpadIconContrast(frame, _surface.BackdropScreenBounds, now);
            _dockMusic?.SetBackdropLuminance(_surface.EffectiveBackdropLuminance);
        }
    }

    private void HandleGlassDisabled()
    {
        StopGlassRendering();
        if (_surface.Backdrop is not null) { _surface.Backdrop = null; _surface.InvalidateVisual(); }
        _dockBitmap = null;
        RequestGlassTrim(dropBuffers: true);
        foreach (var tile in _strip.Children.OfType<DockTile>()) tile.RestoreIndicatorColor();
        RestoreSeparatorColor();
        if (_glassTimer.Interval != GlassIdleInterval) _glassTimer.Interval = GlassIdleInterval;
    }

    private void GlassTimerTick()
    {
        if (!GlassCaptureEnabled)
        {
            HandleGlassDisabled();
            return;
        }
        if (_closing || !IsVisible || _surface.ActualWidth <= 0 || _surface.ActualHeight <= 0) return;
        if (_hidden)
        {
            StopGlassRendering();
            if (_glassTimer.Interval != GlassIdleInterval)
            {
                _glassTimer.Interval = GlassIdleInterval;
                RequestGlassTrim(dropBuffers: false);
            }
            return;
        }
        if (_glassTimer.Interval == GlassIdleInterval) _glassTimer.Interval = GlassSettledInterval;
        // While settled (VSync loop detached), perform a lightweight probe and consume any pending frame.
        ConsumeReadyGlassFrame(fromProbe: true);
        if (!_glassRenderingAttached)
        {
            if (_dockBitmap is null) StartGlassRendering();
            QueueGlassCaptureRequest();
            double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
            if (now - _glassChangedAt >= 5.0 && now - _glassBuffersTrimmedAt >= 10.0 && !_externalWindowDragging)
            {
                _glassBuffersTrimmedAt = now;
                lock (_glassSwapGate)
                {
                    if (!_glassHasReady)
                    {
                        _glassReadyBuf = Array.Empty<byte>();
                        _glassUploadBuf = Array.Empty<byte>();
                    }
                }
                RequestGlassTrim(dropBuffers: false);
            }
        }
    }
}
