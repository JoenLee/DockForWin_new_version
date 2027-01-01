using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DockForWindows.Services;
using DockForWindows.Models;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Threading;

namespace DockForWindows.Views;

// The drawer is a view over desktop paths. A hidden attribute controls Explorer's icon visibility;
// neither the file nor its parent directory is moved or copied.
internal sealed class DesktopDrawerWindow : Window
{
    private sealed class DrawerState
    {
        public bool Initialized { get; set; }
        public List<string> Paths { get; set; } = new();
        public Dictionary<string, FileAttributes> OriginalAttributes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public double Width { get; set; } = 480;
        public double Height { get; set; } = 430;
    }

    [DllImport("user32.dll")] private static extern nint WindowFromPoint(NativeMethods.Point point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetExtendedStyle(nint window, nint styleIndex, nint value);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern void SHChangeNotify(uint eventId, uint flags, string path, nint reserved);
    private CancellationTokenSource _iconLoads = new();
    private readonly FrameworkElement _anchor;
    private readonly DockEdge _edge;
    private readonly DockWindow _owner;
    private readonly IconService _icons;
    private readonly string _desktop = DesktopDrawerAttributes.UserDesktop;
    private readonly string _publicDesktop = DesktopDrawerAttributes.PublicDesktop;
    private readonly string _statePath;
    private readonly HashSet<string> _paths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FileAttributes> _originalAttributes = new(StringComparer.OrdinalIgnoreCase);
    private readonly StackPanel _items = new() { Margin = new Thickness(10, 12, 10, 28) };
    private readonly TextBox _fileSearch = new();
    private readonly SolidColorBrush _ink = new(Colors.White);
    private readonly SolidColorBrush _secondaryInk = new(Color.FromArgb(195, 255, 255, 255));
    private readonly SolidColorBrush _searchFill = new(Color.FromArgb(58, 255, 255, 255));
    private readonly SolidColorBrush _selectionFill = new(Color.FromArgb(75, 255, 255, 255));
    private readonly SolidColorBrush _marqueeStroke = new(Colors.White);
    private readonly SolidColorBrush _marqueeFill = new(Color.FromArgb(40, 255, 255, 255));
    private readonly AdaptiveGlassAppearance _contrast = new();
    private bool? _lightInk;
    private Window? _scrim;
    private System.Windows.Forms.Screen _screen = System.Windows.Forms.Screen.PrimaryScreen!;
    private readonly TextBlock _status = new() { Margin = new Thickness(18, 0, 18, 12) };
    private readonly TextBlock _title = new() { FontSize = 16,
        FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(20, 17, 20, 12) };
    private readonly DockPopupGlass _glass;
    private readonly ListScrollMotion _scrollMotion;
    private readonly ScrollViewer _fileViewport;
    private readonly double _cornerRadius;
    private readonly Grid _panel = new() { Background = Brushes.Transparent,
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly Dictionary<string, ImageSource?> _iconCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<UIElement, Point> _itemPositions = new();
    private readonly HashSet<string> _selection = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, StackPanel> _tiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<StackPanel> _entranceTiles = new();
    private readonly Canvas _marqueeLayer = new() { IsHitTestVisible = false };
    private readonly System.Windows.Shapes.Rectangle _marquee = new() { Visibility = Visibility.Collapsed,
        StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 3, 3 } };
    private Point _selectionStart;
    private readonly HashSet<string> _marqueeBaseSelection = new(StringComparer.OrdinalIgnoreCase);
    private bool _selecting;
    private StackPanel? _pressedTile;
    private Point _tileOrigin;
    private bool _tileSelectOnly, _tileDragging;
    private Popup? _dragGhost;
    private int _transfers;
    private readonly HashSet<string> _arriving = new(StringComparer.OrdinalIgnoreCase);
    private readonly ScaleTransform _scale = new(.94, .94);
    private readonly TranslateTransform _shift = new(0, 18);
    private readonly FileSystemWatcher _watcher;
    private readonly FileSystemWatcher? _publicWatcher;
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private OutsideClickWatcher? _outside;
    private readonly Border _resizeGrip = new() { Width = 36, Height = 36, Background = Brushes.Transparent,
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        Cursor = Cursors.SizeNWSE, Margin = new Thickness(2) };
    private bool _sizing;
    private bool _resizeAnimating;
    private long _resizeTick;
    private double _targetWidth, _targetHeight, _widthVelocity, _heightVelocity;
    private Point _resizePointer;
    private int _resizeRight, _resizeLeft;
    private double _resizeStartWidth;
    private bool _closed;
    private bool _prepared, _preparing, _interactive;
    private bool _contentsPrepared;
    private bool _initialized;
    private bool _revealed;
    private bool _entrancePlayed;
    private bool _gripGeometryReady;
    private DispatcherTimer? _revealFallback;
    private static readonly (double Width, double Height)[] Sizes = [(240, 720), (440, 720), (640, 720), (840, 720)];
    internal bool IsExpanded { get; private set; }

    internal DesktopDrawerWindow(DockWindow owner, FrameworkElement anchor, string dataDirectory, IconService icons)
    {
        Owner = owner; _owner = owner; _edge = owner.CurrentDockEdge; _anchor = anchor; _icons = icons; _statePath = Path.Combine(dataDirectory, "desktop-drawer.json");
        FontFamily = DesignSystem.TextFont;
        _panel.Width = 440; _panel.Height = 720;
        try
        {
            var saved = JsonSerializer.Deserialize<DrawerState>(File.ReadAllText(_statePath));
            if (saved is not null)
            {
                var size = NearestSize(saved.Width); _panel.Width = size.Width;
                if (saved.Initialized) foreach (string path in saved.Paths) _paths.Add(path);
            }
        }
        catch (Exception) { }
        Title = LocalizedText.Get("桌面抽屉"); WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false;
        Topmost = true; Opacity = 0; WindowStartupLocation = WindowStartupLocation.Manual;
        _glass = owner.CreatePreviewGlass(this);
        _glass.Surface.Radius = Math.Min(16, _glass.Surface.Radius);
        _cornerRadius = Sizes.Max(size => Math.Min(size.Width, size.Height)) * _glass.Surface.Radius / 200;
        _glass.Surface.CornerExponent = 3 - Math.Pow(_glass.Surface.Radius / 100, 8);
        _glass.AdaptiveFramePacing = true;
        _glass.SeedFromScreenOnStart = true;
        _glass.BackdropScale = .5;
        _glass.BackdropDim = 148.0 / 255.0;
        _glass.Surface.FusedOptics = true;
        _glass.Surface.ScreenAlignedBackdrop = true;
        UpdateResizeGrip();
        _glass.Surface.Effect = null;
        var root = new Grid();
        _panel.Children.Add(_glass.Surface);
        var body = new DockPanel();
        body.RenderTransformOrigin = _edge switch { DockEdge.Left => new Point(0, .5), DockEdge.Right => new Point(1, .5), DockEdge.Top => new Point(.5, 0), _ => new Point(.5, 1) };
        _shift.X = _edge == DockEdge.Left ? -18 : _edge == DockEdge.Right ? 18 : 0;
        _shift.Y = _edge == DockEdge.Bottom ? 18 : _edge == DockEdge.Top ? -18 : 0;
        if (_edge == DockEdge.Top) _panel.VerticalAlignment = VerticalAlignment.Top;
        if (_edge == DockEdge.Left)
        {
            _panel.HorizontalAlignment = HorizontalAlignment.Left;
            _resizeGrip.HorizontalAlignment = HorizontalAlignment.Right;
            _resizeGrip.RenderTransformOrigin = new Point(.5, .5);
            _resizeGrip.RenderTransform = new ScaleTransform(-1, 1);
        }
        var motion = new TransformGroup(); motion.Children.Add(_scale); motion.Children.Add(_shift); body.RenderTransform = motion;
        _status.Foreground = _ink;
        _title.Foreground = _ink;
        _marquee.Stroke = _marqueeStroke;
        _marquee.Fill = _marqueeFill;
        _title.Text = LocalizedText.Get("桌面抽屉");
        DockPanel.SetDock(_title, Dock.Top); body.Children.Add(_title);
        _fileSearch.Background = Brushes.Transparent; _fileSearch.BorderThickness = new Thickness();
        _fileSearch.Foreground = _fileSearch.CaretBrush = _ink; _fileSearch.FontSize = 12;
        _fileSearch.VerticalContentAlignment = VerticalAlignment.Center; _fileSearch.Padding = new Thickness();
        AutomationProperties.SetAutomationId(_fileSearch, "drawer-file-search");
        AutomationProperties.SetName(_fileSearch, LocalizedText.Get("搜索文件名或后缀"));
        var searchField = new Grid();
        var searchHint = new TextBlock { Text = LocalizedText.Get("搜索文件名或后缀"), Foreground = _secondaryInk,
            IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        searchField.Children.Add(_fileSearch); searchField.Children.Add(searchHint);
        var searchRow = new DockPanel();
        var searchIcon = new TextBlock { Text = "\uE721", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            Foreground = _secondaryInk, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        DockPanel.SetDock(searchIcon, Dock.Left); searchRow.Children.Add(searchIcon); searchRow.Children.Add(searchField);
        var searchBar = new Border { Height = 32, MaxWidth = 320, HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = _searchFill, CornerRadius = new CornerRadius(16),
            Padding = new Thickness(12, 2, 12, 2), Margin = new Thickness(18, 0, 18, 8), Child = searchRow };
        DockPanel.SetDock(searchBar, Dock.Top); body.Children.Add(searchBar);
        var scroll = new ScrollViewer { Content = _items, Background = Brushes.Transparent, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(8, 0, 8, 18),
            OpacityMask = new LinearGradientBrush(new GradientStopCollection {
                new(Colors.Transparent, 0), new(Colors.Black, .045), new(Colors.Black, .93),
                new(Colors.Transparent, 1) }, new Point(0, 0), new Point(0, 1)) };
        var overscroll = new TranslateTransform();
        _fileViewport = scroll;
        _fileSearch.TextChanged += (_, _) =>
        {
            searchHint.Visibility = _fileSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!_initialized || _closed) return;
            FinishMarquee(); _selection.Clear(); _fileViewport.ScrollToTop(); Reload();
        };

        _items.RenderTransform = overscroll;
        _scrollMotion = new ListScrollMotion(scroll, overscroll);
        scroll.PreviewMouseWheel += (_, e) => { if (_selecting) { e.Handled = true; return; } if (e.Delta != 0) { _scrollMotion.Scroll(e.Delta); e.Handled = true; } };
        body.Children.Add(scroll);
        _panel.Children.Add(body); root.Children.Add(_panel); Content = root;
        _marqueeLayer.Children.Add(_marquee); _panel.Children.Add(_marqueeLayer);
        _fileViewport.PreviewMouseLeftButtonDown += BeginMarquee;
        _fileViewport.PreviewMouseMove += MoveMarquee;
        _fileViewport.PreviewMouseLeftButtonUp += EndMarquee;
        _fileViewport.LostMouseCapture += (_, _) => { if (Mouse.Captured != _fileViewport) FinishMarquee(); };
        _items.LayoutUpdated += AnimateItemReflow;
        _resizeGrip.Child = new System.Windows.Shapes.Path
        {
            Stroke = _ink, Opacity = .35,
            StrokeThickness = 4.5, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round, IsHitTestVisible = false
        };
        UpdateResizeGrip();
        _panel.Children.Add(_resizeGrip);
        _resizeGrip.PreviewMouseLeftButtonDown += BeginResize;
        _resizeGrip.PreviewMouseMove += ResizeMove;
        _resizeGrip.PreviewMouseLeftButtonUp += EndResize;
        _resizeGrip.LostMouseCapture += (_, _) => { if (_sizing) EndResize(null, null!); };
        AllowDrop = true;
        DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        Drop += OnDrop;
        _refresh.Tick += (_, _) => { _refresh.Stop(); if (!_closed) Reload(); };
        _watcher = new FileSystemWatcher(_desktop) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Attributes,
            EnableRaisingEvents = false };
        _watcher.Changed += Changed; _watcher.Created += Changed; _watcher.Deleted += Changed; _watcher.Renamed += Changed;
        if (!string.IsNullOrEmpty(_publicDesktop) && !_publicDesktop.Equals(_desktop, StringComparison.OrdinalIgnoreCase) && Directory.Exists(_publicDesktop))
        {
            try
            {
                _publicWatcher = new FileSystemWatcher(_publicDesktop) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Attributes,
                    EnableRaisingEvents = false };
                _publicWatcher.Changed += Changed; _publicWatcher.Created += Changed; _publicWatcher.Deleted += Changed; _publicWatcher.Renamed += Changed;
            }
            catch (Exception) { _publicWatcher?.Dispose(); _publicWatcher = null; }
        }
        SourceInitialized += (_, _) =>
        {
            Position();
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(HitTest);
        };
        Activated += (_, _) => PositionScrim();
        _glass.FirstFrameReady += () => { UpdateInkContrast(synchronize: true); Reveal(); };
        _glass.BackdropUpdated += () => UpdateInkContrast(synchronize: false);
        UpdateInkContrast(synchronize: true);
        Loaded += (_, _) =>
        {
            StartOpen();
            if (_interactive && (_glass.HasBackdrop || !_glass.RequiresBackdrop)) Reveal();
        };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { if (_fileSearch.Text.Length > 0) _fileSearch.Clear(); else SetOpen(false); e.Handled = true; } };
        Closed += (_, _) => { CloseScrim(); FinishMarquee(); _scrollMotion.Stop(); _closed = true; _iconLoads.Cancel(); _iconLoads.Dispose(); _revealFallback?.Stop(); _outside?.Dispose(); StopResize(); _refresh.Stop(); _watcher.Dispose(); _publicWatcher?.Dispose(); _iconCache.Clear(); _tiles.Clear(); _entranceTiles.Clear(); _items.Children.Clear(); _glass.Dispose(); };
    }

    private static (double Width, double Height) NearestSize(double width) =>
        Sizes.MinBy(size => Math.Abs(size.Width - width));

    private void EnsureOutsideWatcher()
    {
        if (_outside is not null || _closed) return;
        _outside = new OutsideClickWatcher(Dispatcher, point =>
        {
            if (!_closed && !_sizing && _transfers == 0 && IsExpanded && !_owner.DrawerOrbContains(point) && !PanelContains(point)) SetOpen(false);
        });
    }

    private void StartOpen()
    {
        if (_closed || _preparing || !IsVisible || _interactive) return;
        _interactive = true; IsExpanded = true; _owner.SetDrawerArrow(true); _watcher.EnableRaisingEvents = true;
        if (_publicWatcher is not null) _publicWatcher.EnableRaisingEvents = true;
        if (_contentsPrepared && _tiles.Count > 0 && _iconCache.Count < _tiles.Count) Reload();
        _revealFallback = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(220) };
        _revealFallback.Tick += (_, _) => Reveal();
        _glass.Start();
        if (_glass.HasBackdrop || !_glass.RequiresBackdrop) Reveal();
        if (!_revealed) _revealFallback.Start();
        EnsureOutsideWatcher();
    }
    internal void Open()
    {
        if (_closed) return;
        if (IsVisible)
        {
            if (!IsExpanded) SetOpen(true);
            return;
        }
        var handle = new WindowInteropHelper(this).EnsureHandle();
        Position();
        if (!_contentsPrepared)
        {
            Reload();
            _contentsPrepared = true;
            _watcher.EnableRaisingEvents = true;
            if (_publicWatcher is not null) _publicWatcher.EnableRaisingEvents = true;
        }
        if (_glass.RequiresBackdrop && !_glass.HasBackdrop && NativeMethods.GetWindowRect(handle, out var rect))
        {
            double dpi = Math.Max(.5, NativeMethods.GetDpiForWindow(handle) / 96d);
            _glass.SeedFromScreenSync(System.Drawing.Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom), dpi);
        }
        Show(); StartOpen();
    }

    private void Reveal()
    {
        if (_closed || _revealed || !IsLoaded || !IsVisible || _preparing) return;
        _revealed = true;
        _revealFallback?.Stop();
        UpdateInkContrast(synchronize: true);
        SetOpen(true);
        AnimateEntrance();
    }

    private void UpdateInkContrast(bool synchronize)
    {
        if (_closed) return;
        if (SystemParameters.HighContrast)
        {
            _ink.BeginAnimation(SolidColorBrush.ColorProperty, null); _ink.Color = SystemColors.WindowTextColor;
            _secondaryInk.BeginAnimation(SolidColorBrush.ColorProperty, null); _secondaryInk.Color = SystemColors.WindowTextColor;
            return;
        }
        double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        double luminance = _glass.ObserveLuminance(_contrast, _glass.Surface, now, synchronize);
        bool light = AdaptiveGlassAppearance.LightIndicator(luminance, _lightInk);
        if (_lightInk == light && !synchronize) return;
        _lightInk = light;
        var inkTarget = light ? Colors.White : Color.FromRgb(20, 22, 26);
        var secondaryTarget = light ? Color.FromArgb(195, 255, 255, 255) : Color.FromArgb(170, 20, 22, 26);
        var searchTarget = light ? Color.FromArgb(58, 255, 255, 255) : Color.FromArgb(26, 0, 0, 0);
        var selectionTarget = light ? Color.FromArgb(75, 255, 255, 255) : Color.FromArgb(38, 0, 0, 0);
        var marqueeStrokeTarget = light ? Colors.White : Color.FromRgb(40, 44, 52);
        var marqueeFillTarget = light ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(30, 0, 0, 0);
        void Apply(SolidColorBrush brush, Color target)
        {
            if (synchronize || _owner.PreviewPalette.ReducedMotion)
            {
                brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
                brush.Color = target;
            }
            else
            {
                brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(target, TimeSpan.FromMilliseconds(220))
                {
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                });
            }
        }
        Apply(_ink, inkTarget);
        Apply(_secondaryInk, secondaryTarget);
        Apply(_searchFill, searchTarget);
        Apply(_selectionFill, selectionTarget);
        Apply(_marqueeStroke, marqueeStrokeTarget);
        Apply(_marqueeFill, marqueeFillTarget);
    }

    private void AnimateEntrance()
    {
        if (_entrancePlayed || !_revealed || _entranceTiles.Count == 0) return;
        _entrancePlayed = true;
        for (int i = 0; i < _entranceTiles.Count; i++)
        {
            var tile = _entranceTiles[i];
            double delay = Math.Min(.18, (i / Math.Max(1, (int)Math.Round(_panel.Width / 100))) * .028);
            ControlMotion.To(tile, OpacityProperty, 1, speed: 1.75, delay: delay);
            if (tile.RenderTransform is TranslateTransform shift)
                ControlMotion.To(shift, TranslateTransform.YProperty, 0, speed: 1.55, delay: delay, damping: .72);
        }
    }

    private bool PanelContains(Point point)
    {
        if (PresentationSource.FromVisual(_panel) is null) return false;
        var a = _panel.PointToScreen(new Point());
        var b = _panel.PointToScreen(new Point(_panel.ActualWidth, _panel.ActualHeight));
        return point.X >= a.X && point.X < b.X && point.Y >= a.Y && point.Y < b.Y;
    }

    private nint HitTest(nint hwnd, int message, nint w, nint l, ref bool handled)
    {
        if (message != 0x84 || _sizing || !IsExpanded || PresentationSource.FromVisual(_panel) is null) return 0;
        long packed = l.ToInt64();
        var point = new Point((short)(packed & 0xFFFF), (short)((packed >> 16) & 0xFFFF));
        if (PanelContains(point)) return 0;
        handled = true;
        return new nint(-1); // HTTRANSPARENT: the fixed host does not block the desktop around the panel.
    }

    private void EnsureScrim()
    {
        if (_scrim is not null || _closed) return;
        var scrim = new Window
        {
            Owner = Owner,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true,
            Background = new SolidColorBrush(Color.FromArgb(148, 0, 0, 0)), ShowInTaskbar = false,
            ShowActivated = false, Topmost = true, Opacity = 0, IsHitTestVisible = false,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        scrim.SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(scrim).Handle;
            long style = (long)NativeMethods.GetWindowLongPtr(h, -20);
            SetExtendedStyle(h, new nint(-20), new nint(style | 0x08000000 | 0x80 | 0x20));
            _glass.ExcludedWindows = new HashSet<nint> { h };
            HwndSource.FromHwnd(h)?.AddHook((nint hwnd, int msg, nint w, nint l, ref bool handled) =>
            {
                if (msg != 0x84) return 0;
                handled = true;
                return new nint(-1);
            });
        };
        _scrim = scrim;
        scrim.Show();
        PositionScrim();
    }

    private void PositionScrim()
    {
        if (_scrim is null || !_scrim.IsVisible) return;
        var handle = new WindowInteropHelper(_scrim).Handle;
        if (handle == 0) return;
        // Promote DesktopDrawerWindow to TOPMOST first, then insert _scrim strictly BELOW it
        // so _scrim never momentarily jumps above the drawer and flashes dark over it.
        var bounds = _screen.Bounds;
        var self = new WindowInteropHelper(this).Handle;
        if (self != 0)
        {
            NativeMethods.SetWindowPos(self, new nint(-1), 0, 0, 0, 0, 0x0213);
            NativeMethods.SetWindowPos(handle, self, bounds.Left, bounds.Top, bounds.Width, bounds.Height, 0x0210);
        }
        else
        {
            NativeMethods.SetWindowPos(handle, new nint(-1), bounds.Left, bounds.Top, bounds.Width, bounds.Height, 0x0210);
        }
    }

    private void CloseScrim()
    {
        _glass.ExcludedWindows = null;
        if (_scrim is null) return;
        var scrim = _scrim; _scrim = null;
        ControlMotion.Stop(scrim, OpacityProperty, 0);
        try { scrim.Close(); } catch { }
    }

    internal void SetOpen(bool expanded)
    {
        if (_closed) return;
        if (!expanded)
        {
            _scrollMotion.Stop();
            _outside?.Dispose(); _outside = null;
            ComposedPopupSurface.SetClickThrough(this, true);
        }
        else
        {
            ComposedPopupSurface.SetClickThrough(this, false);
            EnsureOutsideWatcher();
        }
        IsExpanded = expanded;
        _owner.SetDrawerArrow(expanded);
        if (expanded) { EnsureScrim(); PositionScrim(); Dispatcher.BeginInvoke(PositionScrim, DispatcherPriority.Input); }
        double speed = expanded ? 1.50 : 1.75;
        if (_scrim is not null) ControlMotion.To(_scrim, OpacityProperty, expanded ? 1 : 0, speed: speed, damping: .98);
        ControlMotion.To(this, OpacityProperty, expanded ? 1 : 0, speed: speed,
            completed: () =>
            {
                if (_closed) return;
                if (!IsExpanded) Close();
                else
                {
                    if (!_initialized)
                    {
                        var previous = _paths.ToArray(); EnsureInitialized();
                        if (!_contentsPrepared || !_paths.SetEquals(previous)) Reload();
                    }
                    MemoryTrimService.ScheduleWorkingSetTrim(Dispatcher, 450);
                }
            });
        ControlMotion.To(_scale, ScaleTransform.ScaleXProperty, expanded ? 1 : .94, speed: speed);
        ControlMotion.To(_scale, ScaleTransform.ScaleYProperty, expanded ? 1 : .94, speed: speed);
        ControlMotion.To(_shift, TranslateTransform.XProperty, expanded ? 0 : _edge == DockEdge.Left ? -18 : _edge == DockEdge.Right ? 18 : 0, speed: speed);
        ControlMotion.To(_shift, TranslateTransform.YProperty, expanded ? 0 : _edge == DockEdge.Bottom ? 18 : _edge == DockEdge.Top ? -18 : 0, speed: speed);
    }

    internal void PrepareForOpen(bool backdrop = false)
    {
        if (IsVisible) return;
        var handle = new WindowInteropHelper(this).EnsureHandle();
        NativeMethods.GetWindowRect(handle, out var before); Position();
        if (NativeMethods.GetWindowRect(handle, out var after) && !before.Equals(after)) _glass.ReleasePreparedBackdrop();
        if (!_prepared)
        {
            _preparing = true; ShowActivated = false;
            Reload(); _contentsPrepared = true; _watcher.EnableRaisingEvents = true;
            if (_publicWatcher is not null) _publicWatcher.EnableRaisingEvents = true;
            Show(); UpdateLayout(); Hide();
            ShowActivated = true; _preparing = false; _prepared = true;
        }
        if (backdrop) _glass.PrepareBackdrop();
    }
    internal void ReleasePreparedBackdrop() => _glass.ReleasePreparedBackdrop();
    internal void UpdateMaterial(DockSettings settings, Palette palette)
    {
        if (_closed) return;
        _glass.UpdateMaterial(settings, palette);
        _glass.Surface.Radius = 200 * _cornerRadius / Math.Max(1, Math.Min(_panel.Width, _panel.Height));
        _glass.Surface.CornerExponent = 3 - Math.Pow(_glass.Surface.Radius / 100, 8);
        _glass.Surface.Effect = null;
        UpdateInkContrast(synchronize: true);
    }

    private void Position()
    {
        var dock = _owner.DockPlateBounds;
        var anchor = new Rect(_anchor.PointToScreen(new Point()), _anchor.PointToScreen(new Point(_anchor.ActualWidth, _anchor.ActualHeight)));
        _screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)(dock.X + dock.Width / 2), (int)(dock.Y + dock.Height / 2)));
        var area = _screen.WorkingArea;
        double dpi = VisualTreeHelper.GetDpi(_anchor).DpiScaleX, margin = 8 * dpi, gap = _owner.DrawerPanelGap * dpi;
        double near = _edge == DockEdge.Left ? dock.Right + gap : _edge == DockEdge.Right ? dock.Left - gap : Math.Min(anchor.Right, area.Right - margin);
        double availableWidth = _edge == DockEdge.Left ? area.Right - margin - near : near - area.Left - margin;
        Width = Math.Max(1, Math.Min(840, availableWidth / dpi));
        double bottom = _edge == DockEdge.Bottom ? dock.Top - gap : Math.Min(anchor.Bottom, area.Bottom - margin);
        double topAnchor = dock.Bottom + gap;
        double availableHeight = _edge == DockEdge.Bottom ? bottom - area.Top - margin : _edge == DockEdge.Top ? area.Bottom - topAnchor - margin : area.Height - 2 * margin;
        Height = Math.Max(1, Math.Min(780, availableHeight / dpi));
        var fitted = Sizes.LastOrDefault(size => size.Width <= Width);
        if (fitted.Width == 0) fitted = Sizes[0];
        var chosen = NearestSize(_panel.Width);
        if (chosen.Width > Width) chosen = fitted;
        _panel.Width = Math.Min(chosen.Width, Width);
        _panel.Height = Math.Min(720, Height);
        _items.Width = Math.Max(1, _panel.Width - 40);
        UpdateResizeGrip();
        int width = (int)Math.Round(Width * dpi), height = (int)Math.Round(Height * dpi);
        int x = (int)Math.Round(_edge == DockEdge.Left ? near : near - width);
        int y = _edge == DockEdge.Top
            ? (int)Math.Clamp(topAnchor, area.Top + margin, Math.Max(area.Top + margin, area.Bottom - height - margin))
            : (int)Math.Clamp(bottom - height, area.Top + margin, Math.Max(area.Top + margin, area.Bottom - height - margin));
        NativeMethods.SetWindowPos(new WindowInteropHelper(this).Handle, -1, x, y, width, height, 0x10);
        PositionScrim();
    }
    private void BeginResize(object sender, MouseButtonEventArgs e)
    {
        if (!NativeMethods.GetCursorPos(out var cursor) || PresentationSource.FromVisual(_panel) is null) return;
        _sizing = true;
        _resizePointer = new Point(cursor.X, cursor.Y);
        var far = _panel.PointToScreen(new Point(_panel.ActualWidth, _panel.ActualHeight));
        _resizeLeft = (int)Math.Round(_panel.PointToScreen(new Point()).X);
        _resizeRight = (int)Math.Round(far.X);
        _resizeStartWidth = _targetWidth = _panel.Width; _targetHeight = _panel.Height;
        _resizeGrip.CaptureMouse();
        if (!_resizeAnimating)
        {
            _resizeAnimating = true; _resizeTick = Stopwatch.GetTimestamp();
            CompositionTarget.Rendering += ResizeFrame;
        }
        e.Handled = true;
    }

    private void ResizeMove(object sender, MouseEventArgs e)
    {
        if (!_sizing || !NativeMethods.GetCursorPos(out var cursor)) return;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(cursor.X, cursor.Y)).WorkingArea;
        var candidateWidth = _resizeStartWidth + (_edge == DockEdge.Left ? cursor.X - _resizePointer.X : _resizePointer.X - cursor.X) / dpi;
        var available = Sizes.Where(size => size.Width <= Width &&
            size.Width <= (_edge == DockEdge.Left ? area.Right - _resizeLeft - 8 * dpi : _resizeRight - area.Left - 8 * dpi) / dpi).ToArray();
        var tier = available.Length == 0 ? Sizes[0] : available.MinBy(size => Math.Abs(size.Width - candidateWidth));
        if (tier.Width > _targetWidth && candidateWidth < (_targetWidth + tier.Width) / 2 + 18) return;
        if (tier.Width < _targetWidth && candidateWidth > (_targetWidth + tier.Width) / 2 - 18) return;
        _targetWidth = tier.Width; _targetHeight = Math.Min(720, Height);
        _items.Width = tier.Width - 40;
        e.Handled = true;
    }

    private void EndResize(object? sender, MouseButtonEventArgs e)
    {
        if (!_sizing) return;
        _sizing = false;
        _resizeGrip.ReleaseMouseCapture();
        if (e is not null) e.Handled = true;
    }

    private void ResizeFrame(object? sender, EventArgs e)
    {
        if (_closed) { StopResize(); return; }
        long now = Stopwatch.GetTimestamp();
        double dt = Math.Clamp((now - _resizeTick) / (double)Stopwatch.Frequency, 0, .05);
        _resizeTick = now;
        double width = _panel.Width, height = _panel.Height;
        Spring(ref width, ref _widthVelocity, _targetWidth, dt);
        Spring(ref height, ref _heightVelocity, _targetHeight, dt);
        _panel.Width = width; _panel.Height = height;
        UpdateResizeGrip();
        if (!_sizing && Math.Abs(width - _targetWidth) < .25 && Math.Abs(height - _targetHeight) < .25 &&
            Math.Abs(_widthVelocity) < 2 && Math.Abs(_heightVelocity) < 2)
        {
            _panel.Width = _targetWidth; _panel.Height = _targetHeight;
            StopResize(); Save();
        }
    }

    private static void Spring(ref double value, ref double velocity, double target, double dt)
    {
        double omega = 2 * Math.PI / .44, offset = value - target, b = velocity + omega * offset;
        double decay = Math.Exp(-omega * dt);
        value = target + (offset + b * dt) * decay;
        velocity = (velocity - omega * b * dt) * decay;
    }

    private void StopResize()
    {
        if (_resizeAnimating) CompositionTarget.Rendering -= ResizeFrame;
        _resizeAnimating = false;
        _sizing = false;
        if (_resizeGrip.IsMouseCaptured) _resizeGrip.ReleaseMouseCapture();
    }

    private void UpdateResizeGrip()
    {
        _glass.Surface.Radius = 200 * _cornerRadius / Math.Max(1, Math.Min(_panel.Width, _panel.Height));
        _resizeGrip.Width = _resizeGrip.Height = 44;
        if (!_gripGeometryReady && _resizeGrip.Child is System.Windows.Shapes.Path path)
        {
            // Counterclockwise angles use Y-up; remove the grip's existing 2-DIP margin.
            const double arcRadius = 26, center = 38 - 2;
            static Point At(double degrees)
            {
                double angle = degrees * Math.PI / 180;
                return new Point(center + arcRadius * Math.Cos(angle), center - arcRadius * Math.Sin(angle));
            }
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(At(100), false, false);
                context.ArcTo(At(170), new Size(arcRadius, arcRadius), 0, false,
                    SweepDirection.Counterclockwise, true, false);
            }
            geometry.Freeze();
            path.Data = geometry;
            _gripGeometryReady = true;
        }
        _glass.Surface.InvalidateVisual();
    }

    private void Changed(object sender, FileSystemEventArgs e)
    {
        if (_closed) return;
        Dispatcher.BeginInvoke(() => { if (!_closed) { _iconCache.Remove(e.FullPath); if (e is RenamedEventArgs renamed) _iconCache.Remove(renamed.OldFullPath); _refresh.Stop(); if (!_interactive) { _iconLoads.Cancel(); _contentsPrepared = false; return; } if (_transfers == 0) _refresh.Start(); } });
    }

    private void Save()
    {
        string temporary = _statePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(new DrawerState { Initialized = true, Paths = _paths.Order().ToList(), OriginalAttributes = _originalAttributes,
            Width = _panel.Width, Height = _panel.Height }));
        File.Move(temporary, _statePath, true);
    }

    private void Initialize()
    {
        DrawerState state;
        try { state = File.Exists(_statePath) ? JsonSerializer.Deserialize<DrawerState>(File.ReadAllText(_statePath)) ?? new() : new(); }
        catch (Exception) { state = new(); }
        _paths.Clear(); _originalAttributes.Clear();
        foreach (string path in state.Paths.Where(path => File.Exists(path) || Directory.Exists(path))) _paths.Add(path);
        foreach (var item in state.OriginalAttributes) _originalAttributes[item.Key] = item.Value;
        if (!state.Initialized)
        {
            int failed = 0;
            foreach (string path in Directory.EnumerateFileSystemEntries(_desktop))
            {
                if (Path.GetFileName(path).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    var attributes = File.GetAttributes(path);
                    if ((attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                    _paths.Add(path);
                    _originalAttributes[path] = attributes;
                }
                catch (Exception) { failed++; }
            }
            Save(); // Record exact original attributes before changing any desktop item.
            foreach (string path in _paths.ToArray())
                try { File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden | FileAttributes.System); }
                catch (Exception) { _paths.Remove(path); _originalAttributes.Remove(path); failed++; }
            _status.Text = failed == 0 ? LocalizedText.Get("文件仍在桌面原路径；拖出图标可恢复显示")
                : LocalizedText.Format($"{failed} 个项目无法隐藏，仍显示在桌面");
            Save();
        }
        else
        {
            foreach (string path in _paths)
                try
                {
                    var attributes = File.GetAttributes(path);
                    var hidden = attributes | FileAttributes.Hidden | FileAttributes.System;
                    if (attributes != hidden) File.SetAttributes(path, hidden);
                }
                catch (Exception) { }
            _status.Text = LocalizedText.Get("文件仍在桌面原路径；拖出图标可恢复显示");
        }
    }

    internal void EnsureInitialized()
    {
        if (_initialized) return;
        Initialize();
        _initialized = true;
    }

    internal void ReloadFromDisk()
    {
        if (_closed) return;
        Initialize();
        _initialized = true;
        if (_interactive) Reload();
        else _contentsPrepared = false;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        e.Effects = DragDropEffects.Copy; e.Handled = true;
        EnsureInitialized();
        await AddFiles(paths);
    }

    internal async Task AddFiles(string[] paths)
    {
        if (_closed) return;
        _transfers++; _refresh.Stop();
        NativeMethods.GetCursorPos(out var cursor);
        var accepted = new List<string>();
        var touchedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            int failed = 0;
            var pendingElevated = new List<(string Path, bool WasKnown, FileAttributes Target)>();
            foreach (string path in paths)
            {
                if (!DesktopDrawerAttributes.IsDesktopEntry(path)) { failed++; continue; }
                bool wasKnown = _paths.Contains(path);
                try
                {
                    var attributes = File.GetAttributes(path);
                    var target = attributes | FileAttributes.Hidden | FileAttributes.System;
                    if (!wasKnown) { _originalAttributes[path] = attributes; _paths.Add(path); Save(); }
                    try
                    {
                        File.SetAttributes(path, target);
                        SHChangeNotify(0x2000, 0x0005, path, 0);
                        if (Path.GetDirectoryName(path) is { Length: > 0 } dir) touchedDirs.Add(dir);
                        accepted.Add(path); _arriving.Add(path);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        pendingElevated.Add((path, wasKnown, target));
                    }
                }
                catch (Exception) { if (!wasKnown) { _paths.Remove(path); _originalAttributes.Remove(path); } failed++; }
            }
            var elevatedResult = ElevatedAttributeResult.Applied;
            if (pendingElevated.Count > 0)
            {
                var changes = pendingElevated.Select(item => new DesktopDrawerAttributes.AttributeChange(item.Path, (int)item.Target)).ToList();
                elevatedResult = await DesktopDrawerAttributes.TryApplyElevatedAsync(changes);
                foreach (var item in pendingElevated)
                {
                    bool hiddenNow = false;
                    try { hiddenNow = (File.GetAttributes(item.Path) & (FileAttributes.Hidden | FileAttributes.System)) == (FileAttributes.Hidden | FileAttributes.System); }
                    catch (Exception) { }
                    if (hiddenNow)
                    {
                        SHChangeNotify(0x2000, 0x0005, item.Path, 0);
                        if (Path.GetDirectoryName(item.Path) is { Length: > 0 } dir) touchedDirs.Add(dir);
                        accepted.Add(item.Path); _arriving.Add(item.Path);
                    }
                    else
                    {
                        if (!item.WasKnown) { _paths.Remove(item.Path); _originalAttributes.Remove(item.Path); }
                        failed++;
                    }
                }
            }
            if (elevatedResult == ElevatedAttributeResult.Cancelled)
                _status.Text = LocalizedText.Get("需要管理员权限才能隐藏公共桌面项目，已取消");
            else if (failed > 0)
                _status.Text = LocalizedText.Format($"{failed} 个项目未收纳：仅支持桌面文件，公共桌面项目需要管理员权限");
            else if (accepted.Count > 0)
                _status.Text = LocalizedText.Get("文件仍在桌面原路径；拖出图标可恢复显示");
            Save();
            if (touchedDirs.Count == 0) touchedDirs.Add(_desktop);
            foreach (string dir in touchedDirs) SHChangeNotify(0x1000, 0x0005, dir, 0);
            if (accepted.Count > 0 && !_closed)
            {
                var source = _iconCache.TryGetValue(accepted[0], out var cached) ? cached : await LoadVisual(accepted[0], Directory.Exists(accepted[0]));
                if (!_closed)
                {
                    var target = _anchor.PointToScreen(new Point(_anchor.ActualWidth / 2, _anchor.ActualHeight / 2));
                    await DrawerTransferAnimation.Play(this, source, new Point(cursor.X, cursor.Y), target, true);
                }
            }
        }
        catch (Exception ex) { if (!_closed) _title.ToolTip = ex.Message; }
        finally { _transfers--; if (!_closed && _transfers == 0) Reload(); }
    }
    private void AnimateItemReflow(object? sender, EventArgs e)
    {
        foreach (UIElement item in _tiles.Values)
        {
            if (item.RenderTransform is not TranslateTransform offset) continue;
            Point rendered = item.TranslatePoint(new Point(), _items);
            var layout = new Point(rendered.X - offset.X, rendered.Y - offset.Y);
            if (_resizeAnimating && _itemPositions.TryGetValue(item, out var previous) &&
                (layout - previous).Length > .5)
            {
                double fromX = previous.X + offset.X - layout.X;
                double fromY = previous.Y + offset.Y - layout.Y;
                ControlMotion.Stop(offset, TranslateTransform.XProperty, fromX);
                ControlMotion.Stop(offset, TranslateTransform.YProperty, fromY);
                ControlMotion.To(offset, TranslateTransform.XProperty, 0, speed: 1.1, damping: .82);
                ControlMotion.To(offset, TranslateTransform.YProperty, 0, speed: 1.1, damping: .82);
            }
            _itemPositions[item] = layout;
        }
    }

    private void UpdateSelectionVisuals()
    {
        foreach (var item in _tiles)
            item.Value.Background = _selection.Contains(item.Key) ? _selectionFill : Brushes.Transparent;
    }

    private void SelectTile(string path, bool additive)
    {
        if (!additive && _selection.Contains(path)) return;
        if (!additive) _selection.Clear();
        if (additive && !_selection.Add(path)) _selection.Remove(path);
        else _selection.Add(path);
        UpdateSelectionVisuals();
    }

    private void BeginMarquee(object sender, MouseButtonEventArgs e)
    {
        for (DependencyObject? node = e.OriginalSource as DependencyObject; node is not null && node != _fileViewport;
             node = node is FrameworkContentElement content ? content.Parent : VisualTreeHelper.GetParent(node))
            if (node is StackPanel { Tag: string path } tile)
            {
                _tileSelectOnly = (Keyboard.Modifiers & ModifierKeys.Control) != 0; _tileDragging = false;
                SelectTile(path, _tileSelectOnly); _pressedTile = tile; _tileOrigin = e.GetPosition(tile);
                Mouse.Capture(_fileViewport); e.Handled = true; return;
            }
        BeginMarqueeSelection(e.GetPosition(_panel), (Keyboard.Modifiers & ModifierKeys.Control) != 0);
        Mouse.Capture(_fileViewport);
        e.Handled = true;
    }

    private void BeginMarqueeSelection(Point start, bool additive)
    {
        _scrollMotion.Stop();
        _marqueeBaseSelection.Clear();
        if (additive) _marqueeBaseSelection.UnionWith(_selection);
        _selection.Clear(); _selection.UnionWith(_marqueeBaseSelection);
        _selectionStart = start; _selecting = true;
        _marquee.Width = _marquee.Height = 0;
        _marquee.Visibility = Visibility.Collapsed;
        UpdateSelectionVisuals();
    }

    private void MoveMarquee(object sender, MouseEventArgs e)
    {
        if (_pressedTile is not null) { MoveTileDrag(e); return; }
        if (!_selecting) return;
        UpdateMarqueeSelection(e.GetPosition(_panel));
        e.Handled = true;
    }

    private void UpdateMarqueeSelection(Point current)
    {
        var viewport = _fileViewport.TransformToAncestor(_panel).TransformBounds(new Rect(_fileViewport.RenderSize));
        current = new Point(Math.Clamp(current.X, viewport.Left, viewport.Right), Math.Clamp(current.Y, viewport.Top, viewport.Bottom));
        var rect = Rect.Intersect(new Rect(_selectionStart, current), viewport);
        if (rect.IsEmpty) return;
        Canvas.SetLeft(_marquee, rect.Left); Canvas.SetTop(_marquee, rect.Top);
        _marquee.Width = rect.Width; _marquee.Height = rect.Height;
        _marquee.Visibility = rect.Width > 2 || rect.Height > 2 ? Visibility.Visible : Visibility.Collapsed;
        _selection.Clear(); _selection.UnionWith(_marqueeBaseSelection);
        foreach (var item in _tiles)
        {
            var bounds = item.Value.TransformToAncestor(_panel).TransformBounds(new Rect(item.Value.RenderSize));
            bounds.Intersect(viewport);
            if (!bounds.IsEmpty && rect.IntersectsWith(bounds)) _selection.Add(item.Key);
        }
        UpdateSelectionVisuals();
    }

    private async void EndMarquee(object sender, MouseButtonEventArgs e)
    {
        if (_pressedTile is { Tag: string path } tile)
        {
            bool dragging = _tileDragging, selectOnly = _tileSelectOnly;
            var icon = (Image)((StackPanel)tile.Children[0]).Children[0];
            var lift = (TranslateTransform)icon.RenderTransform;
            FinishMarquee(); e.Handled = true;
            if (dragging) await RestoreSelection();
            else if (!selectOnly && (Keyboard.Modifiers & ModifierKeys.Control) == 0)
            {
                ControlMotion.To(lift, TranslateTransform.YProperty, -10, speed: 2.2,
                    completed: () => ControlMotion.To(lift, TranslateTransform.YProperty, 0, speed: 1.8));
                try { await LaunchService.LaunchPathAsync(path); }
                catch (Exception ex) { if (!_closed) { _status.Text = ex.Message; _title.ToolTip = ex.Message; } }
            }
            return;
        }
        if (!_selecting) return;
        FinishMarquee(); e.Handled = true;
    }

    private void MoveTileDrag(MouseEventArgs e)
    {
        if (_pressedTile is not { Tag: string path } tile || Mouse.Captured != _fileViewport || !_selection.Contains(path) ||
            e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(tile) - _tileOrigin).Length <= 6) return;
        _tileDragging = true;
        if (_dragGhost is null)
        {
            var preview = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8) };
            foreach (string selected in _selection.Take(4))
                if (_iconCache.TryGetValue(selected, out var source) && source is not null)
                {
                    var previewImg = new Image { Source = source, Width = 42, Height = 42, Margin = new Thickness(2), SnapsToDevicePixels = true };
                    RenderOptions.SetBitmapScalingMode(previewImg, BitmapScalingMode.HighQuality);
                    preview.Children.Add(previewImg);
                }
            if (_selection.Count > 1) preview.Children.Add(new TextBlock { Text = $"{_selection.Count}",
                Foreground = Brushes.White, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
            _dragGhost = new Popup { Placement = PlacementMode.AbsolutePoint, AllowsTransparency = true, IsHitTestVisible = false,
                Child = new Border { Background = new SolidColorBrush(Color.FromArgb(200, 25, 30, 38)), CornerRadius = new CornerRadius(12), Child = preview }, IsOpen = true };
        }
        if (NativeMethods.GetCursorPos(out var cursor))
        {
            double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            _dragGhost.HorizontalOffset = cursor.X / dpi + 14; _dragGhost.VerticalOffset = cursor.Y / dpi + 14;
        }
        e.Handled = true;
    }

    private void FinishMarquee()
    {
        _pressedTile = null; _tileDragging = false;
        _selecting = false; _marquee.Visibility = Visibility.Collapsed; _marqueeBaseSelection.Clear();
        if (_dragGhost is not null) { _dragGhost.IsOpen = false; _dragGhost = null; }
        if (Mouse.Captured == _fileViewport) Mouse.Capture(null);
    }
    private async Task RestoreSelection()
    {
        if (!OverDesktop() || !NativeMethods.GetCursorPos(out var cursor)) return;
        string[] selected = _selection.ToArray();
        if (selected.Length == 0) return;
        _transfers++; _refresh.Stop(); _scrollMotion.Stop();
        try
        {
            foreach (string path in selected)
                if (_tiles.TryGetValue(path, out var tile)) ControlMotion.To(tile, OpacityProperty, 0, speed: 2.4);
            if (_iconCache.TryGetValue(selected[0], out var source))
                await DrawerTransferAnimation.Play(this, source, new Point(cursor.X + 28, cursor.Y + 28), new Point(cursor.X, cursor.Y), false);
            var restored = new List<string>();
            var touchedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var pendingElevated = new List<(string Path, FileAttributes Target)>();
            foreach (string path in selected)
            {
                try
                {
                    var target = _originalAttributes.TryGetValue(path, out var original) ? original :
                        File.GetAttributes(path) & ~(FileAttributes.Hidden | FileAttributes.System);
                    try
                    {
                        File.SetAttributes(path, target);
                        SHChangeNotify(0x2000, 0x0005, path, 0);
                        if (Path.GetDirectoryName(path) is { Length: > 0 } dir) touchedDirs.Add(dir);
                        _paths.Remove(path); _originalAttributes.Remove(path); _selection.Remove(path); restored.Add(path);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        pendingElevated.Add((path, target));
                    }
                }
                catch (Exception ex) { if (!_closed) _title.ToolTip = ex.Message; }
            }
            if (pendingElevated.Count > 0)
            {
                var changes = pendingElevated.Select(item => new DesktopDrawerAttributes.AttributeChange(item.Path, (int)item.Target)).ToList();
                var elevatedResult = await DesktopDrawerAttributes.TryApplyElevatedAsync(changes);
                foreach (var item in pendingElevated)
                {
                    bool visibleNow = false;
                    try { visibleNow = (File.GetAttributes(item.Path) & (FileAttributes.Hidden | FileAttributes.System)) == 0; }
                    catch (Exception) { }
                    if (visibleNow)
                    {
                        SHChangeNotify(0x2000, 0x0005, item.Path, 0);
                        if (Path.GetDirectoryName(item.Path) is { Length: > 0 } dir) touchedDirs.Add(dir);
                        _paths.Remove(item.Path); _originalAttributes.Remove(item.Path); _selection.Remove(item.Path); restored.Add(item.Path);
                    }
                }
                if (elevatedResult == ElevatedAttributeResult.Cancelled && !_closed)
                {
                    _status.Text = LocalizedText.Get("需要管理员权限才能恢复公共桌面项目，已取消");
                    _title.ToolTip = _status.Text;
                }
            }
            Save();
            foreach (string dir in touchedDirs) SHChangeNotify(0x1000, 0x0005, dir, 0);
            if (restored.Count > 0)
                await _icons.RunShellAsync(() => DesktopIconPlacement.Place(restored.ToArray(), new DesktopIconPlacement.PixelPoint(cursor.X, cursor.Y)));
        }
        catch (Exception ex) { if (!_closed) { _status.Text = ex.Message; _title.ToolTip = ex.Message; } }
        finally { _transfers--; if (!_closed && _transfers == 0) Reload(); }
    }
    private static bool OverDesktop()
    {
        if (!NativeMethods.GetCursorPos(out var cursor)) return false;
        nint window = GetAncestor(WindowFromPoint(cursor), 2);
        var name = new StringBuilder(80);
        NativeMethods.GetClassName(window, name, name.Capacity);
        return name.ToString() is "WorkerW" or "Progman";
    }

    private void Reload()
    {
        FinishMarquee();
        _iconLoads.Cancel(); _iconLoads.Dispose(); _iconLoads = new CancellationTokenSource();
        _scrollMotion.Stop();
        _title.ToolTip = _status.Text;
        _itemPositions.Clear();
        _items.Children.Clear();
        _tiles.Clear();
        _entranceTiles.Clear();
        var groups = _paths.Where(path => File.Exists(path) || Directory.Exists(path))
            .Where(path => DrawerFileCatalog.Matches(path, _fileSearch.Text))
            .GroupBy(path => (Category: Category(path), Format: DrawerFileCatalog.Format(path, Directory.Exists(path))))
            .OrderBy(group => DrawerFileCatalog.CategoryOrder(group.Key.Category)).ThenBy(group => group.Key.Format, StringComparer.CurrentCultureIgnoreCase);
        string? category = null; StackPanel? categorySection = null;
        foreach (var group in groups)
        {
            if (category != group.Key.Category)
            {
                category = group.Key.Category; categorySection = new StackPanel();
                categorySection.Children.Add(new TextBlock { Text = LocalizedText.Get(category), Foreground = _ink, FontSize = 12,
                    FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 12, 0, 8) });
                _items.Children.Add(categorySection);
            }
            var section = new StackPanel();
            if (group.Key.Format.Length > 0)
                section.Children.Add(new TextBlock { Text = LocalizedText.Get(group.Key.Format), Foreground = _secondaryInk,
                    FontSize = 11, Margin = new Thickness(6, 4, 0, 6) });
            var row = new WrapPanel(); section.Children.Add(row); categorySection!.Children.Add(section);        foreach (string path in group.OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase))
        {
            bool folder = Directory.Exists(path);
            var tile = new StackPanel { Width = 94, Height = 84, Margin = new Thickness(3), Cursor = Cursors.Hand,
                ToolTip = Path.GetFileName(path), Background = Brushes.Transparent };
            tile.RenderTransform = new TranslateTransform();
            tile.Tag = path;
            _tiles[path] = tile;
            var icon = new Image { Width = 48, Height = 48, Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center, SnapsToDevicePixels = true };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            var iconLift = new TranslateTransform(); icon.RenderTransform = iconLift;
            if (_iconCache.TryGetValue(path, out var cached)) icon.Source = cached;
            else if (!_preparing) LoadIcon(icon, path, folder);
            var content = new StackPanel { Opacity = _entrancePlayed && !_arriving.Contains(path) ? 1 : 0,
                RenderTransform = new TranslateTransform(0, _entrancePlayed && !_arriving.Contains(path) ? 0 : -14) };
            content.Children.Add(icon);
            content.Children.Add(new TextBlock { Text = Path.GetFileName(path), Foreground = _ink,
                TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, Margin = new Thickness(2, 4, 2, 0) });
            tile.Children.Add(content);
            _entranceTiles.Add(content);
            row.Children.Add(tile);
        }
        }
        foreach (string path in _arriving)
            if (_tiles.TryGetValue(path, out var tile) && tile is StackPanel panel && panel.Children[0] is StackPanel content)
            {
                ControlMotion.To(content, OpacityProperty, 1, speed: 1.6);
                if (content.RenderTransform is TranslateTransform shift) ControlMotion.To(shift, TranslateTransform.YProperty, 0, speed: 1.6);
            }
        _arriving.Clear();
        _selection.IntersectWith(_paths);
        UpdateSelectionVisuals();
        if (_items.Children.Count == 0) _items.Children.Add(new TextBlock { Text = LocalizedText.Get(_fileSearch.Text.Length > 0 ? "没有匹配的文件" : "抽屉中暂无文件"), Foreground = _secondaryInk, Margin = new Thickness(8, 16, 8, 16) });
        AnimateEntrance();
    }

    private static string Category(string path) => DrawerFileCatalog.Category(path, Directory.Exists(path));

    private async Task<ImageSource> LoadVisual(string path, bool folder, CancellationToken cancellation = default)
    {
        var pin = new PinnedItem { Target = path, Name = Path.GetFileName(path), Kind = folder ? ItemKind.Folder : ItemKind.Document };
        var source = !folder && Category(path) == "图片" ? await _icons.GetThumbnailAsync(path, cancellation) : null;
        if (source is not null) return source;
        var icon = await _icons.GetAsync(pin, cancellation: cancellation);
        return IconPresentation.Normalize(icon, pin.Kind, _owner.PreviewPalette.Dark) ?? icon;
    }
    private async void LoadIcon(Image image, string path, bool folder)
    {
        var cancellation = _iconLoads.Token;
        try
        {
            var source = await LoadVisual(path, folder, cancellation);
            if (_closed || cancellation.IsCancellationRequested) return;
            _iconCache[path] = source;
            image.Source = source;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (ObjectDisposedException) { }
        catch (Exception) { }
    }
}
