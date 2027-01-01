using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Diagnostics;
using DockForWindows.Models;
using DockForWindows.Services;
using Forms = System.Windows.Forms;

namespace DockForWindows.Views;

internal sealed class WindowPreviewStack : IDisposable
{
    private const double ShadowPad = 12;
    private readonly DockWindow _owner;
    private readonly FrameworkElement _anchor;
    private readonly DockEdge _edge;
    private readonly Action _closed;
    private readonly Window _popup;
    private readonly DockPopupGlass _glass;
    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly StackPanel _navigation = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _range = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly List<PreviewCard> _cards = new();
    private TrackedWindow[] _windows = Array.Empty<TrackedWindow>();
    private nint _handle;
    private int _index, _capacity;
    private bool _disposed;
    private long _nextResizeCheck;
    private readonly DispatcherTimer _fade = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly DispatcherTimer _fadeDeadline = new() { Interval = TimeSpan.FromMilliseconds(90) };
    private long _fadeStart;
    private byte _thumbOpacity;
    private bool _fadingIn;
    private Rect? _placementAnchor;
    internal bool IsOpen => !_disposed && _popup.IsVisible;
    internal bool PointerInside => NativeMethods.GetCursorPos(out var p) && Contains(new Point(p.X, p.Y));
    internal int SelectedIndex => _index;
    internal int WindowCount => _windows.Length;

    internal WindowPreviewStack(DockWindow owner, FrameworkElement anchor, DockEdge edge, Action closed)
    {
        _owner = owner; _anchor = anchor; _edge = edge; _closed = closed;
        var palette = owner.PreviewPalette;
        _popup = new Window { Owner = owner, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, ShowActivated = false, Topmost = true, WindowStartupLocation = WindowStartupLocation.Manual,
            AllowsTransparency = true, Opacity = 0, Left = -32000, Top = -32000, Width = 1, Height = 1, Background = Brushes.Transparent,
            Foreground = palette.Text, FontFamily = DesignSystem.TextFont, Title = LocalizedText.Get("Dock 窗口预览"), UseLayoutRounding = true };
        _glass = owner.CreatePreviewGlass(_popup);
        _glass.Surface.Radius = Math.Min(20, _glass.Surface.Radius);
        _glass.Surface.ScreenAlignedBackdrop = true;
        _glass.Surface.Effect = new System.Windows.Media.Effects.DropShadowEffect
        {
            Color = Colors.Black,
            BlurRadius = 11,
            ShadowDepth = 2.5,
            Direction = 270,
            Opacity = palette.Dark ? .32 : .20,
            RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance
        };
        _glass.Surface.Fill = palette.Surface;
        _glass.FirstFrameReady += Reveal;
        _glass.BackdropUpdated += UpdateContrast;
        _fade.Tick += FadeTick;
        _fadeDeadline.Interval = TimeSpan.FromMilliseconds(180);
        _fadeDeadline.Tick += (_, _) => Reveal();
        var cardFrame = new Grid { Margin = new Thickness(ShadowPad), ClipToBounds = false };
        cardFrame.Children.Add(_glass.Surface);
        var content = new DockPanel { Margin = new Thickness(5), LastChildFill = true };
        DockPanel.SetDock(_navigation, Dock.Bottom);
        _navigation.Children.Add(PageButton("‹", 120));
        _navigation.Children.Add(_range);
        _navigation.Children.Add(PageButton("›", -120));
        content.Children.Add(_navigation);
        content.Children.Add(_row);
        cardFrame.Children.Add(content);
        var root = new Grid { ClipToBounds = false };
        root.Children.Add(cardFrame);
        _popup.Content = root;
        _popup.MouseWheel += (_, e) => { Scroll(e.Delta); e.Handled = true; };
        _popup.SourceInitialized += (_, _) =>
        {
            var source = (HwndSource)PresentationSource.FromVisual(_popup);
            _handle = source.Handle;
            long style = (long)NativeMethods.GetWindowLongPtr(_handle, -20);
            SetWindowLongPtr(_handle, -20, new nint(style | 0x08000000 | 0x80));
            source.AddHook((nint h, int m, nint w, nint l, ref bool handled) =>
            {
                if (m != 0x0021) return 0;
                handled = true;
                return 3; // MA_NOACTIVATE
            });
        };
        _popup.Closed += (_, _) => Release();
    }

