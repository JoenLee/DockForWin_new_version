using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DockForWindows.Models;
using DockForWindows.Services;
using DockForWindows.ViewModels;
using Forms = System.Windows.Forms;

namespace DockForWindows.Views;

internal sealed partial class LaunchpadWindow : Window
{
    private readonly DockViewModel _model;
    private readonly LaunchService _launcher;
    private readonly Palette _palette;
    private readonly SolidColorBrush _ink = new(Colors.White);
    private readonly SolidColorBrush _secondaryInk = new(Color.FromArgb(195, 255, 255, 255));
    private readonly SolidColorBrush _tint = new(Color.FromArgb(30, 255, 255, 255));
    private readonly SolidColorBrush _searchFill = new(Color.FromArgb(42, 255, 255, 255));
    private readonly AdaptiveGlassAppearance _contrast = new();
    private bool? _lightInk;
    private Window? _scrim;
    private readonly DockPopupGlass _glass;
    private Forms.Screen _screen;
    private readonly bool _animate;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Grid _stage = new() { Margin = new Thickness(10) };
    private readonly Grid _body = new();
    private readonly ScaleTransform _reveal = new(1.08, 1.08);
    private readonly TextBox _search = new(), _groupName = new();
    private readonly Button _viewButton;
    private readonly TextBlock _hint = new(), _message = new();
    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal };
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private static LinearGradientBrush CreateVerticalFade()
    {
        var brush = new LinearGradientBrush(new GradientStopCollection
        {
            new(Colors.Transparent, 0), new(Colors.Black, .045),
            new(Colors.Black, .93), new(Colors.Transparent, 1)
        }, new Point(0, 0), new Point(0, 1));
        brush.Freeze();
        return brush;
    }
    private readonly LinearGradientBrush _pagesFadeMask = new()
    {
        MappingMode = BrushMappingMode.Absolute,
        StartPoint = new Point(0, 0),
        EndPoint = new Point(1, 0),
        GradientStops = new GradientStopCollection
        {
            new(Colors.Transparent, 0),
            new(Color.FromArgb(115, 0, 0, 0), .03),
            new(Colors.Black, .085),
            new(Colors.Black, .915),
            new(Color.FromArgb(115, 0, 0, 0), .97),
            new(Colors.Transparent, 1)
        }
    };
    private readonly Grid _pages = new() { ClipToBounds = true, Background = Brushes.Transparent, Margin = new Thickness(-24, 0, -24, 0) };
    private void UpdatePagesFadeMask()
    {
        double w = _pages.ActualWidth;
        if (w <= 2) return;
        double fadeDip = Math.Clamp(w * .085, 44, 72);
        double stop = Math.Clamp(fadeDip / w, .04, .18);
        double mid = stop * .42;
        _pagesFadeMask.StartPoint = new Point(0, 0);
        _pagesFadeMask.EndPoint = new Point(w, 0);
        _pagesFadeMask.GradientStops[1].Offset = mid;
        _pagesFadeMask.GradientStops[2].Offset = stop;
        _pagesFadeMask.GradientStops[3].Offset = 1 - stop;
        _pagesFadeMask.GradientStops[4].Offset = 1 - mid;
    }
    private readonly Image _holidaySearchHat = new() { Width = 24, Height = 24, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(-5, -11, 0, 0), RenderTransformOrigin = new Point(.45, .70), RenderTransform = new RotateTransform(-24), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Image _holidaySearchTree = new() { Width = 22, Height = 22, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -5, -4), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly ControlTemplate _buttonTemplate;
    private List<LaunchpadApp> _apps;
    private readonly Action<List<LaunchpadApp>> _cache;
    private string _category = "all";
    private LaunchpadGroup? _group;
    private HashSet<string>? _picking;
    private bool _loaded, _closed, _reading = true, _menuVisible;
    private bool _openingStarted;
    private bool _catalogStarted;
    private bool _prepared, _preparing, _interactive;
    private string? _loadError;
    private OutsideClickWatcher? _outside;
    internal bool Dismissing { get; private set; }
    private static string T(string zh, string en) => UiText.IsEnglish ? en : zh;

    internal LaunchpadWindow(DockWindow owner, Forms.Screen screen, DockSettings settings, DockViewModel model,
        LaunchService launcher, List<LaunchpadApp> cached, Action<List<LaunchpadApp>> cache, Dictionary<string, ImageSource?>? sharedIcons = null)
    {
        _listMotion = new ListScrollMotion(_listScroll, _listOverscroll);
        Owner = owner; _screen = screen; _model = model; _launcher = launcher; _apps = cached; _cache = cache;
        _iconCache = sharedIcons ?? new(StringComparer.OrdinalIgnoreCase);
        _reading = cached.Count == 0;
        _palette = new(settings); _animate = settings.Animations && !_palette.ReducedMotion;
        Title = T("启动台", "Launchpad"); WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual; AllowsTransparency = true; ShowInTaskbar = false;
        Topmost = true; Background = Brushes.Transparent; Foreground = _ink; FontFamily = DesignSystem.TextFont;
        Resources["LaunchpadTint"] = _tint;
        _buttonTemplate = BuildButtonTemplate();
        var material = settings.Copy();
        _glass = new DockPopupGlass(this, material, _palette);
        _glass.AdaptiveFramePacing = true;
        _glass.SeedFromScreenOnStart = true;
        _glass.BackdropScale = .5;
        _glass.BackdropDim = 148.0 / 255.0;
        _glass.Surface.FusedOptics = true;
        _glass.FirstFrameReady += () => { UpdateInkContrast(synchronize: true); Reveal(); };
        _glass.BackdropUpdated += () => UpdateInkContrast(synchronize: false);
        var root = new Grid { Background = Brushes.Transparent }; root.Children.Add(_stage); Content = root;
        root.MouseLeftButtonUp += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, root) || ReferenceEquals(e.OriginalSource, _stage) || ReferenceEquals(e.OriginalSource, _pages)) SetOpen(false);
        };
        _glass.Surface.Radius = Math.Min(16, _glass.Surface.Radius);
        _stage.Children.Add(_glass.Surface);
        _body.Margin = new Thickness(24, 24, 24, 16);
        _body.RenderTransformOrigin = new Point(.5, .5); _body.RenderTransform = _reveal;
        _stage.Children.Add(_body);
        _body.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _body.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _body.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        _body.RowDefinitions.Add(new() { Height = GridLength.Auto });

        var searchBar = new Grid { MaxWidth = 280, HorizontalAlignment = HorizontalAlignment.Stretch };
        var input = new Border { Height = 38, Background = _searchFill, CornerRadius = new CornerRadius(19), Padding = new Thickness(15, 0, 13, 0) };
        var searchRow = new DockPanel();
        var searchGlyph = new TextBlock { Text = "\uE721", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), Foreground = _secondaryInk,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 9, 0) };
        searchRow.Children.Add(searchGlyph);
        var field = new Grid(); StyleField(_search);
        _search.TextChanged += (_, _) => { _hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden; if (_loaded) RefreshFilter(); };
        _hint.Text = T("搜索", "Search"); _hint.Foreground = _secondaryInk; _hint.VerticalAlignment = VerticalAlignment.Center;
        _hint.Margin = new Thickness(3, 0, 0, 0);
        _hint.IsHitTestVisible = false; AutomationProperties.SetName(_search, T("搜索应用", "Search apps"));
        field.Children.Add(_search); field.Children.Add(_hint); searchRow.Children.Add(field);
        input.Child = searchRow; searchBar.Children.Add(input);
        RenderOptions.SetBitmapScalingMode(_holidaySearchHat, BitmapScalingMode.HighQuality);
        RenderOptions.SetBitmapScalingMode(_holidaySearchTree, BitmapScalingMode.HighQuality);
        searchBar.Children.Add(_holidaySearchHat);
        searchBar.Children.Add(_holidaySearchTree);
        _body.Children.Add(searchBar);
        RefreshHolidayBanner();
        var tabScroll = new ScrollViewer { Content = _tabs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = double.PositiveInfinity, Margin = new Thickness(0, 12, 0, 12), Focusable = false };
        tabScroll.PreviewMouseWheel += (_, e) => { tabScroll.ScrollToHorizontalOffset(tabScroll.HorizontalOffset - e.Delta); e.Handled = true; };
        var tabRow = new Grid();
        tabRow.ColumnDefinitions.Add(new ColumnDefinition());
        tabRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        tabRow.Children.Add(tabScroll);
        _viewButton = ButtonFor("☷", T("切换列表视图", "Toggle list view"), ToggleView);
        _viewButton.Width = 34; _viewButton.Height = 32; _viewButton.Margin = new Thickness(4, 12, 0, 12);
        Grid.SetColumn(_viewButton, 1); tabRow.Children.Add(_viewButton);
        Grid.SetRow(tabRow, 1); _body.Children.Add(tabRow);
        _pages.OpacityMask = null;
        Grid.SetRow(_pages, 2); _body.Children.Add(_pages);
        _message.HorizontalAlignment = HorizontalAlignment.Center; _message.VerticalAlignment = VerticalAlignment.Center;
        _message.TextAlignment = TextAlignment.Center; _message.TextWrapping = TextWrapping.Wrap; _message.Foreground = _ink;
        Grid.SetRow(_message, 2); _body.Children.Add(_message);
        Grid.SetRow(_dots, 3); _body.Children.Add(_dots);
        _dots.Margin = new Thickness(0, 8, 0, 2);
        _stage.Opacity = 0;

        SourceInitialized += (_, _) => Position();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(() => { if (!_closed) Position(); }, DispatcherPriority.Loaded);
        Loaded += (_, _) =>
        {
            _loaded = true;
            RebuildTabs(); RefreshFilter(); RefreshHolidayBanner();
            StartOpen();
            if (_interactive && (_glass.HasBackdrop || !_glass.RequiresBackdrop)) Reveal();
        };
        Activated += (_, _) => PositionScrim();
        Deactivated += (_, _) => { if (!_preparing) Dispatcher.BeginInvoke(() => { if (!_closed && IsVisible && !Dismissing && !_menuVisible && !IsActive && !PointerOnLauncher()) SetOpen(false); }, DispatcherPriority.Input); };
        Closed += (_, _) => { _closed = true; CloseScrim(); _outside?.Dispose(); _lifetime.Cancel(); _lifetime.Dispose(); _visiblePages.Clear(); _pages.Children.Clear(); _listRows.Children.Clear(); _glass.Dispose(); };
        PreviewKeyDown += KeyPressed;
        InstallPageInput();
    }

    private void Reveal()
    {
        if (!_loaded || _closed || _openingStarted || !IsVisible || _preparing) return;
        _openingStarted = true; SetOpen(true);
    }
    private void EnsureOutsideWatcher()
    {
        if (_outside is not null || _closed) return;
        _outside = new OutsideClickWatcher(Dispatcher, point =>
        {
            if (!_menuVisible && !_closed && !Dismissing && !ContainsScreenPoint(this, point) && !((DockWindow)Owner).LaunchpadButtonContains(point)) SetOpen(false);
        });
    }
    private void StartOpen()
    {
        if (_closed || _preparing || !IsVisible || _interactive) return;
        _interactive = true; _glass.Start();
        if (_glass.HasBackdrop || !_glass.RequiresBackdrop) Reveal();
        _search.Focus(); Keyboard.Focus(_search);
        EnsureOutsideWatcher();
        LoadCatalog();
    }
    internal void Open()
    {
        if (_closed) return;
        RefreshHolidayBanner();
        if (IsVisible)
        {
            if (Dismissing) SetOpen(true);
            Activate(); PositionScrim();
            return;
        }
        var handle = new WindowInteropHelper(this).EnsureHandle();
        _screen = Forms.Screen.FromHandle(new WindowInteropHelper(Owner).Handle);
        Position();
        if (_glass.RequiresBackdrop && !_glass.HasBackdrop && NativeMethods.GetWindowRect(handle, out var rect))
        {
            double dpi = Math.Max(.5, NativeMethods.GetDpiForWindow(handle) / 96d);
            _glass.SeedFromScreenSync(System.Drawing.Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom), dpi);
        }
        Show(); StartOpen(); Activate(); PositionScrim();
    }
    private bool PointerOnLauncher() => NativeMethods.GetForegroundWindow() == new WindowInteropHelper(Owner).Handle && NativeMethods.GetCursorPos(out var point) &&
        ((DockWindow)Owner).LaunchpadButtonContains(new Point(point.X, point.Y));

    private static bool ContainsScreenPoint(Window window, Point p)
    {
        return window.IsVisible && NativeMethods.GetWindowRect(new WindowInteropHelper(window).Handle, out var r)
            && p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
    }

    private void Position()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var area = _screen.WorkingArea;
        double scale = Math.Max(.5, NativeMethods.GetDpiForWindow(new WindowInteropHelper(Owner).Handle) / 96d);
        double w = area.Width / scale, h = area.Height / scale;
        Width = Math.Max(1, Math.Min(w * .50 + 20, w - 20));
        Height = Math.Max(1, Math.Min(h * .60 + 20, h - 20));
        int px = (int)Math.Round(Width * scale), py = (int)Math.Round(Height * scale);
        NativeMethods.SetWindowPos(handle, 0, area.Left + (area.Width - px) / 2, area.Top + (area.Height - py) / 2, px, py, 0x14);
        PositionScrim();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetExtendedStyle(nint window, nint styleIndex, nint value);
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
        // Promote Launchpad to TOPMOST first, then insert _scrim strictly BELOW Launchpad
        // so _scrim never momentarily jumps above Launchpad and flashes dark over it.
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
    private void UpdateInkContrast(bool synchronize)
    {
        if (_closed) return;
        if (SystemParameters.HighContrast)
        {
            _ink.BeginAnimation(SolidColorBrush.ColorProperty, null); _ink.Color = SystemColors.WindowTextColor;
            _secondaryInk.BeginAnimation(SolidColorBrush.ColorProperty, null); _secondaryInk.Color = SystemColors.WindowTextColor;
            return;
        }
        double now = System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;
        double luminance = _glass.ObserveLuminance(_contrast, _glass.Surface, now, synchronize);
        bool light = AdaptiveGlassAppearance.LightIndicator(luminance, _lightInk);
        if (_lightInk == light && !synchronize) return;
        _lightInk = light;
        var inkTarget = light ? Colors.White : Color.FromRgb(20, 22, 26);
        var secondaryTarget = light ? Color.FromArgb(195, 255, 255, 255) : Color.FromArgb(165, 20, 22, 26);
        var tintTarget = light ? Color.FromArgb(30, 255, 255, 255) : Color.FromArgb(24, 0, 0, 0);
        var searchTarget = light ? Color.FromArgb(42, 255, 255, 255) : Color.FromArgb(26, 0, 0, 0);
        void Apply(SolidColorBrush brush, Color target)
        {
            if (synchronize || !_animate) { brush.BeginAnimation(SolidColorBrush.ColorProperty, null); brush.Color = target; }
            else brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(target, TimeSpan.FromMilliseconds(220)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        }
        Apply(_ink, inkTarget);
        Apply(_secondaryInk, secondaryTarget);
        Apply(_tint, tintTarget);
        Apply(_searchFill, searchTarget);
    }

    internal void RefreshHolidayBanner()
    {
        if (_closed || Owner is not DockWindow dock) return;
        var active = dock.ActiveHoliday;
        if (active is null)
        {
            _holidaySearchHat.Visibility = Visibility.Collapsed;
            _holidaySearchTree.Visibility = Visibility.Collapsed;
            return;
        }
        _holidaySearchHat.Source = active.DockImage;
        _holidaySearchHat.Visibility = Visibility.Visible;
        _holidaySearchTree.Source = active.LaunchpadImage;
        _holidaySearchTree.Visibility = Visibility.Visible;
    }

    internal void PrepareForOpen(bool backdrop = false)
    {
        if (IsVisible) return;
        var handle = new WindowInteropHelper(this).EnsureHandle();
        NativeMethods.GetWindowRect(handle, out var before);
        _screen = Forms.Screen.FromHandle(new WindowInteropHelper(Owner).Handle); Position();
        if (NativeMethods.GetWindowRect(handle, out var after) && !before.Equals(after)) _glass.ReleasePreparedBackdrop();
        if (!_prepared)
        {
            _preparing = true; ShowActivated = false; Opacity = 0;
            Show(); UpdateLayout(); Hide();
            Opacity = 1; ShowActivated = true; _preparing = false; _prepared = true;
        }
        if (backdrop) _glass.PrepareBackdrop();
        LoadCatalog();
    }
    internal void ReleasePreparedBackdrop() => _glass.ReleasePreparedBackdrop();
    internal void UpdateMaterial(DockSettings settings, Palette palette)
    {
        if (_closed) return;
        _glass.UpdateMaterial(settings, palette);
        _glass.Surface.Radius = Math.Min(16, _glass.Surface.Radius);
        UpdateInkContrast(synchronize: true);
    }

    private async void LoadCatalog()
    {
        if (_closed || _catalogStarted) return;
        _catalogStarted = true;
        var token = _lifetime.Token;
        bool wasReading = _reading;
        bool changed = false;
        try
        {
            var apps = await _model.ShellIcons.RunShellAsync(() => LaunchpadCatalog.Read(token));
            if (token.IsCancellationRequested) return;
            changed = _apps.Count != apps.Count || !_apps.Select(a => a.Pin.Target).SequenceEqual(apps.Select(a => a.Pin.Target), StringComparer.OrdinalIgnoreCase);
            _cache(apps); _apps = apps;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            _model.LogDiagnostic("Launchpad · AppsFolder", ex);
            _loadError = T("无法读取已安装的应用", "Unable to read installed apps");
            changed = true;
        }
        _reading = false; if (_loaded && (changed || wasReading)) RefreshFilter();
    }

    internal void SetOpen(bool open)
    {
        if (_closed || (!open && Dismissing)) return;
        Dismissing = !open;
        if (!open)
        {
            _outside?.Dispose(); _outside = null;
            ComposedPopupSurface.SetClickThrough(this, true);
        }
        else
        {
            ComposedPopupSurface.SetClickThrough(this, false);
            EnsureOutsideWatcher();
            EnsureScrim(); PositionScrim(); UpdateInkContrast(synchronize: true); Dispatcher.BeginInvoke(() => UpdateInkContrast(synchronize: true), DispatcherPriority.Render);
        }
        if (!_animate) { _stage.Opacity = open ? 1 : 0; _reveal.ScaleX = _reveal.ScaleY = 1; if (_scrim is not null) _scrim.Opacity = open ? 1 : 0; if (!open) Close(); return; }
        if (open) Activate();
        double speed = open ? ControlMotion.EntranceSpeed * 1.45 : ControlMotion.ExitSpeed * 1.65;
        if (_scrim is not null) ControlMotion.To(_scrim, OpacityProperty, open ? 1 : 0, speed: speed, damping: .98);
        ControlMotion.To(_reveal, ScaleTransform.ScaleXProperty, open ? 1 : 1.05, speed: speed);
        ControlMotion.To(_reveal, ScaleTransform.ScaleYProperty, open ? 1 : 1.05, speed: speed);
        ControlMotion.To(_stage, OpacityProperty, open ? 1 : 0, speed: speed, damping: .98,
            completed: () =>
            {
                if (Dismissing && !_closed) Close();
                else if (open && !_closed) MemoryTrimService.ScheduleWorkingSetTrim(Dispatcher, 450);
            });
    }

    private void StyleField(TextBox box)
    {
        box.Background = Brushes.Transparent; box.BorderThickness = new Thickness(0); box.Padding = new Thickness(0);
        box.Foreground = _ink; box.CaretBrush = _ink; box.VerticalContentAlignment = VerticalAlignment.Center;
        box.FontSize = 14;
    }

    private ControlTemplate BuildButtonTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border), "chrome");
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(Math.Clamp(_palette.CornerRadius, 4, 16)));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(PaddingProperty));
        border.AppendChild(presenter);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        foreach (var state in new[] { IsMouseOverProperty, IsKeyboardFocusedProperty, Button.IsPressedProperty })
        {
            var trigger = new Trigger { Property = state, Value = true };
            trigger.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("LaunchpadTint"), "chrome")); template.Triggers.Add(trigger);
        }
        return template;
    }

    private Button ButtonFor(object content, string label, Action action, bool selected = false)
    {
        var button = new Button { Content = content, Foreground = _ink, Background = selected ? _tint : Brushes.Transparent,
            Template = _buttonTemplate, FontSize = 13, Cursor = Cursors.Hand, Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(1) };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => action(); return button;
    }
}
