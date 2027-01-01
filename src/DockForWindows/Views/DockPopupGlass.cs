using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DockForWindows.Models;
using DockForWindows.Services;
using Rectangle = System.Drawing.Rectangle;

namespace DockForWindows.Views;

internal sealed class DockPopupGlass : IDisposable
{
    private readonly Window _window;
    private Palette _palette;
    private readonly GlassBackdropService _capture = new();
    private readonly DispatcherTimer _timer;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly CancellationToken _cancellation;
    private readonly SemaphoreSlim _frameWake = new(0, 1);
    private readonly FramePerformance _performance = new();
    private bool _wantsGlass,_useGlass,_useFrosted;
    private WriteableBitmap? _frame;
    internal event Action? FirstFrameReady;
    internal event Action? BackdropUpdated;
    private bool _firstFrameReady;
    internal TimeSpan RefreshInterval { get => _timer.Interval; set => _timer.Interval = value; }
    internal bool AdaptiveFramePacing { get; set; }
    internal double IdleRefreshMs { get; set; } = 120;
    internal bool SeedFromScreenOnStart { get; set; } = true;
    internal long FrameGeneration { get; private set; }
    internal double BackdropScale { get; set; } = 1;
    internal double BackdropDim { get; set; }
    internal bool SuspendCapture { get; set; }
    internal System.Collections.Generic.IReadOnlySet<nint>? ExcludedWindows { get => _capture.ExcludedWindows; set => _capture.ExcludedWindows = value; }
    internal bool RequiresBackdrop => _wantsGlass;
    private bool _started;
    private long _lastBackdropChange;
    private long _lastWakeSignalTick;
    private Task? _seedTask;
    private int _seedGeneration;
    private byte[]? _dimmedBuffer;
    private bool _busy, _disposed, _loggedFailure;
    internal DockSurface Surface { get; } = new() { IsHitTestVisible = false, ConstrainFrostToOutline = true };
    internal bool HasBackdrop => _frame is not null;

    internal void PrepareBackdrop()
    {
        if (_disposed || !_wantsGlass || _window.IsVisible) return;
        _seedTask ??= SeedFromScreen();
    }
    internal bool SeedFromScreenSync(Rectangle request, double dpi)
    {
        if (_disposed || !_wantsGlass || request.Width <= 0 || request.Height <= 0) return false;
        double safeDpi = Math.Max(.5, dpi);
        double scale = Math.Clamp(BackdropScale, .25, 1);
        var result = GlassBackdropService.ReadScreen(request, safeDpi, scale);
        if (_disposed || result is not { } pixels) return false;
        bool resized = _frame is null || _frame.PixelWidth != pixels.Width || _frame.PixelHeight != pixels.Height;
        if (resized) _frame = new WriteableBitmap(pixels.Width, pixels.Height, 96, 96, PixelFormats.Bgra32, null);
        int byteCount = pixels.Width * pixels.Height * 4;
        byte[] upload = ApplyBackdropDim(pixels.Pixels, byteCount);
        _frame!.WritePixels(new Int32Rect(0, 0, pixels.Width, pixels.Height), upload, pixels.Width * 4, 0);
        int pad = (int)Math.Ceiling(24 * safeDpi);
        var screenBounds = new Rect(request.Left - pad, request.Top - pad, request.Width + pad * 2, request.Height + pad * 2);
        FrameGeneration++;
        Surface.BackdropScreenBounds = screenBounds;
        Surface.UseGlass = _useGlass;
        Surface.UseFrosted = _useFrosted;
        Surface.Fill = _palette.Surface;
        Surface.Backdrop = _frame;
        if (!_firstFrameReady) { _firstFrameReady = true; FirstFrameReady?.Invoke(); }
        BackdropUpdated?.Invoke();
        return true;
    }
    internal void ReleasePreparedBackdrop()
    {
        if (_disposed || _window.IsVisible) return;
        _seedGeneration++; _seedTask = null; _frame = null; _dimmedBuffer = null; Surface.Backdrop = null; _firstFrameReady = false;
        _capture.TrimIdle(dropBuffers: true);
    }
    internal void PauseForHidden()
    {
        if (_disposed || !_started) return;
        if (AdaptiveFramePacing)
        {
            SuspendCapture = true;
            if (!_busy) _capture.TrimIdle(dropBuffers: true);
            return;
        }
        _timer.Stop();
        if (!_busy) _capture.TrimIdle(dropBuffers: true);
    }
    internal void ResumeFromHidden()
    {
        if (_disposed || !_wantsGlass) return;
        if (AdaptiveFramePacing)
        {
            SuspendCapture = false;
            return;
        }
        if (_started && !_timer.IsEnabled)
        {
            _timer.Start();
            Refresh(null, EventArgs.Empty);
        }
    }