    private void UpdateContrast()
    {
        double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        foreach (var card in _cards) card.UpdateContrast(now);
    }
    private void Reveal()
    {
        if (_disposed || _popup.Opacity > 0) return;
        _fadeDeadline.Stop();
        _popup.Opacity = 1;
        _fadingIn = true;
        _fadeStart = Stopwatch.GetTimestamp();
        _fade.Start();
    }

    private void FadeTick(object? sender, EventArgs e)
    {
        double elapsed = (Stopwatch.GetTimestamp() - _fadeStart) / (double)Stopwatch.Frequency;
        double progress = _fadingIn ? Math.Clamp(elapsed / .095, 0, 1) : 1;
        if (_fadingIn)
        {
            _thumbOpacity = (byte)Math.Round(255 * (1 - Math.Pow(1 - progress, 3)));
            if (progress >= 1) { _fadingIn = false; _thumbOpacity = 255; }
        }
        bool anyPending = false, aspectDiscovered = false;
        foreach (var card in _cards)
        {
            if (card.UpdateThumbnail()) aspectDiscovered = true;
            if (card.NeedsThumbnailRetry) anyPending = true;
        }
        if (aspectDiscovered) Place();
        UpdateContrast();
        if (!_fadingIn && (!anyPending || elapsed > 1.2)) _fade.Stop();
    }

    private Button PageButton(string text, int delta)
    {
        var button = new Button { Content = text, Width = 32, Height = 24, Focusable = false, Foreground = _owner.PreviewPalette.Text,
            Background = Brushes.Transparent, BorderThickness = new Thickness(), Cursor = Cursors.Hand };
        AutomationProperties.SetName(button, delta > 0 ? LocalizedText.Get("上一页") : LocalizedText.Get("下一页"));
        button.Click += (_, _) => Scroll(delta);
        return button;
    }

    internal void Show(IReadOnlyList<TrackedWindow> windows) => Update(windows);
    internal void Update(IReadOnlyList<TrackedWindow> windows)
    {
        if (_disposed) return;
        if (_windows.Length != 0 && windows.Count == _windows.Length && windows.SequenceEqual(_windows))
        {
            if (Environment.TickCount64 < _nextResizeCheck) return;
            _nextResizeCheck = Environment.TickCount64 + 500;
            if (_windows.All(w => NativeMethods.IsWindow(w.Handle)))
            {
                Place();
                return;
            }
        }
        var oldFirst = _windows.Length == 0 ? 0 : _windows[_index].Handle;
        _windows = windows.Where(w => NativeMethods.IsWindow(w.Handle) && NativeMethods.IsWindowVisible(w.Handle)).ToArray();
        if (_windows.Length == 0) { Dispose(); return; }
        _index = Math.Max(0, Array.FindIndex(_windows, w => w.Handle == oldFirst));
        Place();
    }

    internal void Scroll(int delta)
    {
        if (_disposed || delta == 0 || _windows.Length <= _capacity) return;
        _index += delta > 0 ? -_capacity : _capacity;
        if (_index < 0) _index = (_windows.Length - 1) / _capacity * _capacity;
        if (_index >= _windows.Length) _index = 0;
        Place();
    }

    internal bool Contains(Point point) => IsOpen && PresentationSource.FromVisual(_glass.Surface) is not null &&
        ComposedPopupSurface.Contains(_popup, _glass.Surface, point);

    internal static double ImageWidth(double aspect, double imageHeight) =>
        Math.Clamp(imageHeight * Math.Max(.01, aspect), 150 * imageHeight / 124, 228 * imageHeight / 124);