    internal DockPopupGlass(Window window, DockSettings settings, Palette palette)
    {
        _cancellation = _lifetime.Token;
        _window = window;
        ComposedPopupSurface.Attach(window,Surface);
        _palette = palette;
        ApplyMaterial(Surface, settings, palette);
        Surface.Radius = Math.Min(35, Surface.Radius);
        if (palette.ShadowEnabled)
            Surface.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = palette.ShadowBlur,
                ShadowDepth = 5, Opacity = palette.ShadowOpacity, RenderingBias = RenderingBias.Performance };
        var surfaceCache = new BitmapCache { EnableClearType = false, RenderAtScale = 1, SnapsToDevicePixels = false };
        surfaceCache.Freeze();
        Surface.CacheMode = surfaceCache;
        window.SourceInitialized += (_, _) =>
        {
            if (_disposed) return;
            var h = new WindowInteropHelper(window).Handle;
            double dpi = h != 0 ? Math.Clamp(NativeMethods.GetDpiForWindow(h) / 96d, 1.0, 2.5) : 1.0;
            if (Math.Abs(dpi - 1.0) <= .02) return;
            var dpiCache = new BitmapCache { EnableClearType = false, RenderAtScale = dpi, SnapsToDevicePixels = false };
            dpiCache.Freeze();
            Surface.CacheMode = dpiCache;
        };
        _useGlass = Surface.UseGlass;
        _useFrosted = Surface.UseFrosted;
        _wantsGlass = (_useGlass || _useFrosted) && !SystemParameters.IsRemoteSession && (_useFrosted || Surface.GlassOpacity > 0);
        if (_useGlass || _useFrosted)
        {
            Surface.UseGlass = false;
            Surface.UseFrosted = false;
            Surface.Fill = new SolidColorBrush(Color.FromArgb(220, 25, 25, 28));
        }
        _timer = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher) { Interval = TimeSpan.FromMilliseconds(32) };
        _timer.Tick += Refresh;
        _capture.FrameArrived += SignalFrameWake;
    }

    private void SignalFrameWake()
    {
        if (_disposed || SuspendCapture) return;
        long now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastWakeSignalTick) < 32) return;
        Interlocked.Exchange(ref _lastWakeSignalTick, now);
        try { if (_frameWake.CurrentCount == 0) _frameWake.Release(); }
        catch { }
    }

    internal static void ApplyMaterial(DockSurface surface, DockSettings settings, Palette palette)
    {
        bool glass = settings.Theme == DockTheme.Glass && !SystemParameters.HighContrast;
        bool frosted = settings.Theme == DockTheme.Frosted && !SystemParameters.HighContrast;
        surface.Fill = palette.Surface;
        surface.Stroke = palette.Line;
        surface.StrokeWidth = glass ? 0 : palette.BorderThickness;
        surface.Radius = palette.CornerRadius;
        surface.GlassIntensity = palette.GlassIntensity;
        surface.UseGlass = glass;
        surface.UseFrosted = frosted;
        surface.GlassDistortion = settings.GlassDistortion;
        surface.GlassHighlight = settings.GlassHighlight;
        surface.GlassHighlightWidth = settings.GlassHighlightWidth;
        surface.GlassSideDarkness = settings.GlassSideDarkness;
        double whiteTint = double.IsFinite(settings.GlassWhiteTint) ? Math.Clamp(settings.GlassWhiteTint, 0, .75) : 0;
        surface.GlassTint = whiteTint > .01 ? Math.Min(settings.GlassTint, .06) * (1 - whiteTint) : settings.GlassTint;
        surface.GlassTintColor = glass && whiteTint > .005
            ? Color.FromArgb((byte)Math.Round(whiteTint * 255), 255, 255, 255)
            : GlassTint.Resolve(settings);
        if (frosted && whiteTint > .005)
        {
            byte baseA = surface.Fill is SolidColorBrush sb ? sb.Color.A : (byte)110;
            byte a = (byte)Math.Clamp(Math.Round(Math.Max(baseA, whiteTint * 255)), 0, 225);
            var frostedWhite = new SolidColorBrush(Color.FromArgb(a, 248, 250, 255));
            frostedWhite.Freeze();
            surface.Fill = frostedWhite;
        }
        surface.GlassOpacity = settings.GlassOpacity;
        surface.GlassFrost = settings.GlassFrost;
        surface.GlassGrain = settings.GlassGrain;
        surface.InvalidateVisual();
    }

    internal double ObserveLuminance(AdaptiveGlassAppearance contrast, FrameworkElement region, double now, bool synchronize = false)
    {
        var surface = Surface;
        if ((surface.UseGlass || surface.UseFrosted) && surface.Backdrop is BitmapSource frame &&
            !surface.BackdropScreenBounds.IsEmpty && PresentationSource.FromVisual(region) is not null && region.ActualWidth > 0 && region.ActualHeight > 0)
        {
            var a = region.PointToScreen(new Point());
            var b = region.PointToScreen(new Point(region.ActualWidth, region.ActualHeight));
            var sampleRect = new Rect(a, b);
            if (surface.BackdropScreenBounds.IntersectsWith(sampleRect))
            {
                double sx = surface.BackdropScreenBounds.Width > 0 ? frame.PixelWidth / surface.BackdropScreenBounds.Width : 1;
                double sy = surface.BackdropScreenBounds.Height > 0 ? frame.PixelHeight / surface.BackdropScreenBounds.Height : 1;
                contrast.Observe(frame, new Int32Rect((int)Math.Floor((a.X - surface.BackdropScreenBounds.X) * sx),
                    (int)Math.Floor((a.Y - surface.BackdropScreenBounds.Y) * sy), Math.Max(1, (int)Math.Ceiling((b.X - a.X) * sx)),
                    Math.Max(1, (int)Math.Ceiling((b.Y - a.Y) * sy))), now, synchronize);
            }
        }
        else if (surface.Fill is SolidColorBrush fill)
            contrast.Advance((.2126 * fill.Color.R + .7152 * fill.Color.G + .0722 * fill.Color.B) / 255, .1);
        double luminance = contrast.Luminance;
        if (surface.UseGlass)
        {
            Color tint = surface.GlassTintColor;
            double alpha = tint.A / 255d;
            luminance = luminance * (1 - alpha) + (.2126 * tint.R + .7152 * tint.G + .0722 * tint.B) / 255 * alpha;
            double veil = surface.Fill is SolidColorBrush veilFill && veilFill.Color.A > 0 ? surface.EffectiveGlassTint * surface.GlassOpacity : 0;
            luminance *= 1 - veil;
        }
        else if (surface.UseFrosted && surface.Fill is SolidColorBrush frostFill && frostFill.Color.A > 0)
        {
            double alpha = frostFill.Color.A / 255d;
            double fillLum = (.2126 * frostFill.Color.R + .7152 * frostFill.Color.G + .0722 * frostFill.Color.B) / 255;
            luminance = luminance * (1 - alpha) + fillLum * alpha;
        }
        return luminance;
    }

    internal void UpdateMaterial(DockSettings settings, Palette palette)
    {
        if (_disposed) return;
        _palette = palette;
        ApplyMaterial(Surface, settings, palette);
        _useGlass = Surface.UseGlass;
        _useFrosted = Surface.UseFrosted;
        _wantsGlass = (_useGlass || _useFrosted) && !SystemParameters.IsRemoteSession && (_useFrosted || Surface.GlassOpacity > 0);
        if (!_wantsGlass) Surface.Backdrop = null;
        else if (_frame is not null) Surface.Backdrop = _frame;
        else
        {
            Surface.UseGlass = false;
            Surface.UseFrosted = false;
            Surface.Fill = new SolidColorBrush(Color.FromArgb(220, 25, 25, 28));
        }
        if (_window.IsLoaded) Start();
    }
    internal void Start()
    {
        if (!_wantsGlass || _disposed || _started) return;
        _started = true;
        if (AdaptiveFramePacing)
        {
            _capture.RetainWindowSamples = false;
            _performance.Detect(new WindowInteropHelper(_window).Handle);
            ControlMotion.RefreshRate = _performance.RefreshRate;
            _lastBackdropChange = Stopwatch.GetTimestamp();
            _ = StartAdaptive();
            return;
        }
        _timer.Start();
        Refresh(null, EventArgs.Empty);
    }

    private async Task StartAdaptive()
    {
        if (SeedFromScreenOnStart) await (_seedTask ??= SeedFromScreen());
        if (!_disposed) await CaptureLoop();
    }

    private async Task SeedFromScreen()
    {
        if (_disposed || _frame is not null) return;
        int generation = _seedGeneration;
        var handle = new WindowInteropHelper(_window).Handle;
        if (!NativeMethods.GetWindowRect(handle, out var bounds)) return;
        var request = Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
        double dpi = Math.Max(.5, NativeMethods.GetDpiForWindow(handle) / 96d);
        double scale = Math.Clamp(BackdropScale, .25, 1);
        var result = await Task.Run(() => GlassBackdropService.ReadScreen(request, dpi, scale));
        if (_disposed || generation != _seedGeneration || _frame is not null || result is not { } pixels) return;
        Present(pixels, request, dpi);
    }

    private async Task CaptureLoop()
    {
        try
        {
            while (!_disposed)
            {
                if (SuspendCapture || !_window.IsVisible || (_firstFrameReady && _window.Opacity <= 0))
                {
                    await Task.Delay(250, _cancellation);
                    continue;
                }
                long started = Stopwatch.GetTimestamp();
                if (await CaptureFrame()) _lastBackdropChange = Stopwatch.GetTimestamp();
                bool settled = Stopwatch.GetElapsedTime(_lastBackdropChange).TotalSeconds > .5;
                double period = settled ? Math.Clamp(IdleRefreshMs, 16, 200) : 1000 / Math.Clamp(_performance.RefreshRate, 60, 144);
                double remaining = period - Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                if (remaining >= 2)
                    await _frameWake.WaitAsync(TimeSpan.FromMilliseconds(remaining), _cancellation);
                else
                    await Task.Yield();
            }
        }
        catch (OperationCanceledException) when (_disposed) { }
    }

    internal void TriggerImmediateCapture()
    {
        if (_disposed || !_wantsGlass || !_started || SuspendCapture || _busy || !_window.IsVisible) return;
        _ = CaptureFrame();
    }

    private async void Refresh(object? sender, EventArgs args) => await CaptureFrame();

    private async Task<bool> CaptureFrame()
    {
        if (SuspendCapture || _busy || _disposed || !_wantsGlass || !_window.IsVisible || (_firstFrameReady && _window.Opacity <= 0)) return false;
        var handle = new WindowInteropHelper(_window).Handle;
        if (!NativeMethods.GetWindowRect(handle, out var bounds)) return false;
        var request = Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
        double dpi = Math.Max(.5, NativeMethods.GetDpiForWindow(handle) / 96d);
        _busy = true;
        try
        {
            // ReadPixels lends its buffer until the next call. The UI uploads it before releasing _busy.
            double scale = Math.Clamp(BackdropScale, .25, 1);
            var result = await Task.Run(() => _capture.ReadPixels(handle, request, dpi, scale));
            if (_disposed || result is not { } pixels) return false;
            return Present(pixels, request, dpi);
        }
        catch (Exception e)
        {
            if (!_loggedFailure) { Trace.TraceWarning($"Dock popup backdrop: {e}"); _loggedFailure = true; }
            return false;
        }
        finally
        {
            _busy = false;
            if (_disposed) _capture.Dispose();
        }
    }



    private bool Present(GlassBackdropService.PixelFrame pixels, Rectangle request, double dpi)
    {
        if (_disposed || !_wantsGlass) return false;
        if (!NativeMethods.GetWindowRect(new WindowInteropHelper(_window).Handle, out var current) ||
            current.Left != request.Left || current.Top != request.Top || current.Right != request.Right || current.Bottom != request.Bottom ||
            Math.Abs(NativeMethods.GetDpiForWindow(new WindowInteropHelper(_window).Handle) / 96d - dpi) > .001) return false;
        bool resized = _frame is null || _frame.PixelWidth != pixels.Width || _frame.PixelHeight != pixels.Height;
        if (resized) _frame = new WriteableBitmap(pixels.Width, pixels.Height, 96, 96, PixelFormats.Bgra32, null);
        if (resized || pixels.Changed)
        {
            int byteCount = pixels.Width * pixels.Height * 4;
            byte[] upload = ApplyBackdropDim(pixels.Pixels, byteCount);
            _frame!.WritePixels(new Int32Rect(0, 0, pixels.Width, pixels.Height), upload, pixels.Width * 4, 0);
        }
        int pad = (int)Math.Ceiling(24 * dpi);
        var screenBounds = new Rect(request.Left - pad, request.Top - pad, request.Width + pad * 2, request.Height + pad * 2);
        bool changed = resized || pixels.Changed || Surface.BackdropScreenBounds != screenBounds;
        if (changed)
        {
            FrameGeneration++;
            Surface.BackdropScreenBounds = screenBounds;
            Surface.UseGlass = _useGlass;
            Surface.UseFrosted = _useFrosted;
            Surface.Fill = _palette.Surface;
            Surface.Backdrop = _frame;
            if (!_firstFrameReady) { _firstFrameReady = true; FirstFrameReady?.Invoke(); }
            BackdropUpdated?.Invoke();
        }
        return resized || pixels.Changed;
    }

    private byte[] ApplyBackdropDim(byte[] source, int byteCount)
    {
        double dim = Math.Clamp(BackdropDim, 0, .85);
        if (dim <= .005 || byteCount <= 0) return source;
        if (_dimmedBuffer is null || _dimmedBuffer.Length < byteCount)
            _dimmedBuffer = new byte[byteCount];
        int keep = Math.Clamp((int)Math.Round((1.0 - dim) * 256.0), 0, 256);
        byte[] dst = _dimmedBuffer;
        for (int i = 0; i < byteCount; i += 4)
        {
            dst[i] = (byte)((source[i] * keep) >> 8);
            dst[i + 1] = (byte)((source[i + 1] * keep) >> 8);
            dst[i + 2] = (byte)((source[i + 2] * keep) >> 8);
            dst[i + 3] = source[i + 3];
        }
        return dst;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _lifetime.Cancel(); _lifetime.Dispose();
        _capture.FrameArrived -= SignalFrameWake;
        _frameWake.Dispose();
        _timer.Stop();
        _timer.Tick -= Refresh;
        Surface.Backdrop = null;
        _frame = null;
        _dimmedBuffer = null;
        BackdropUpdated = null;
        FirstFrameReady = null;
        if (!_busy) _capture.Dispose();
    }
}