    private void Place()
    {
        if (PresentationSource.FromVisual(_anchor) is null) { Dispose(); return; }
        var anchor = _placementAnchor ??= new Rect(_anchor.PointToScreen(new Point()),
            _anchor.PointToScreen(new Point(_anchor.ActualWidth, _anchor.ActualHeight)));
        var a = anchor.TopLeft;
        var b = anchor.BottomRight;
        var area = Forms.Screen.FromPoint(new System.Drawing.Point((int)((a.X+b.X)/2), (int)((a.Y+b.Y)/2))).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(_anchor);
        bool vertical = _edge is DockEdge.Left or DockEdge.Right;
        double gap = 16 * dpi.DpiScaleX, maxWidth = area.Width - 2 * gap;
        if (_edge == DockEdge.Left) maxWidth = area.Right - b.X - 2 * gap;
        if (_edge == DockEdge.Right) maxWidth = a.X - area.Left - 2 * gap;
        double maxHeight = area.Height - 2 * gap;
        double span = Math.Max(1, (vertical ? maxHeight / dpi.DpiScaleY : maxWidth / dpi.DpiScaleX) - 10);
        _capacity = Math.Max(1, (int)((span + 4) / (vertical ? 160 : 162)));
        if (_windows.Length <= _capacity) _index = 0;
        int count = Math.Min(_capacity, _windows.Length - _index);
        if (!_popup.IsVisible) _popup.Show();
        _row.Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
        while (_cards.Count < count)
        {
            var card = new PreviewCard(this);
            _cards.Add(card); _row.Children.Add(card);
        }
        while (_cards.Count > count)
        {
            var card = _cards[^1]; card.ReleaseThumbnail();
            _cards.RemoveAt(_cards.Count-1); _row.Children.Remove(card);
        }
        for (int i = 0; i < count; i++) _cards[i].Bind(_windows[_index+i]);
        double imageHeight = 124;
        double CardWidth(int i, double h) => ImageWidth(_cards[i].Aspect, h) + 8;
        double CardHeight(double h) => h + 21 + 8;
        double TotalSpan(double h) => vertical ? count * CardHeight(h) + (count - 1) * 4 :
            Enumerable.Range(0, count).Sum(i => CardWidth(i, h)) + (count - 1) * 4;
        while (imageHeight > 48 && TotalSpan(imageHeight) > span) imageHeight -= 4;
        while (count > 1 && TotalSpan(imageHeight) > span)
        {
            var card = _cards[^1]; card.ReleaseThumbnail();
            _cards.RemoveAt(_cards.Count-1); _row.Children.Remove(card); count--;
        }
        bool paged = _windows.Length > count;
        _capacity = count;
        double commonWidth = Enumerable.Range(0, count).Max(i => CardWidth(i, imageHeight));
        double contentWidth = vertical ? commonWidth : TotalSpan(imageHeight);
        double contentHeight = vertical ? TotalSpan(imageHeight) : CardHeight(imageHeight);
        int cardW = Math.Max(1, (int)Math.Round((10 + contentWidth) * dpi.DpiScaleX));
        int cardH = Math.Max(1, (int)Math.Round((10 + contentHeight + (paged ? 24 : 0)) * dpi.DpiScaleY));
        double x = _edge switch { DockEdge.Left => b.X + gap, DockEdge.Right => a.X - gap - cardW, _ => (a.X + b.X - cardW) / 2 };
        double y = _edge == DockEdge.Bottom ? a.Y - gap - cardH : _edge == DockEdge.Top ? b.Y + gap : (a.Y + b.Y - cardH) / 2;
        x = Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - cardW));
        y = Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - cardH));
        int padX = (int)Math.Round(ShadowPad * dpi.DpiScaleX);
        int padY = (int)Math.Round(ShadowPad * dpi.DpiScaleY);
        NativeMethods.SetWindowPos(_handle, -1, (int)Math.Round(x) - padX, (int)Math.Round(y) - padY, cardW + padX * 2, cardH + padY * 2, 0x10);
        _navigation.Visibility = paged ? Visibility.Visible : Visibility.Collapsed;
        _range.Text = $"{_index+1}–{_index+count} / {_windows.Length}";
        for (int i = 0; i < count; i++)
        {
            var card = _cards[i];
            card.Width = vertical ? commonWidth : CardWidth(i, imageHeight);
            card.Height = CardHeight(imageHeight);
            card.Margin = vertical ? new Thickness(0, i == 0 ? 0 : 4, 0, 0) : new Thickness(i == 0 ? 0 : 4, 0, 0, 0);
        }
        _popup.UpdateLayout();
        if (_popup.Opacity > 0 && !_fadingIn) _thumbOpacity = 255;
        bool anyPending = false;
        foreach (var card in _cards) { card.UpdateThumbnail(); if (card.NeedsThumbnailRetry) anyPending = true; }
        if (anyPending && _popup.Opacity > 0 && !_fade.IsEnabled)
        {
            _fadeStart = Stopwatch.GetTimestamp();
            _fade.Start();
        }
        if (_popup.Opacity == 0 && _glass.RequiresBackdrop && !_glass.HasBackdrop && _handle != 0 && NativeMethods.GetWindowRect(_handle, out var popRect))
        {
            double popDpi = Math.Max(.5, NativeMethods.GetDpiForWindow(_handle) / 96d);
            _glass.SeedFromScreenSync(System.Drawing.Rectangle.FromLTRB(popRect.Left, popRect.Top, popRect.Right, popRect.Bottom), popDpi);
        }
        UpdateContrast();
        _glass.Start();
        if (_popup.Opacity == 0)
        {
            if (!_glass.RequiresBackdrop || _glass.HasBackdrop) Reveal();
            else _fadeDeadline.Start();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        Release();
        _popup.Close();
    }

    private void Release()
    {
        if (_disposed) return;
        _disposed = true;
        _fade.Stop();
        _fadeDeadline.Stop();
        foreach (var card in _cards) card.ReleaseThumbnail();
        _glass.Dispose();
        _cards.Clear();
        _closed();
    }

    private sealed class PreviewCard : Grid
    {
        private readonly WindowPreviewStack _stack;
        private readonly TextBlock _title = new() { FontSize = 11, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4,0,0,0) };
        private readonly TextBlock _fallback = new() { Text = LocalizedText.Get("无法获取预览 · 点击切换窗口"), FontSize = 11, Opacity = .78, TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        private readonly StackPanel _minimizedHint = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        private readonly Image _snapshotImage = new() { Stretch = Stretch.Uniform, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        private readonly Grid _picture = new();
        private readonly Button _close;
        private readonly SquircleBorder _highlight;
        private readonly SolidColorBrush _hover;
        private readonly SolidColorBrush _ink;
        private readonly AdaptiveGlassAppearance _contrast = new();
        private bool? _lightInk;
        private TrackedWindow? _window, _pressed;
        private nint _thumbnail;
        private NativeMethods.WindowRect _lastDestination;
        private NativeMethods.WindowRect _lastSource;
        private NativeMethods.WindowRect _source;
        private System.Drawing.Size _lastSourceSize;
        private double _snapshotAspect;
        private byte _lastOpacity;
        private bool _lastMinimized;
        internal bool NeedsThumbnailRetry => _window is not null && _fallback.Visibility == Visibility.Visible;
        internal double Aspect => _source.Bottom > _source.Top && _source.Right > _source.Left
            ? (double)(_source.Right - _source.Left) / (_source.Bottom - _source.Top)
            : (_snapshotAspect > .1 ? _snapshotAspect : 16d / 9);

        internal PreviewCard(WindowPreviewStack stack)
        {
            _stack = stack;
            var palette = stack._owner.PreviewPalette;
            Background = Brushes.Transparent;
            Cursor = Cursors.Hand;
            _ink = new SolidColorBrush(((SolidColorBrush)palette.Text).Color);
            _title.Foreground = _fallback.Foreground = _ink;
            _hover = new SolidColorBrush(_ink.Color) { Opacity = .14 };
            _highlight = new SquircleBorder { Background = Brushes.Transparent, IsHitTestVisible = false };
            Children.Add(_highlight);
            SizeChanged += (_, _) => _highlight.CornerRadius = new CornerRadius(Math.Max(6, Math.Min(ActualWidth, ActualHeight)*stack._glass.Surface.Radius/200-4));
            var body = new Grid { Margin = new Thickness(4) };
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(21) });
            body.RowDefinitions.Add(new RowDefinition());
            var header = new DockPanel();
            var icon = new Image { Source = (stack._anchor as DockTile)?.Item.Icon, Width = 15, Height = 15, Stretch = Stretch.Uniform };
            DockPanel.SetDock(icon,Dock.Left);
            _close = new Button { Content = "×", FontSize = 14, Width = 22, Height = 22, Padding = new Thickness(0),
                Foreground = _ink, Background = _hover, BorderThickness = new Thickness(), Visibility = Visibility.Hidden,
                Focusable = false, ToolTip = LocalizedText.Get("关闭窗口") };
            var chrome = new FrameworkElementFactory(typeof(Border));
            chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
            chrome.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding(nameof(Button.Background)) { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            chrome.AppendChild(presenter);
            _close.Template = new ControlTemplate(typeof(Button)) { VisualTree = chrome };
            AutomationProperties.SetName(_close, LocalizedText.Get("关闭窗口"));
            _close.Click += (_, e) => { if (_window is {} w) stack._owner.CloseTrackedWindow(w); e.Handled = true; };
            DockPanel.SetDock(_close, Dock.Right);
            header.Children.Add(icon); header.Children.Add(_close); header.Children.Add(_title);
            body.Children.Add(header);
            RenderOptions.SetBitmapScalingMode(_snapshotImage, BitmapScalingMode.HighQuality);
            _minimizedHint.Children.Add(new Image { Source = (stack._anchor as DockTile)?.Item.Icon, Width = 34, Height = 34, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, Opacity = .88 });
            _minimizedHint.Children.Add(new TextBlock { Text = LocalizedText.Get("已最小化 · 点击恢复"), Foreground = _ink, FontSize = 11, Opacity = .76, Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Center });
            _picture.Children.Add(_minimizedHint);
            _picture.Children.Add(_snapshotImage);
            _picture.Children.Add(_fallback);
            Grid.SetRow(_picture, 1); body.Children.Add(_picture);
            Children.Add(body);
            MouseEnter += (_, _) => { _highlight.Background = _hover; _close.Visibility = Visibility.Visible; };
            MouseLeave += (_, _) => { _highlight.Background = Brushes.Transparent; _close.Visibility = Visibility.Hidden; _pressed = null; };
            MouseLeftButtonDown += (_, e) => { _pressed = _window; e.Handled = true; };
            MouseLeftButtonUp += (_, e) =>
            {
                if (_pressed is {} w && _window?.Handle == w.Handle) { stack.Dispose(); stack._owner.ActivateTrackedWindow(w); }
                _pressed = null; e.Handled = true;
            };
        }

        internal void UpdateContrast(double now)
        {
            if (SystemParameters.HighContrast)
            {
                _ink.Color = SystemColors.WindowTextColor;
                return;
            }
            double luminance = _stack._glass.ObserveLuminance(_contrast, _title, now);
            bool light = AdaptiveGlassAppearance.LightIndicator(luminance, _lightInk);
            _lightInk = light;
            _ink.Color = light ? Colors.White : Colors.Black;
            _hover.Color = _ink.Color;
        }
        private static NativeMethods.WindowRect ComputeSource(nint windowHandle, System.Drawing.Size size)
        {
            if (windowHandle == 0 || NativeMethods.IsIconic(windowHandle))
                return new NativeMethods.WindowRect { Right = size.Width, Bottom = size.Height };
            if (NativeMethods.GetWindowRect(windowHandle, out var bounds) &&
                DwmGetWindowAttribute(windowHandle, 9, out var frame, Marshal.SizeOf<NativeMethods.WindowRect>()) >= 0)
                return ResolveSourceCrop(size, bounds, frame, false);
            return new NativeMethods.WindowRect { Right = size.Width, Bottom = size.Height };
        }
        internal void Bind(TrackedWindow window)
        {
            if (_window?.Handle != window.Handle)
            {
                ReleaseThumbnail();
                if (_stack._handle != 0 && DwmRegisterThumbnail(_stack._handle, window.Handle, out _thumbnail) < 0) _thumbnail = 0;
            }
            _source = default;
            _lastSourceSize = default;
            _snapshotAspect = 0;
            if (WindowSnapshotCache.TryGet(window.Handle, out var cachedImg, out double cachedAspect) && cachedImg is not null)
            {
                _snapshotImage.Source = cachedImg;
                _snapshotImage.Visibility = Visibility.Visible;
                _snapshotAspect = cachedAspect;
            }
            else
            {
                _snapshotImage.Source = null;
                _snapshotImage.Visibility = Visibility.Collapsed;
                if (!NativeMethods.IsIconic(window.Handle))
                    _ = LoadLiveSnapshotAsync(window.Handle);
            }
            if (_thumbnail != 0 && DwmQueryThumbnailSourceSize(_thumbnail, out var size) >= 0 && size.Width > 0 && size.Height > 0)
            {
                _lastSourceSize = size;
                _source = ComputeSource(window.Handle, size);
            }
            _window = window;
            _title.Text = window.Title;
            _title.ToolTip = window.Title;
            AutomationProperties.SetName(this, window.Title);
        }

        private async System.Threading.Tasks.Task LoadLiveSnapshotAsync(nint hwnd)
        {
            var captured = await WindowSnapshotCache.CaptureAsync(hwnd);
            if (captured is null || _stack._disposed || _window?.Handle != hwnd) return;
            await Dispatcher.InvokeAsync(() =>
            {
                if (_stack._disposed || _window?.Handle != hwnd) return;
                _snapshotImage.Source = captured;
                _snapshotImage.Visibility = Visibility.Visible;
                _minimizedHint.Visibility = Visibility.Collapsed;
            });
        }

        internal bool UpdateThumbnail()
        {
            if (_thumbnail == 0 && _window is not null && _stack._handle != 0 && NativeMethods.IsWindow(_window.Handle))
            {
                if (DwmRegisterThumbnail(_stack._handle, _window.Handle, out _thumbnail) < 0) _thumbnail = 0;
            }
            bool minimized = _window is not null && NativeMethods.IsIconic(_window.Handle);
            bool hasSnapshot = _snapshotImage.Source is not null;
            _minimizedHint.Visibility = minimized && !hasSnapshot ? Visibility.Visible : Visibility.Collapsed;
            if (_thumbnail == 0 || _window is null || _picture.ActualWidth <= 0 || _picture.ActualHeight <= 0 ||
                DwmQueryThumbnailSourceSize(_thumbnail, out var source) < 0 || source.Width <= 0 || source.Height <= 0)
            {
                _fallback.Visibility = hasSnapshot || minimized ? Visibility.Collapsed : Visibility.Visible;
                return false;
            }
            bool hadSource = _source.Right > _source.Left && _source.Bottom > _source.Top;
            if (!hadSource || _lastSourceSize != source)
            {
                _lastSourceSize = source;
                _source = ComputeSource(_window.Handle, source);
            }
            int sourceWidth = _source.Right - _source.Left, sourceHeight = _source.Bottom - _source.Top;
            if (sourceWidth <= 0 || sourceHeight <= 0)
            {
                _fallback.Visibility = hasSnapshot || minimized ? Visibility.Collapsed : Visibility.Visible;
                return false;
            }
            var dpi = VisualTreeHelper.GetDpi(_picture);
            var origin = _picture.TranslatePoint(new Point(), _stack._popup);
            double bw = _picture.ActualWidth*dpi.DpiScaleX, bh = _picture.ActualHeight*dpi.DpiScaleY;
            double scale = Math.Min(bw/Math.Max(1,sourceWidth), bh/Math.Max(1,sourceHeight));
            int width = Math.Max(1,(int)Math.Round(sourceWidth*scale)), height = Math.Max(1,(int)Math.Round(sourceHeight*scale));
            int x = (int)Math.Round(origin.X*dpi.DpiScaleX + (bw-width)/2), y = (int)Math.Round(origin.Y*dpi.DpiScaleY + (bh-height)/2);
            var dest = new NativeMethods.WindowRect { Left=x, Top=y, Right=x+width, Bottom=y+height };
            byte opacity = _stack._popup.Opacity > 0 && !_stack._fadingIn ? (byte)255 : _stack._thumbOpacity;
            if (_fallback.Visibility == Visibility.Collapsed && _lastDestination.Equals(dest) && _lastSource.Equals(_source) && _lastOpacity == opacity && _lastMinimized == minimized) return false;
            // Minimized iconic thumbnails in Windows 11 can render blank when RECTSOURCE/CLIENTONLY flags are forced.
            uint flags = minimized ? (1u | 4u | 8u) : (1u | 2u | 4u | 8u | 16u);
            var properties = new ThumbnailProperties { Flags=flags, Destination=dest, Source=_source, Opacity=opacity, Visible=true };
            bool updated = DwmUpdateThumbnailProperties(_thumbnail, ref properties) >= 0;
            _fallback.Visibility = updated || hasSnapshot || minimized ? Visibility.Collapsed : Visibility.Visible;
            _lastDestination = dest; _lastSource = _source; _lastOpacity = opacity; _lastMinimized = minimized;
            return !hadSource;
        }

        internal void ReleaseThumbnail()
        {
            if (_thumbnail != 0) DwmUnregisterThumbnail(_thumbnail);
            _thumbnail = 0;
            _source = default;
            _lastSource = default;
            _lastDestination = default;
            _lastSourceSize = default;
            _snapshotAspect = 0;
            _snapshotImage.Source = null;
            _snapshotImage.Visibility = Visibility.Collapsed;
            _minimizedHint.Visibility = Visibility.Collapsed;
            _lastOpacity = 0;
            _lastMinimized = false;
            _fallback.Visibility = Visibility.Visible;
        }
    }

    internal static NativeMethods.WindowRect ResolveSourceCrop(System.Drawing.Size size, NativeMethods.WindowRect bounds, NativeMethods.WindowRect frame, bool minimized)
    {
        var full = new NativeMethods.WindowRect { Right = size.Width, Bottom = size.Height };
        if (minimized || size.Width <= 0 || size.Height <= 0 ||
            bounds.Left <= -16000 || bounds.Top <= -16000 ||
            bounds.Right <= bounds.Left || bounds.Bottom <= bounds.Top)
            return full;
        double sx = (double)size.Width / (bounds.Right - bounds.Left), sy = (double)size.Height / (bounds.Bottom - bounds.Top);
        var crop = new NativeMethods.WindowRect
        {
            Left = Math.Clamp((int)Math.Round((frame.Left - bounds.Left) * sx), 0, size.Width),
            Top = Math.Clamp((int)Math.Round((frame.Top - bounds.Top) * sy), 0, size.Height),
            Right = Math.Clamp((int)Math.Round((frame.Right - bounds.Left) * sx), 0, size.Width),
            Bottom = Math.Clamp((int)Math.Round((frame.Bottom - bounds.Top) * sy), 0, size.Height)
        };
        if ((crop.Right - crop.Left) * 2 >= size.Width && (crop.Bottom - crop.Top) * 2 >= size.Height) return crop;
        return full;
    }

    [StructLayout(LayoutKind.Sequential)] private struct ThumbnailProperties
    {
        public uint Flags;
        public NativeMethods.WindowRect Destination, Source;
        public byte Opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool Visible;
        [MarshalAs(UnmanagedType.Bool)] public bool ClientOnly;
    }
    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(nint destination, nint source, out nint thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(nint thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(nint thumbnail, out System.Drawing.Size size);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(nint thumbnail, ref ThumbnailProperties properties);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out NativeMethods.WindowRect value, int size);
    [DllImport("user32.dll", EntryPoint="SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
}
