using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using DockForWindows.Models;
using DockForWindows.Services;
using DockForWindows.ViewModels;
using Forms = System.Windows.Forms;

namespace DockForWindows.Views;

public sealed partial class DockWindow : Window
{
    private readonly DockViewModel _model;
    private readonly WindowTracker _tracker;
    private readonly LaunchService _launcher = new();
    private readonly Grid _root = new();
    private readonly DockStrip _strip = new();
    private readonly ScrollViewer _scroll;
    private readonly ListScrollMotion _dockScrollMotion;
    private readonly DockSurface _surface = new() { IsHitTestVisible = false };
    private readonly TranslateTransform _slide = new();
    private readonly DispatcherTimer _edgeTimer;
    private readonly DispatcherTimer _hitTestTimer;
    private readonly DispatcherTimer _hideDelay;
    private readonly DispatcherTimer _glassTimer;
    private readonly DispatcherTimer _memoryTrimTimer;
    private readonly GlassBackdropService _glassBackdrop = new();
    // One bitmap, rewritten in place when the pixels under the Dock change: a new ~1 MB bitmap per changed frame
    // landed on the large-object heap and cost a full (gen 2) collection every few frames while a video or a
    // scrolling page sat behind the Dock.
    private System.Windows.Media.Imaging.WriteableBitmap? _dockBitmap;
    private bool _glassErrorLogged;
    private readonly ScaleTransform _fitTransform = new(1, 1);
    private double _fitScale = 1;
    private long _glassFrameCount;
    private double _glassCaptureMs;
    private double _glassChangedAt;
    private static readonly TimeSpan GlassFrameInterval = TimeSpan.FromMilliseconds(16), GlassSettledInterval = TimeSpan.FromMilliseconds(250), GlassIdleInterval = TimeSpan.FromMilliseconds(350);
    private static readonly TimeSpan HitTestActiveInterval = TimeSpan.FromMilliseconds(16), HitTestIdleInterval = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan EdgeActiveInterval = TimeSpan.FromMilliseconds(50), EdgeIdleInterval = TimeSpan.FromMilliseconds(180);
    private const double GlassSettleSeconds = 1.5;
    private Palette _palette;
    private DockSettings? _previewSettings;
    private DockSettings ViewSettings => _previewSettings ?? _model.Settings;
    private double DockPlateEdgeInset => ViewSettings.Edge is DockEdge.Bottom or DockEdge.Top ? ViewSettings.EdgeDistance :
        Math.Max(ViewSettings.EdgeDistance, (DrawerOrbDiameter * 1.08 - (ViewSettings.IconSize + 28) * _fitScale) / 2 + 2);
    private bool _closing;
    private nint _hwnd;
    private bool _hitRegionDirty = true;
    private NativeMethods.Point _lastHitCursor = new() { X = int.MinValue, Y = int.MinValue };
    private NativeMethods.WindowRect _lastDockWinRect;
    private readonly System.Text.StringBuilder _classNameBuf = new(128);
    private long _hitRegionHoldUntil;
    private Int32Rect _heldHitRegion;
    private SettingsWindow? _settings;
    private Point _dragStart;
    private DockItem? _dragSource;
    private bool _dragging;
    private bool _dropCommitted;
    private bool _hidden;
    private bool _fullscreenActive;
    private nint _lastForeground;
    private long _fullscreenCandidateTick;
    private bool _fullscreenCandidate;
    private bool _menuOpen;
    private bool _positioning;
    private Forms.Screen _screen = Forms.Screen.PrimaryScreen!;
    public DockViewModel Model => _model;
    public bool IsDockHidden => _hidden;
    private bool ContextAutoHide
    {
        get
        {
            var foreground = NativeMethods.GetForegroundWindow();
            if (foreground == 0) return ViewSettings.HideOnDesktop;
            _classNameBuf.Clear();
            NativeMethods.GetClassName(foreground, _classNameBuf, _classNameBuf.Capacity);
            bool desktop = IsDesktopClassName(_classNameBuf);
            return desktop ? ViewSettings.HideOnDesktop : ViewSettings.AutoHide;
        }
    }
    private static bool IsDesktopClassName(System.Text.StringBuilder buf)
    {
        return buf.Equals("Progman") || buf.Equals("WorkerW") || buf.Equals("Shell_TrayWnd") || buf.Equals("Shell_SecondaryTrayWnd");
    }
    public DockWindow(DockViewModel model, WindowTracker tracker)
    {
        _model = model; _tracker = tracker; _palette = new(model.Settings);
        _tracker.Log = (_, error) => _model.LogDiagnostic(LocalizedText.Get("刷新窗口列表失败"), error);
        Title = "DockForWindows";
        FontFamily = DesignSystem.TextFont;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; Topmost = true; ShowActivated = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Content = _root;
        _root.RenderTransform = _slide;
        _root.Children.Add(_surface);
        _root.Children.Add(CreateMusicLightHost());
        _strip.LayoutTransform = _fitTransform;
        System.Windows.Automation.AutomationProperties.SetAutomationId(_surface, "dock-surface");
        System.Windows.Automation.AutomationProperties.SetName(_surface, LocalizedText.Get("程序坞底板"));
        _scroll = new ScrollViewer
        {
            Content = _strip, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Margin = new Thickness(16, 0, 16, 0), CanContentScroll = false, Focusable = false
        };
        var dockOverscroll=new TranslateTransform();_dockScrollMotion=new ListScrollMotion(_scroll,dockOverscroll);_scroll.Loaded+=(_,_)=>{_scroll.ApplyTemplate();if(_scroll.Template?.FindName("PART_ScrollContentPresenter",_scroll) is ScrollContentPresenter presenter)presenter.RenderTransform=dockOverscroll;};Closed+=(_,_)=>_dockScrollMotion.Stop();_scroll.PreviewMouseDown+=(_,_)=>_dockScrollMotion.Stop();_scroll.SizeChanged+=(_,_)=>_dockScrollMotion.Stop();_scroll.IsVisibleChanged+=(_,_)=>{if(!_scroll.IsVisible)_dockScrollMotion.Stop();};
        _root.Children.Add(_scroll);
        _slide.Changed += DockSlideChanged;
        _surface.LayoutUpdated += FollowDrawerOrbLayout;
        _strip.IconSpanChanged += UpdatePlateSpan;
        _scroll.ScrollChanged += (_, _) => UpdatePlateSpan(_strip.IconSpan);
        _strip.AllowDrop = true;
        _strip.Drop += OnExternalDrop;
        _strip.DragOver += OnDragOver;
        _strip.PreviewMouseWheel += (_, e) =>
        {
            if(_dockMusic?.IsMouseOver==true){ChangeDockMusicVolume(e.Delta);e.Handled=true;return;}
            if(_windowPreviews?.IsOpen==true){_windowPreviews.Scroll(e.Delta);e.Handled=true;return;}
            bool horizontal = ViewSettings.Edge is DockEdge.Bottom or DockEdge.Top;
            if(ViewSettings.Animations&&!_palette.ReducedMotion){if(_dockScrollMotion.Horizontal!=horizontal)_dockScrollMotion.Stop();_dockScrollMotion.Horizontal=horizontal;_dockScrollMotion.Scroll(e.Delta);e.Handled=true;return;}
            if (horizontal) _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset - e.Delta);
            else _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset - e.Delta);
            e.Handled = true;
        };
        _root.ContextMenu = BuildBackgroundMenu();
        InitializeDockMusic();
        InitializeDockHoliday();
        InitializeDockNotifications();
        _model.ItemsRebuilt += Rebuild;
        _model.Error += ShowError;
        _hideDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(850) };
        _hideDelay.Tick += (_, _) => { _hideDelay.Stop(); if (!IsPointerOverDock && !_menuOpen && !IsLaunchpadOpen && _windowPreviews?.IsOpen!=true && !_dragging && _settings?.IsVisible != true) SetHidden(true); };
        _edgeTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = EdgeActiveInterval };
        _edgeTimer.Tick += (_, _) =>
        {
            UpdateDockPopups(); CheckFullscreen();
            if (!_fullscreenActive && !ContextAutoHide) SetHidden(false);
            else if (ContextAutoHide && !_hidden && !IsPointerOverDock && _windowPreviews?.IsOpen != true && !_hideDelay.IsEnabled) _hideDelay.Start();
            CheckEdge(); EnsureWindowLayerOrder();
            if (!_hidden) _strip.SynchronizePointer();
            bool activeEdge = _hidden || IsPointerOverDock || _menuOpen || _dragging || _windowPreviews?.IsOpen == true || _strip.IsHoverOrAnimating;
            var wantInterval = activeEdge ? EdgeActiveInterval : EdgeIdleInterval;
            if (_edgeTimer.Interval != wantInterval) _edgeTimer.Interval = wantInterval;
        };
        _hitTestTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = HitTestActiveInterval };
        _hitTestTimer.Tick += (_, _) => UpdateClickThrough();
        _glassTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = GlassSettledInterval };
        _glassTimer.Tick += (_, _) => GlassTimerTick();
        _memoryTrimTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(20) };
        _memoryTrimTimer.Tick += (_, _) =>
        {
            if (CanTrimIdleMemory())
            {
                long wsBytes = 0;
                try { using var proc = System.Diagnostics.Process.GetCurrentProcess(); wsBytes = proc.WorkingSet64; } catch { }
                if (MemoryTrimService.HasHeapGrowthSinceTrim(5L * 1024 * 1024) || wsBytes > 25L * 1024 * 1024)
                    MemoryTrimService.TrimBackground(compact: true);
                else
                    WindowFrameCapture.TrimSharedDriverMemory();
            }
        };
        MouseEnter += (_, _) => { _hideDelay.Stop(); if (!_fullscreenActive) SetHidden(false); };
        MouseLeave += (_, _) => { if (ContextAutoHide || _fullscreenActive) _hideDelay.Start(); Dispatcher.BeginInvoke(ReleasePopupBackdrops, DispatcherPriority.Background); };
        SourceInitialized += (_, _) =>
        {
            var source = (HwndSource)PresentationSource.FromVisual(this);
            source.AddHook(WindowMessage);
            // Do not take foreground focus when the floating dock is clicked.
            var handle = _hwnd = source.Handle; StartDockInteractions(handle); InitializeGlassHooks();
            long style = (long)NativeMethods.GetWindowLongPtr(handle, -20);
            SetExtendedStyle(handle, new nint(style | 0x08000000 | 0x80));
        };
        ComposedPopupSurface.Attach(this,_surface);
        Loaded += async (_, _) =>
        {
            Rebuild(); PositionDock();
            EnsureDesktopDrawerOrb(); _edgeTimer.Start(); _hitTestTimer.Start(); _glassTimer.Start(); WakeGlassRealtime(); _memoryTrimTimer.Start(); _tracker.Start();
            await _model.LoadIconsAsync();
            if (ContextAutoHide) _hideDelay.Start();
            MemoryTrimService.ScheduleTrim(Dispatcher, 5000, CanTrimIdleMemory);
        };
        Closed += (_, _) =>
        {
            _closing = true; StopDockInteractions();
            _edgeTimer.Stop(); _hitTestTimer.Stop(); _hideDelay.Stop(); _glassTimer.Stop(); _memoryTrimTimer.Stop(); _popupIdleDispose?.Stop(); _tracker.Dispose();
            MemoryTrimService.CancelPending();
            ShutdownGlassPipeline();
            _model.ItemsRebuilt -= Rebuild;
            _model.Error -= ShowError;
            _settings?.ClosePermanently();
            _slide.Changed -= DockSlideChanged;
            _surface.LayoutUpdated -= FollowDrawerOrbLayout;
            _drawerOrb?.Close();
        };
        Closing += (_, _) => { _closing = true; StopGlassRendering(); _edgeTimer.Stop(); _hitTestTimer.Stop(); _hideDelay.Stop(); _glassTimer.Stop(); _memoryTrimTimer.Stop(); _popupIdleDispose?.Stop(); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) _strip.ResetHover(); };
    }
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetExtendedStyle(nint window, nint styleIndex, nint value);
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, int attribute, out NativeMethods.WindowRect value, int size);
    private static void SetExtendedStyle(nint window, nint value) => SetExtendedStyle(window, new nint(-20), value);

    private nint WindowMessage(nint handle, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x8051)
        {
            Dispatcher.BeginInvoke(() => _model.LogDiagnostic($"LAYOUT theme={ViewSettings.Theme} glass={_palette.GlassIntensity} frame={_surface.Backdrop is not null} frames={_glassFrameCount} captureMs={_glassCaptureMs:F1} gpuTier={RenderCapability.Tier >> 16} fit={_fitScale:F4} root={_root.RenderSize} plateScreen={_surface.PointToScreen(new Point())} hidden={_hidden} iconSpan={_strip.IconSpan} source={_glassBackdrop.LastSourceWindows}"));
            handled = true;
        }
        ObserveShellMessage(message,wParam,lParam);
        if(message==0x0047)ScheduleDesktopDrawerOrb();
        if (message is 0x02E0 or 0x007E or 0x001A) Dispatcher.BeginInvoke(PositionDock, DispatcherPriority.Background);
        return 0;
    }
    public void RefreshSystemAppearance()
    {
        _palette = new(ViewSettings);
        SyncHolidayEasterEggSetting();
        Rebuild(); PositionDock();
        if (!_fullscreenActive) SetHidden(false);
        if (ViewSettings.AutoHide && !IsPointerOverDock && _settings?.IsVisible != true) _hideDelay.Start();
    }
    public void PreviewSettings(DockSettings draft)
    {
        var previous = ViewSettings;
        _previewSettings = draft.Copy(); _previewSettings.Normalize();
        bool needRebuild = previous.Edge != ViewSettings.Edge
            || !string.Equals(previous.MonitorDevice, ViewSettings.MonitorDevice, StringComparison.OrdinalIgnoreCase)
            || previous.ShowRunningApps != ViewSettings.ShowRunningApps
            || previous.ShowRecentApps != ViewSettings.ShowRecentApps
            || previous.RecentLimit != ViewSettings.RecentLimit
            || previous.HideTaskbarApplications != ViewSettings.HideTaskbarApplications
            || previous.InterfaceTheme != ViewSettings.InterfaceTheme
            || !string.Equals(previous.Language, ViewSettings.Language, StringComparison.OrdinalIgnoreCase);
        if (needRebuild)
        {
            RefreshSystemAppearance();
            return;
        }
        _palette = new(ViewSettings);
        SyncDockMusicLyricsSetting();
        SyncHolidayEasterEggSetting();
        SyncNotificationSettings();
        bool sizeChanged = Math.Abs(previous.IconSize - ViewSettings.IconSize) > 0.01;
        bool layoutChanged = sizeChanged
            || Math.Abs(previous.Spacing - ViewSettings.Spacing) > 0.01
            || Math.Abs(previous.Magnification - ViewSettings.Magnification) > 0.01
            || Math.Abs(previous.HoverLift - ViewSettings.HoverLift) > 0.01
            || Math.Abs(previous.EdgeDistance - ViewSettings.EdgeDistance) > 0.01
            || Math.Abs(previous.BounceHeight - ViewSettings.BounceHeight) > 0.01
            || previous.Animations != ViewSettings.Animations;
        if (layoutChanged)
        {
            _strip.IconSize = ViewSettings.IconSize;
            _strip.Gap = ViewSettings.Spacing - 10;
            _strip.Magnification = ViewSettings.Magnification;
            _strip.HoverLift = ViewSettings.HoverLift;
            _strip.EdgeDistance = ViewSettings.EdgeDistance;
            _strip.BounceHeadroom = ViewSettings.BounceHeight;
            _strip.Animate = ViewSettings.Animations && !_palette.ReducedMotion;
            if (sizeChanged)
            {
                foreach (var tile in _strip.Children.OfType<DockTile>()) tile.UpdateIconSize(ViewSettings.IconSize);
                ResizeLaunchpadButton(ViewSettings.IconSize);
                foreach (var sep in _separators)
                {
                    sep.Border.Width = _strip.Vertical ? ViewSettings.IconSize * .75 : 1;
                    sep.Border.Height = _strip.Vertical ? 1 : ViewSettings.IconSize * .75;
                    sep.Border.Margin = _strip.Vertical ? new Thickness(0) : new Thickness(0, (ViewSettings.Edge == DockEdge.Top ? 8 : 3) + ViewSettings.IconSize * .125, 0, 0);
                }
                if (_dockMusic is not null && _strip.Children.Contains(_dockMusic))
                {
                    _dockMusic.Configure(ViewSettings.IconSize, _strip.Vertical, ViewSettings.Animations && !_palette.ReducedMotion, _palette.CornerRadius, DockSurface.SmoothCornerExponent(_palette.CornerRadius), ViewSettings.ShowDockMusicLyrics);
                    DockStrip.SetMainLength(_dockMusic, _dockMusic.LayoutLength);
                }
            }
            PositionDock();
        }
        UpdateSurface();
        if (!_fullscreenActive) SetHidden(false);
    }
    public void PreviewGlass(DockSettings draft)
    {
        _previewSettings = draft.Copy(); _previewSettings.Normalize(); _palette = new(ViewSettings);
        SyncDockMusicLyricsSetting();
        SyncHolidayEasterEggSetting();
        SyncNotificationSettings();
        UpdateSurface();
    }
    public void CancelPreview()
    {
        if (_previewSettings is null) return;
        bool languageChanged = _previewSettings.Language != _model.Settings.Language;
        _previewSettings = null;
        if (languageChanged)
        {
            UiText.SetLanguage(_model.Settings.Language);
            if (_launchpad is { IsVisible: false } lp) lp.Close();
            if (_desktopDrawer is { IsVisible: false } dr) dr.Close();
            RefreshLocalizedChrome();
        }
        if (!_closing) RefreshSystemAppearance();
    }
    internal void SwitchLiveLanguage(DockSettings draft, int page)
    {
        if (_closing) return;
        var copy = draft.Copy();
        copy.Normalize();
        UiText.SetLanguage(copy.Language);
        if (_launchpad is { IsVisible: false } lp) lp.Close();
        if (_desktopDrawer is { IsVisible: false } dr) dr.Close();
        RefreshLocalizedChrome();
        Dispatcher.BeginInvoke(() => { if (!_closing) ReopenSettings(copy, page); }, DispatcherPriority.Background);
    }
    public bool CommitSettings(DockSettings draft)
    {
        string? previousStartup;
        bool startupChanged=false;
        try
        {
            previousStartup=StartupRegistration.ReadCommand();
            // Rebuild the startup command only when its switch changes; preserve an existing registration during ordinary saves.
            string? requested=previousStartup;
            if(draft.StartWithWindows!=(previousStartup is not null))requested=draft.StartWithWindows?StartupRegistration.CurrentCommand(_model.DataDirectory):null;
            startupChanged=requested!=previousStartup;
            if(startupChanged)StartupRegistration.WriteCommand(requested);
        }
        catch(Exception ex){ShowError(LocalizedText.Get("无法更新开机自启：")+ex.Message);return false;}
        bool wasAutoCollect = _model.Settings.AutoCollectDesktopOnStartup;
        if (!_model.TryApplyPreferences(draft)) { if(startupChanged)try{StartupRegistration.WriteCommand(previousStartup);}catch(Exception ex){_model.LogDiagnostic(LocalizedText.Get("恢复开机自启设置失败"),ex);} return false; }
        _previewSettings = null;
        if (draft.AutoCollectDesktopOnStartup && !wasAutoCollect)
        {
            _ = System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    if (DesktopDrawerAttributes.CollectDesktopToDrawer(_model.DataDirectory, allowElevation: true) > 0)
                        Dispatcher.BeginInvoke(() => { if (!_closing) _desktopDrawer?.ReloadFromDisk(); });
                }
                catch (Exception ex) { _model.LogDiagnostic("Auto-collect desktop files to drawer", ex); }
            });
        }
        SyncHolidayEasterEggSetting(clearDismissedOnEnable: true);
        _model.UpdateWindows(WindowTracker.Snapshot());
        RefreshSystemAppearance();
        return true;
    }
    private void Rebuild()
    {
        if (_dragging || _strip.ReorderingOrSettling) return;
        CloseWindowPreviews();_desktopDrawer?.Close();_desktopDrawer=null;_strip.Children.Clear();_separator=null;_separators.Clear();
        _strip.IconSize = ViewSettings.IconSize;
        _strip.Gap = ViewSettings.Spacing - 10;
        _strip.Magnification = ViewSettings.Magnification;
        _strip.HoverLift = ViewSettings.HoverLift;
        _strip.EdgeDistance = ViewSettings.EdgeDistance;
        _strip.ReflectionExtent = 0;
        _strip.BounceHeadroom = ViewSettings.BounceHeight;
        _strip.Animate = ViewSettings.Animations && !_palette.ReducedMotion;
        _strip.Vertical = ViewSettings.Edge is DockEdge.Left or DockEdge.Right;
        _strip.RightEdge = ViewSettings.Edge == DockEdge.Right;
        _strip.TopEdge = ViewSettings.Edge == DockEdge.Top;
        _strip.Children.Add(CreateLaunchpadButton());
        if (_model.DisplayItems.Any()) _strip.Children.Add(CreateDockSeparator());
        bool divided = false,hasRecent=false;
        foreach (var item in _model.DisplayItems)
        {
            if ((!divided && (!item.IsPinned || item.Pin.Kind == ItemKind.RecycleBin))||(item.Pin.Kind==ItemKind.RecycleBin&&hasRecent))
            {
                divided=true;if(_strip.Children.OfType<DockTile>().Any()){
                _strip.Children.Add(CreateDockSeparator());}

            }
            if(!item.IsPinned&&item.Pin.Kind!=ItemKind.RecycleBin)hasRecent=true;
            if(item.Pin.Kind==ItemKind.RecycleBin)AttachDockMusic();
            var tile = new DockTile(item, _palette, ViewSettings);
            tile.MouseEnter+=(_,_)=>QueueWindowPreviews(tile);
            tile.MouseMove+=(_,_)=>QueueWindowPreviews(tile);
            tile.PreviewMouseWheel+=(_,e)=>{if(_windowPreviews?.IsOpen==true&&_previewCandidate==tile){_windowPreviews.Scroll(e.Delta);e.Handled=true;}};
            tile.Invoked += () => ActivateItem(item, tile);
            tile.ContextMenu = BuildItemMenu(item); DockMenuStyle.PlaceBeside(tile.ContextMenu, ViewSettings.Edge, tile);
            tile.PreviewMouseLeftButtonDown += (_, e) => { _dragStart = e.GetPosition(this); _dragSource = item; };
            tile.QueryContinueDrag += (_, e) =>
            {
                // The dock deliberately avoids foreground activation. Check the physical
                // Escape state as well as OLE's translated keyboard state in that case.
                if (e.EscapePressed || (NativeMethods.GetAsyncKeyState(0x1B) & 0x8000) != 0)
                {
                    e.Action = DragAction.Cancel; e.Handled = true;
                }
            };
            tile.PreviewMouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed || _dragSource != item || !item.IsPinned || item.Pin.Kind == ItemKind.RecycleBin) return;
                var position = e.GetPosition(this);
                if ((position - _dragStart).Length < 7) return;
                _dragging = true; _dropCommitted = false; _strip.BeginReorder(tile);
                try { DragDrop.DoDragDrop(tile, new DataObject("DockForWindows.ItemId", item.Pin.Id), DragDropEffects.Move); }
                finally
                {
                    _dragging = false; _dragSource = null;
                    _strip.EndReorder(_dropCommitted, Rebuild);
                }
            };
            tile.MouseLeftButtonUp += (_, e) =>
            {
                if (_dragSource == item && !_dragging && (e.GetPosition(this) - _dragStart).Length < 7) tile.Invoke();
                _dragSource = null; e.Handled = true;
            };
            tile.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { tile.Invoke(); e.Handled = true; } };
            tile.DragOver += (_, e) =>
            {
                if (e.Data.GetDataPresent("DockForWindows.ItemId"))
                {
                    bool canSwap = item.IsPinned && item.Pin.Kind != ItemKind.RecycleBin;
                    e.Effects = canSwap ? DragDropEffects.Move : DragDropEffects.None;
                    if (canSwap) _strip.PreviewSwap(tile);
                    e.Handled = true;
                }
            };
            tile.DragLeave += (_, _) => tile.BorderBrush = Brushes.Transparent;
            tile.Drop += (_, e) =>
            {
                tile.BorderBrush = Brushes.Transparent;
                if (e.Data.GetData("DockForWindows.ItemId") is string id)
                {
                    if (_dragging && _dragSource?.Pin.Id == id && item.IsPinned && item.Pin.Kind != ItemKind.RecycleBin)
                    {
                        _strip.PreviewSwap(tile, true);
                        _dropCommitted = _model.ApplyPinnedOrder(_strip.PreviewPinnedOrder());
                    }
                    e.Handled = true;
                }
            };
            _strip.Children.Add(tile);
        }
        UpdateSurface();
        SyncNotificationSettings();
        _root.ContextMenu = BuildBackgroundMenu();
        _strip.InvalidateMeasure();
        if (IsLoaded) PositionDock();
    }
    private Grid CreateDockSeparator()
    {
        var divider = new Grid { IsHitTestVisible = false };
        var separator=new Border { Background = (ViewSettings.Theme == DockTheme.Frosted ? _palette.Indicator : _palette.Text).CloneCurrentValue(), Opacity = .35, Width = _strip.Vertical ? ViewSettings.IconSize * .75 : 1, Height = _strip.Vertical ? 1 : ViewSettings.IconSize * .75, VerticalAlignment = _strip.Vertical ? VerticalAlignment.Center : VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, Margin = _strip.Vertical ? new Thickness(0) : new Thickness(0, (ViewSettings.Edge == DockEdge.Top ? 8 : 3) + ViewSettings.IconSize * .125, 0, 0) };divider.Children.Add(separator);RegisterSeparator(separator);
        DockStrip.SetIsSeparator(divider, true);
        return divider;
    }

    private void UpdateSurface()
    {
        DockPopupGlass.ApplyMaterial(_surface, ViewSettings, _palette);
        _surface.CornerExponent = DockSurface.SmoothCornerExponent(_surface.Radius);
        _dockMusic?.SetCorners(_surface.Radius,_surface.CornerExponent);
        _surface.GlassIntensity = Math.Min(1.15, _surface.GlassIntensity * 1.15);
        if (!_palette.ShadowEnabled)
        {
            _surface.Effect = null;
        }
        else if (_surface.Effect is DropShadowEffect shadow)
        {
            if (Math.Abs(shadow.BlurRadius - _palette.ShadowBlur) > 0.01) shadow.BlurRadius = _palette.ShadowBlur;
            if (Math.Abs(shadow.Opacity - _palette.ShadowOpacity) > 0.001) shadow.Opacity = _palette.ShadowOpacity;
        }
        else
        {
            _surface.Effect = new DropShadowEffect { BlurRadius = _palette.ShadowBlur, ShadowDepth = 5, Opacity = _palette.ShadowOpacity, Color = Colors.Black, RenderingBias = RenderingBias.Performance };
        }
        _surface.InvalidateVisual();
        if (ViewSettings.Theme is DockTheme.Glass or DockTheme.Frosted)
            WakeGlassRealtime();
        DockGlassMenu.RefreshMaterial(_openDockMenu);
        _notificationBanners?.RefreshMaterial(ViewSettings, _palette);
        UpdateDesktopDrawerMaterial();
    }
    private async void ActivateItem(DockItem item, DockTile tile)
    {
        try
        {
            CloseWindowPreviews();
            if (_launchpad is { IsVisible: true, Dismissing: false } lp) lp.SetOpen(false);
            if (_desktopDrawer is { IsVisible: true, IsExpanded: true } dr) dr.SetOpen(false);
            ClearItemNotifications(item);
            tile.Bounce(ViewSettings.Animations && !_palette.ReducedMotion, ViewSettings.BounceHeight, ViewSettings.BounceDuration);
            UpdateClickThrough();
            if (item.IsRunning)
            {
                var windows = item.Windows;
                var foreground=WindowTracker.ForegroundWindow;var owner=foreground==0?0:GetAncestor(foreground,3);
                var active=windows.FirstOrDefault(w=>w.Handle==foreground||w.Handle==owner);
                if(active is not null&&!NativeMethods.IsIconic(active.Handle)){foreach(var window in windows)if(NativeMethods.IsWindow(window.Handle)&&!NativeMethods.IsIconic(window.Handle))NativeMethods.ShowWindowAsync(window.Handle,6);}
                else ActivateTrackedWindow(windows[0]);
            }
            else await _launcher.LaunchAsync(item.Pin);
            if (!_closing) _tracker.Refresh();
        }
        catch (Exception ex) { if (!_closing) ShowError(ex.Message); }
    }
    private ContextMenu NewMenu(bool bubbleTail = false)
    {
        var menu = new ContextMenu { FontSize = 13 };
        DockGlassMenu.Attach(menu, () => ViewSettings, () => _palette, bubbleTail, () => ViewSettings.Edge);
        menu.Opened += (_, _) => { DockGlassMenu.RefreshMaterial(menu); CloseWindowPreviews(); _openDockMenu = menu; _menuOpen = true; _hideDelay.Stop(); WatchPopupClicks(); };
        menu.Closed += (_, _) => { if (_openDockMenu == menu) _openDockMenu = null; WatchPopupClicks(); _menuOpen = false; _hitRegionDirty = true; UpdateClickThrough(); if (ViewSettings.AutoHide && !IsPointerOverDock) _hideDelay.Start(); };
        return menu;
    }
    private static void AddMenu(ContextMenu menu, string label, Action action)
    {
        var entry = new MenuItem { Header = label, Padding = new Thickness(10, 6, 10, 6) };
        entry.Click += (_, _) => action(); menu.Items.Add(entry);
    }
    private ContextMenu BuildBackgroundMenu()
    {
        var menu = NewMenu();
        menu.Opened += (_, _) =>
        {
            menu.Items.Clear();
            AddMenu(menu, LocalizedText.Get("添加应用与文件…"), AddApplication);
            AddMenu(menu, LocalizedText.Get("添加文件夹…"), AddFolder);
            AddMenu(menu, LocalizedText.Get("重新加载图标"), () => _ = _model.LoadIconsAsync(true));
            menu.Items.Add(new Separator());
            var dndItem = new MenuItem
            {
                Header = ViewSettings.NotificationDoNotDisturb
                    ? LocalizedText.Get("关闭勿扰模式")
                    : LocalizedText.Get("开启勿扰模式（隐藏红点）"),
                Padding = new Thickness(10, 6, 10, 6)
            };
            dndItem.Click += (_, _) => ToggleDoNotDisturb();
            menu.Items.Add(dndItem);
            if (HasAnyUnreadBadges())
                AddMenu(menu, LocalizedText.Get("清除全部红点"), ClearAllNotifications);
            menu.Items.Add(new Separator());
            AddMenu(menu, LocalizedText.Get("程序坞设置…"), OpenSettings);
            menu.Items.Add(new Separator());
            AddMenu(menu, LocalizedText.Get("退出程序坞"), () => Application.Current.Shutdown());
        };
        return menu;
    }
    private ContextMenu BuildItemMenu(DockItem item)
    {
        var menu = NewMenu(bubbleTail: true); DockMenuStyle.PlaceBeside(menu, ViewSettings.Edge);
        // Populate window choices when opened so the list cannot remain stale. Order as on a Mac: the windows, then
        // what to do with the app, then this icon's options, then the Dock's settings (audit W03-01).
        menu.Opened += (_, _) =>
        {
            menu.Items.Clear();
            foreach (var window in item.Windows)
            {
                string label = window.Title.Length > 40 ? window.Title[..18] + "…" + window.Title[^18..] : window.Title;
                AddMenu(menu, label, () => { if (!WindowTracker.Activate(window)) ShowError(LocalizedText.Get("Windows 暂未允许激活此窗口。")); });
            }
            if (item.IsRunning) menu.Items.Add(new Separator());
            bool hasOptions = false;
            if ((item.UnreadCount > 0 || item.NeedsAttention) && !ViewSettings.NotificationDoNotDisturb)
            {
                AddMenu(menu, LocalizedText.Get("清除红点"), () => ClearItemNotifications(item));
                hasOptions = true;
            }
            if (item.Pin.Kind != ItemKind.RecycleBin) { AddMenu(menu, item.IsPinned ? LocalizedText.Get("从程序坞取消固定") : LocalizedText.Get("固定到程序坞"), () => { if (item.IsPinned) _model.Remove(item); else _model.Pin(item); }); hasOptions = true; }
            if (File.Exists(item.Pin.Target)) { AddMenu(menu, LocalizedText.Get("在资源管理器中显示"), () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "/select,\"" + item.Pin.Target + "\"") { UseShellExecute = true })); hasOptions = true; }
            if (hasOptions) menu.Items.Add(new Separator());
            AddMenu(menu, LocalizedText.Get("程序坞设置…"), OpenSettings);
            menu.Items.Add(new Separator());
            AddMenu(menu, LocalizedText.Get("打开"), async () => { try { await _launcher.LaunchAsync(item.Pin); if (!_closing) _tracker.Refresh(); } catch (Exception ex) { if (!_closing) ShowError(ex.Message); } });
            if(LaunchService.CanCreateNewWindow(item.Pin))AddMenu(menu,LocalizedText.Get("新建窗口"),()=>NewApplicationWindow(item));
            if (item.IsRunning) AddMenu(menu, item.Windows.Count == 1 ? LocalizedText.Get("关闭窗口") : LocalizedText.Format($"关闭全部 {item.Windows.Count} 个窗口"), () => { foreach (var window in item.Windows) WindowTracker.Close(window); });
        };
        return menu;
    }
    public void AddApplication()
    {
        SetHidden(false);
        var picker = new Microsoft.Win32.OpenFileDialog { Title = LocalizedText.Get("选择应用、快捷方式或文件"), Filter = LocalizedText.Get("所有文件 (*.*)|*.*|应用与快捷方式 (*.exe;*.lnk)|*.exe;*.lnk"), Multiselect = true, DereferenceLinks = false };
        _menuOpen = true;
        try { if (picker.ShowDialog() == true) _ = _model.AddAsync(picker.FileNames); }
        finally { _menuOpen = false; }
    }
    public void AddFolder()
    {
        var picker = new Microsoft.Win32.OpenFolderDialog { Title = LocalizedText.Get("选择要固定的文件夹"), Multiselect = true };
        _menuOpen = true;
        try { if (picker.ShowDialog() == true) _ = _model.AddAsync(picker.FolderNames); }
        finally { _menuOpen = false; }
    }
    private static void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }
    private async void OnExternalDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) { await _model.AddAsync(paths); e.Handled = true; }
    }
    public void OpenSettings()
    {
        Reveal();
        if (_settings is not null) { _settings.RestoreFromTray(); return; }
        _settings = new SettingsWindow(this, _palette);
        _settings.Closed += (_, _) => { _settings = null; CancelPreview(); if (!_closing && ViewSettings.AutoHide && !IsPointerOverDock) _hideDelay.Start(); };
        _settings.Show(); _settings.Activate();
    }

    internal void ReopenSettings(DockSettings draft, int page)
    {
        if (_closing) return;
        var previous = _settings;
        double left = previous?.Left ?? double.NaN, top = previous?.Top ?? double.NaN;
        double width=previous?.Width??double.NaN,height=previous?.Height??double.NaN;
        var windowState=previous?.WindowState??WindowState.Normal;
        var navigation=previous?.CaptureNavigationState();
        previous?.ClosePermanently();
        _settings = new SettingsWindow(this, new Palette(draft), draft, page);
        if(navigation?.Section==page)_settings.RestoreNavigationState(navigation);
        if(double.IsFinite(width)&&double.IsFinite(height)){_settings.Width=width;_settings.Height=height;}
        _settings.WindowState=windowState;
        _settings.Closed += (_, _) => { _settings = null; CancelPreview(); };
        if (double.IsFinite(left) && double.IsFinite(top)) { _settings.WindowStartupLocation = WindowStartupLocation.Manual; _settings.Left = left; _settings.Top = top; }
        PreviewSettings(draft); _settings.Show(); _settings.Activate();
    }
    public void RefreshSettingsAppearance() => _settings?.RefreshInterfaceAppearance();
    internal void SetUsageNoticeDismissed(bool dismissed)
    {
        if (_model.Settings.DismissedUsageNotice == dismissed) return;
        _model.Settings.DismissedUsageNotice = dismissed;
        try { _model.Save(); } catch (Exception ex) { _model.LogDiagnostic(LocalizedText.Get("保存偏好失败"), ex); }
    }
    // Called by Program after an unhandled UI fault it decided to survive. Closes the transient surfaces
    // whose state may be inconsistent; the Dock itself, its data and any open settings draft are kept.
    internal void RecoverFromUiFault()
    {
        try { CloseWindowPreviews(); if (_openDockMenu is { IsOpen: true } menu) menu.IsOpen = false; } catch (Exception error) { _model.LogDiagnostic(LocalizedText.Get("关闭程序坞弹出层失败"), error); }
        _strip.ResetHover();
    }
    public void Reveal() { Show(); SetHidden(false); _hideDelay.Stop(); if (ViewSettings.AutoHide) _hideDelay.Start(); }
    public void ShowError(string message)
    {
        SetHidden(false); _menuOpen = true;
        try { MessageBox.Show(message, "DockForWindows", MessageBoxButton.OK, MessageBoxImage.Information); }
        finally { _menuOpen = false; }
    }
    public void PositionDock()
    {
        if (!IsLoaded || _positioning) return;
        _positioning = true;
        try
        {
            _screen = Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == ViewSettings.MonitorDevice) ?? Forms.Screen.PrimaryScreen!;
            var area = _screen.WorkingArea;
            var handle = new WindowInteropHelper(this).Handle;
            // Move first, then obtain this window's effective DPI on its target display.
            if (Forms.Screen.FromHandle(handle).DeviceName != _screen.DeviceName)
                NativeMethods.SetWindowPos(handle, 0, area.Left + 20, area.Top + 20, 0, 0, 0x0015);
            double dpi = NativeMethods.GetDpiForWindow(handle) / 96d;
            if (dpi <= 0) dpi = 1;
            bool vertical = ViewSettings.Edge is DockEdge.Left or DockEdge.Right;
            bool topEdge = ViewSettings.Edge == DockEdge.Top;
            _scroll.Margin = vertical ? new Thickness(0,12,0,12) : new Thickness(16,0,16,0);
            _scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            _scroll.VerticalScrollBarVisibility = vertical ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled;
            _scroll.ScrollToHorizontalOffset(0); _scroll.ScrollToVerticalOffset(0);
            _fitTransform.ScaleX = _fitTransform.ScaleY = 1;
            _strip.EdgeDistance = ViewSettings.EdgeDistance;
            _strip.InvalidateMeasure();
            _strip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var screenBounds = _screen.Bounds;
            // Rotate the same plate at the same scale. A shorter side scrolls along its length.
            double centerAlong = vertical ? screenBounds.Top + screenBounds.Height / 2d : screenBounds.Left + screenBounds.Width / 2d;
            double symmetricRoom = vertical ? area.Height : 2 * Math.Min(centerAlong - area.Left, area.Right - centerAlong);
            double available = symmetricRoom / dpi - 64 - DrawerOrbDiameter - DrawerOrbGap;
            double reserve=MusicLayoutReserve;double desired = (vertical ? _strip.DesiredSize.Height : _strip.DesiredSize.Width)+reserve;
            _fitScale = Math.Min(1, Math.Max(1, available) / Math.Max(1, desired));
            if (vertical) _fitScale = Math.Min(_fitScale, Math.Max(.1, (area.Width / dpi - 240 - DrawerPanelGap - 16) / (ViewSettings.IconSize + 28)));
            _fitTransform.ScaleX = _fitTransform.ScaleY = _fitScale;
            _strip.EdgeDistance = DockPlateEdgeInset / _fitScale;
            _strip.InvalidateMeasure();
            _strip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double scaledReserve=reserve*_fitScale;
            Width = Math.Max(100, Math.Min(_strip.DesiredSize.Width + 32+(vertical?0:scaledReserve), area.Width / dpi - 32 - (vertical ? 0 : DrawerOrbDiameter + DrawerOrbGap)));
            Height = Math.Max(80, Math.Min(_strip.DesiredSize.Height + (vertical ? 24+scaledReserve : 0), area.Height / dpi - 32 - (vertical ? DrawerOrbDiameter + DrawerOrbGap : 0)));
            _surface.Width = vertical ? (ViewSettings.IconSize + 28) * _fitScale : Math.Max(1, Math.Min(Width - 32, (_strip.RestingLength + 16) * _fitScale));
            _surface.Height = vertical ? Math.Max(1, Math.Min(Height - 24, (_strip.RestingLength + 16) * _fitScale)) : (ViewSettings.IconSize + 28) * _fitScale;
            _surface.VerticalAlignment = vertical ? VerticalAlignment.Center : (topEdge ? VerticalAlignment.Top : VerticalAlignment.Bottom);
            _surface.HorizontalAlignment = ViewSettings.Edge == DockEdge.Left ? HorizontalAlignment.Left : ViewSettings.Edge == DockEdge.Right ? HorizontalAlignment.Right : HorizontalAlignment.Center;
            // Plate placement is independent of hover scale, lift and reflections.
            _surface.Margin = ViewSettings.Edge switch
            {
                DockEdge.Left => new Thickness(DockPlateEdgeInset, 0, 0, 0),
                DockEdge.Right => new Thickness(0, 0, DockPlateEdgeInset, 0),
                DockEdge.Top => new Thickness(0, ViewSettings.EdgeDistance, 0, 0),
                _ => new Thickness(0, 0, 0, ViewSettings.EdgeDistance)
            };
            int width = (int)Math.Round(Width * dpi), height = (int)Math.Round(Height * dpi);
            int x = ViewSettings.Edge == DockEdge.Left ? area.Left : ViewSettings.Edge == DockEdge.Right ? area.Right - width : area.Left + (int)Math.Round((area.Width - width - (DrawerOrbDiameter + DrawerOrbGap) * dpi) / 2);
            int y = vertical ? area.Top + (int)Math.Round((area.Height - height - (DrawerOrbDiameter + DrawerOrbGap) * dpi) / 2) : (topEdge ? area.Top : area.Bottom - height);
            NativeMethods.SetWindowPos(handle, new nint(-1), x, y, width, height, 0x0010);
            bool remainHidden = _hidden;_dockMusic?.SetHostActive(!remainHidden);
            _hidden = false; _slide.BeginAnimation(TranslateTransform.XProperty, null); _slide.BeginAnimation(TranslateTransform.YProperty, null);
            _slide.X = _slide.Y = 0;
            _strip.IsHitTestVisible = !remainHidden;
            if (remainHidden)
            {
                _hidden = true;
                double displacement = vertical ? Width + 12 : Height + 12;
                if (ViewSettings.Edge is DockEdge.Left or DockEdge.Top) displacement = -displacement;
                _slide.SetValue(vertical ? TranslateTransform.XProperty : TranslateTransform.YProperty, displacement);
                _root.Opacity = 0;
                if (_fullscreenActive) { Topmost = false; if (_drawerOrb is not null) _drawerOrb.Topmost = false; }
                ComposedPopupSurface.SetClickThrough(this, true);
                ComposedPopupSurface.SetClickThrough(_drawerOrb, true);
                ComposedPopupSurface.SetHitRegion(this, empty: true);
                ComposedPopupSurface.SetHitRegion(_drawerOrb, empty: true);
            }
            _hitRegionDirty = true;
            WakeGlassRealtime();
            Dispatcher.BeginInvoke(() => { UpdatePlateSpan(_strip.IconSpan); UpdateClickThrough(); _notificationBanners?.RepositionForDock(); EnsureWindowLayerOrder(); }, DispatcherPriority.Render);
            PositionDesktopDrawerOrb();
            UpdateClickThrough();
            _notificationBanners?.RepositionForDock();
            _notificationBanners?.EnsureAboveDock();
        }
        finally { _positioning = false; }
    }
    private void UpdatePlateSpan(Rect iconSpan)
    {
        if (!IsLoaded || iconSpan.IsEmpty) return;
        var span = _strip.TransformToAncestor(_root).TransformBounds(iconSpan);
        bool vertical = ViewSettings.Edge is DockEdge.Left or DockEdge.Right;
        double room = vertical ? _root.ActualHeight : _root.ActualWidth;
        double length = Math.Min(room, (vertical ? span.Height : span.Width) + 28 * _fitScale);
        if (length <= 0) return;
        double start = (room - length) / 2;
        var margin = ViewSettings.Edge == DockEdge.Top
            ? new Thickness(start, ViewSettings.EdgeDistance, 0, 0)
            : new Thickness(start, 0, 0, ViewSettings.EdgeDistance);
        bool changed = false;
        if (vertical)
        {
            _surface.VerticalAlignment = VerticalAlignment.Top;
            if (Math.Abs(_surface.Height - length) > .02) { _surface.Height = length; changed = true; }
            margin = ViewSettings.Edge == DockEdge.Left ? new Thickness(DockPlateEdgeInset, start, 0, 0) : new Thickness(0, start, DockPlateEdgeInset, 0);
        }
        else
        {
            _surface.HorizontalAlignment = HorizontalAlignment.Left;
            if (Math.Abs(_surface.Width - length) > .02) { _surface.Width = length; changed = true; }
        }
        if (_surface.Margin != margin) { _surface.Margin = margin; changed = true; }
        if (!changed) return;
        SyncMusicLightHostGeometry(_surface.OutlineGeometry);
        UpdateMusicLightBounds();
        _hitRegionDirty = true;
        ScheduleHolidayOrnamentPosition();
        ScheduleDesktopDrawerOrb();
        UpdateClickThrough();
    }
    private void SetHidden(bool hidden)
    {
        if (!ContextAutoHide && !_fullscreenActive) hidden = false;
        _dockMusic?.SetHostActive(!hidden);
        if (_hidden == hidden) return;
        _hidden = hidden;
        _hitRegionDirty = true;
        if (hidden) { SetDrawerDropExpanded(false); SetDrawerOrbHover(false); }
        ScheduleDesktopDrawerOrb();
        bool vertical = ViewSettings.Edge is DockEdge.Left or DockEdge.Right;
        double displacement = hidden ? (vertical ? Width + 12 : Height + 12) : 0;
        if (ViewSettings.Edge is DockEdge.Left or DockEdge.Top) displacement *= -1;
        var property = vertical ? TranslateTransform.XProperty : TranslateTransform.YProperty;
        _slide.BeginAnimation(vertical ? TranslateTransform.YProperty : TranslateTransform.XProperty, null);
        if (!hidden)
        {
            Topmost = true; if (_drawerOrb is not null) _drawerOrb.Topmost = true;
            WakeGlassRealtime();
            _drawerOrbGlass?.ResumeFromHidden();
            EnsureWindowLayerOrder(forceDockTopmost: true);
        }
        double currentOpacity = _root.Opacity;
        double currentDisplacement = (double)_slide.GetValue(property);
        _root.BeginAnimation(OpacityProperty, null); _root.Opacity = currentOpacity;
        if (ViewSettings.Animations && !_palette.ReducedMotion)
        {
            var duration = TimeSpan.FromMilliseconds((hidden ? 440 : 540) / 1.18);
            var animation = new DoubleAnimation(currentDisplacement, displacement, duration) { EasingFunction = new QuinticEase { EasingMode = hidden ? EasingMode.EaseInOut : EasingMode.EaseOut }, FillBehavior = FillBehavior.HoldEnd };
            animation.Completed += (_, _) =>
            {
                if (!_hidden) return;
                if (_fullscreenActive) { Topmost = false; if (_drawerOrb is not null) _drawerOrb.Topmost = false; }
                ComposedPopupSurface.SetHitRegion(this, empty: true);
                ComposedPopupSurface.SetHitRegion(_drawerOrb, empty: true);
                StopGlassRendering();
                RequestGlassTrim(dropBuffers: true);
                _drawerOrbGlass?.PauseForHidden();
                MemoryTrimService.ScheduleTrim(Dispatcher, 1800, CanTrimIdleMemory);
            };
            _slide.BeginAnimation(property, animation);
            _root.BeginAnimation(OpacityProperty, new DoubleAnimation(hidden ? 0 : 1, duration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }, FillBehavior = FillBehavior.HoldEnd });
        }
        else
        {
            _slide.BeginAnimation(property, null); _slide.SetValue(property, displacement); _root.Opacity = hidden ? 0 : 1;
            if (hidden)
            {
                if (_fullscreenActive) { Topmost = false; if (_drawerOrb is not null) _drawerOrb.Topmost = false; }
                ComposedPopupSurface.SetHitRegion(this, empty: true);
                ComposedPopupSurface.SetHitRegion(_drawerOrb, empty: true);
                StopGlassRendering();
                RequestGlassTrim(dropBuffers: true);
                _drawerOrbGlass?.PauseForHidden();
                MemoryTrimService.ScheduleTrim(Dispatcher, 1800, CanTrimIdleMemory);
            }
        }
        _strip.IsHitTestVisible = !hidden;
        if (hidden)
        {
            _strip.ResetHover();
            ComposedPopupSurface.SetClickThrough(this, true);
            ComposedPopupSurface.SetClickThrough(_drawerOrb, true);
        }
        UpdateClickThrough();
    }
    private bool CanTrimIdleMemory() => !_closing && !_dragging && !_menuOpen && !IsPointerOverDock && !IsLaunchpadOpen &&
        !_strip.IsHoverOrAnimating &&
        _desktopDrawer?.IsExpanded != true && _settings?.IsVisible != true && _windowPreviews?.IsOpen != true;
    private bool AnyTileBouncing()
    {
        var children = _strip.Children;
        for (int i = 0; i < children.Count; i++)
            if (children[i] is DockTile { IsBouncing: true }) return true;
        return false;
    }
    private Int32Rect ComputeDockHitRegion(NativeMethods.WindowRect winRect)
    {
        int winW = Math.Max(0, winRect.Right - winRect.Left), winH = Math.Max(0, winRect.Bottom - winRect.Top);
        if (winW == 0 || winH == 0 || PresentationSource.FromVisual(_surface) is null || _surface.ActualWidth <= 0 || _surface.ActualHeight <= 0)
            return default;
        double dpi = Math.Max(.5, VisualTreeHelper.GetDpi(this).DpiScaleX);
        var s1 = _surface.PointToScreen(new Point(0, 0));
        var s2 = _surface.PointToScreen(new Point(_surface.ActualWidth, _surface.ActualHeight));
        int pad = _palette.ShadowEnabled ? (int)Math.Ceiling((_palette.ShadowBlur + 6) * dpi) : (int)Math.Ceiling(2 * dpi);
        int padTop = _palette.ShadowEnabled ? (int)Math.Ceiling(Math.Max(6, _palette.ShadowBlur * .6) * dpi) : (int)Math.Ceiling(2 * dpi);
        double left = s1.X - pad, top = s1.Y - padTop, right = s2.X + pad, bottom = s2.Y + pad;
        bool bouncing = AnyTileBouncing();
        bool activeMotion = bouncing || _strip.IsHoverOrAnimating;
        if (!_strip.IconSpan.IsEmpty && PresentationSource.FromVisual(_strip) is not null)
        {
            var i1 = _strip.PointToScreen(_strip.IconSpan.TopLeft);
            var i2 = _strip.PointToScreen(_strip.IconSpan.BottomRight);
            int iconPad = (int)Math.Ceiling(6 * dpi);
            double extraReach = 0;
            if (activeMotion)
            {
                double hoverReach = (ViewSettings.IconSize * Math.Max(0, ViewSettings.Magnification - 1) + ViewSettings.HoverLift + 8) * _fitScale * dpi;
                double bounceReach = bouncing ? (ViewSettings.BounceHeight + 10) * _fitScale * dpi : 0;
                extraReach = hoverReach + bounceReach;
            }
            left = Math.Min(left, i1.X - iconPad - (ViewSettings.Edge == DockEdge.Right ? extraReach : 0));
            top = Math.Min(top, i1.Y - iconPad - (ViewSettings.Edge == DockEdge.Bottom ? extraReach : 0));
            right = Math.Max(right, i2.X + iconPad + (ViewSettings.Edge == DockEdge.Left ? extraReach : 0));
            bottom = Math.Max(bottom, i2.Y + iconPad + (ViewSettings.Edge == DockEdge.Top ? extraReach : 0));
        }
        int x1 = Math.Clamp((int)Math.Floor(left - winRect.Left), 0, winW);
        int y1 = Math.Clamp((int)Math.Floor(top - winRect.Top), 0, winH);
        int x2 = Math.Clamp((int)Math.Ceiling(right - winRect.Left), x1, winW);
        int y2 = Math.Clamp((int)Math.Ceiling(bottom - winRect.Top), y1, winH);
        var current = new Int32Rect(x1, y1, x2 - x1, y2 - y1);
        long now = Environment.TickCount64;
        // Expand SetWindowRgn immediately during hover/bounce so moving icons are never sliced,
        // and hold the expanded region briefly (~90ms, 5-13 frames) after motion settles so DWM presents clean transparent
        // frames before shrinking (eliminating 1-2px ghost top-edge slivers while restoring click-through promptly).
        if (activeMotion)
        {
            if (_hitTestTimer.Interval != HitTestActiveInterval) _hitTestTimer.Interval = HitTestActiveInterval;
            _heldHitRegion = _heldHitRegion.Width > 0 && _heldHitRegion.Height > 0
                ? UnionRect(_heldHitRegion, current)
                : current;
            _hitRegionHoldUntil = now + 90;
            return _heldHitRegion;
        }
        if (now < _hitRegionHoldUntil && _heldHitRegion.Width > 0 && _heldHitRegion.Height > 0)
            return UnionRect(_heldHitRegion, current);
        _heldHitRegion = default;
        return current;
    }
    private static Int32Rect UnionRect(Int32Rect a, Int32Rect b)
    {
        int x1 = Math.Min(a.X, b.X), y1 = Math.Min(a.Y, b.Y);
        int x2 = Math.Max(a.X + a.Width, b.X + b.Width), y2 = Math.Max(a.Y + a.Height, b.Y + b.Height);
        return new Int32Rect(x1, y1, Math.Max(0, x2 - x1), Math.Max(0, y2 - y1));
    }
    private Int32Rect ComputeOrbHitRegion(NativeMethods.WindowRect winRect)
    {
        int winW = Math.Max(0, winRect.Right - winRect.Left), winH = Math.Max(0, winRect.Bottom - winRect.Top);
        var surface = _drawerOrbGlass?.Surface;
        if (winW == 0 || winH == 0 || surface is null || PresentationSource.FromVisual(surface) is null || surface.ActualWidth <= 0 || surface.ActualHeight <= 0)
            return default;
        double dpi = Math.Max(.5, VisualTreeHelper.GetDpi(this).DpiScaleX);
        var o1 = surface.PointToScreen(new Point(0, 0));
        var o2 = surface.PointToScreen(new Point(surface.ActualWidth, surface.ActualHeight));
        int pad = (int)Math.Ceiling(Math.Max(2, _drawerOrbPadding) * dpi);
        int x1 = Math.Clamp((int)Math.Floor(o1.X - pad - winRect.Left), 0, winW);
        int y1 = Math.Clamp((int)Math.Floor(o1.Y - pad - winRect.Top), 0, winH);
        int x2 = Math.Clamp((int)Math.Ceiling(o2.X + pad - winRect.Left), x1, winW);
        int y2 = Math.Clamp((int)Math.Ceiling(o2.Y + pad - winRect.Top), y1, winH);
        return new Int32Rect(x1, y1, x2 - x1, y2 - y1);
    }
    private static Int32Rect CursorCutout(NativeMethods.WindowRect winRect, NativeMethods.Point cursor, Int32Rect visible)
    {
        int cx = cursor.X - winRect.Left, cy = cursor.Y - winRect.Top;
        if (cx < visible.X || cx >= visible.X + visible.Width || cy < visible.Y || cy >= visible.Y + visible.Height) return default;
        return new Int32Rect(cx - 2, cy - 2, 5, 5);
    }
    private void UpdateClickThrough()
    {
        if (_closing || !IsLoaded) return;
        bool hasCursor = NativeMethods.GetCursorPos(out var cursor);
        var dockHandle = _hwnd != 0 ? _hwnd : (_hwnd = new WindowInteropHelper(this).Handle);
        NativeMethods.WindowRect dockWinRect = default;
        bool hasDockRect = dockHandle != 0 && NativeMethods.GetWindowRect(dockHandle, out dockWinRect);
        bool cursorSame = hasCursor && cursor.X == _lastHitCursor.X && cursor.Y == _lastHitCursor.Y;
        bool rectSame = hasDockRect && dockWinRect.Left == _lastDockWinRect.Left && dockWinRect.Top == _lastDockWinRect.Top &&
            dockWinRect.Right == _lastDockWinRect.Right && dockWinRect.Bottom == _lastDockWinRect.Bottom;
        // Skip redundant PointToScreen & SetWindowRgn work when cursor and Dock geometry are stationary.
        if (!_hitRegionDirty && cursorSame && rectSame && !_hidden && !_dragging && !_menuOpen && !_drawerDropExpanded &&
            !_strip.IsHoverOrAnimating && _heldHitRegion.Width == 0 && !AnyTileBouncing())
        {
            if (_hitTestTimer.Interval != HitTestIdleInterval) _hitTestTimer.Interval = HitTestIdleInterval;
            return;
        }
        if (_hitTestTimer.Interval != HitTestActiveInterval) _hitTestTimer.Interval = HitTestActiveInterval;
        if (hasCursor) _lastHitCursor = cursor;
        if (hasDockRect) _lastDockWinRect = dockWinRect;
        _hitRegionDirty = false;
        var screen = new Point(cursor.X, cursor.Y);
        if (_hidden)
        {
            CheckEdge();
            if (!_hidden) return;
            ComposedPopupSurface.SetClickThrough(this, true);
            ComposedPopupSurface.SetClickThrough(_drawerOrb, true);
            if (_root.Opacity <= .04)
            {
                ComposedPopupSurface.SetHitRegion(this, empty: true);
                ComposedPopupSurface.SetHitRegion(_drawerOrb, empty: true);
            }
            else
            {
                _hitRegionDirty = true;
            WakeGlassRealtime();
                if (hasDockRect)
                {
                    var vis = ComputeDockHitRegion(dockWinRect);
                    var extra = ComputeHolidayOrnamentHitRegion(dockWinRect);
                    ComposedPopupSurface.SetHitRegion(this, vis.Width <= 0 || vis.Height <= 0, vis, hasCursor ? CursorCutout(dockWinRect, cursor, vis) : default, extra);
                }
                var orbHandleHidden = _drawerOrbHwnd;
                if (_drawerOrb is not null && orbHandleHidden != 0 && NativeMethods.GetWindowRect(orbHandleHidden, out var orbWinRect))
                {
                    var vis = ComputeOrbHitRegion(orbWinRect);
                    ComposedPopupSurface.SetHitRegion(_drawerOrb, vis.Width <= 0 || vis.Height <= 0, vis, hasCursor ? CursorCutout(orbWinRect, cursor, vis) : default);
                }
            }
            return;
        }
        bool dockHit = _dragging || _menuOpen || (hasCursor && ComposedPopupSurface.Contains(this, _surface, screen));
        ComposedPopupSurface.SetClickThrough(this, !dockHit);
        if (hasDockRect)
        {
            var vis = ComputeDockHitRegion(dockWinRect);
            var extra = ComputeHolidayOrnamentHitRegion(dockWinRect);
            var hole = !dockHit && hasCursor ? CursorCutout(dockWinRect, cursor, vis) : default;
            ComposedPopupSurface.SetHitRegion(this, false, vis, hole, extra);
        }
        if (_drawerOrb is not null)
        {
            bool orbHit = _drawerDropExpanded || (hasCursor && DrawerOrbContains(screen));
            ComposedPopupSurface.SetClickThrough(_drawerOrb, !orbHit);
            var orbHandle = _drawerOrbHwnd != 0 ? _drawerOrbHwnd : (_drawerOrbHwnd = new WindowInteropHelper(_drawerOrb).Handle);
            if (orbHandle != 0 && NativeMethods.GetWindowRect(orbHandle, out var orbWinRect))
            {
                var vis = ComputeOrbHitRegion(orbWinRect);
                var hole = !orbHit && hasCursor ? CursorCutout(orbWinRect, cursor, vis) : default;
                ComposedPopupSurface.SetHitRegion(_drawerOrb, false, vis, hole);
            }
        }
    }
    internal double GetNotificationBottomClearanceDip(Forms.Screen screen)
    {
        if (ViewSettings.Edge != DockEdge.Bottom) return 0;
        if (!string.Equals(_screen.DeviceName, screen.DeviceName, StringComparison.OrdinalIgnoreCase)) return 0;
        if (_hidden && ViewSettings.AutoHide) return 0;
        double plateH = _surface.ActualHeight > 1 ? _surface.ActualHeight : (ViewSettings.IconSize + 28) * _fitScale;
        return Math.Max(0, ViewSettings.EdgeDistance + plateH + 12);
    }

    private bool ShouldReassertDockTopmost(nint dockHandle)
    {
        int selfPid = Environment.ProcessId;
        nint above = NativeMethods.GetWindow(dockHandle, 3); // GW_HWNDPREV
        int checkedCount = 0;
        while (above != 0 && checkedCount < 24)
        {
            checkedCount++;
            if (NativeMethods.IsWindowVisible(above))
            {
                NativeMethods.GetWindowThreadProcessId(above, out uint pid);
                if (pid != (uint)selfPid &&
                    NativeMethods.GetWindowRect(above, out var r) && r.Right > r.Left && r.Bottom > r.Top)
                {
                    _classNameBuf.Clear();
                    NativeMethods.GetClassName(above, _classNameBuf, _classNameBuf.Capacity);
                    if (!_classNameBuf.Equals("#32768") &&
                        !_classNameBuf.Equals("tooltips_class32") &&
                        !_classNameBuf.Equals("IME") &&
                        !_classNameBuf.Equals("MSCTFIME UI") &&
                        !_classNameBuf.Equals("Shell_TrayWnd") &&
                        !_classNameBuf.Equals("Shell_SecondaryTrayWnd"))
                    {
                        return true;
                    }
                }
            }
            above = NativeMethods.GetWindow(above, 3);
        }
        return false;
    }

    // Strict desktop layer order (bottom -> top):
    // 1. All application windows (including fullscreen windows)
    // 2. Dock + Desktop Drawer Orb (same topmost layer)
    // 3. Notifications (always strictly above Dock & Drawer Orb)
    internal void EnsureWindowLayerOrder(bool forceDockTopmost = false)
    {
        if (_closing || !IsLoaded) return;
        bool dockCanPromote = !_hidden && !IsLaunchpadOpen && _desktopDrawer?.IsExpanded != true && !_menuOpen && _windowPreviews?.IsOpen != true;
        nint dockHandle = _hwnd != 0 ? _hwnd : (_hwnd = new WindowInteropHelper(this).Handle);
        bool promotedDock = false;
        if (dockCanPromote && dockHandle != 0 && (forceDockTopmost || ShouldReassertDockTopmost(dockHandle)))
        {
            if (!Topmost) Topmost = true;
            NativeMethods.SetWindowPos(dockHandle, new nint(-1), 0, 0, 0, 0, 0x0213); // HWND_TOPMOST | NOMOVE | NOSIZE | NOACTIVATE | NOOWNERZORDER
            if (_drawerOrb is { IsVisible: true })
            {
                if (!_drawerOrb.Topmost) _drawerOrb.Topmost = true;
                nint orbHandle = _drawerOrbHwnd != 0 ? _drawerOrbHwnd : (_drawerOrbHwnd = new WindowInteropHelper(_drawerOrb).Handle);
                if (orbHandle != 0)
                    NativeMethods.SetWindowPos(orbHandle, new nint(-1), 0, 0, 0, 0, 0x0213);
            }
            promotedDock = true;
        }
        if (promotedDock || (_notificationBanners is not null && _notificationBanners.NeedsZOrderAbove(dockHandle, _drawerOrbHwnd)))
            _notificationBanners?.EnsureAboveDock();
    }

    private void CheckFullscreen()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        bool covered = false;
        if (ViewSettings.HideWhenFullscreen && !_dragging && !_menuOpen && !IsLaunchpadOpen && _desktopDrawer?.IsExpanded != true &&
            foreground != 0 && foreground != _hwnd &&
            (_drawerOrbHwnd == 0 || foreground != _drawerOrbHwnd) &&
            (_launchpad is null || foreground != new WindowInteropHelper(_launchpad).Handle) &&
            (_desktopDrawer is null || foreground != new WindowInteropHelper(_desktopDrawer).Handle) &&
            (_settings is null || foreground != new WindowInteropHelper(_settings).Handle) && !NativeMethods.IsIconic(foreground))
        {
            _classNameBuf.Clear(); NativeMethods.GetClassName(foreground, _classNameBuf, _classNameBuf.Capacity);
            if (_classNameBuf.Equals("#32768") || _classNameBuf.Equals("tooltips_class32")) return;
            if (!IsDesktopClassName(_classNameBuf) &&
                Forms.Screen.FromHandle(foreground).DeviceName == _screen.DeviceName && NativeMethods.GetWindowRect(foreground, out var bounds))
            {
                if (DwmGetWindowAttribute(foreground, 9, out var frame, System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.WindowRect>()) >= 0 &&
                    frame.Right > frame.Left && frame.Bottom > frame.Top)
                    bounds = frame;
                var work = _screen.WorkingArea;
                bool fullOrMax = NativeMethods.IsZoomed(foreground) || (bounds.Left <= work.Left + 3 && bounds.Top <= work.Top + 3 && bounds.Right >= work.Right - 3 && bounds.Bottom >= work.Bottom - 3);
                bool overlapsDock = false;
                if (!fullOrMax && PresentationSource.FromVisual(_surface) is not null && _surface.ActualWidth > 0 && _surface.ActualHeight > 0 &&
                    bounds.Right - bounds.Left >= 200 && bounds.Bottom - bounds.Top >= 150)
                {
                    double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
                    var slide = new Vector(_slide.X * dpi, _slide.Y * dpi);
                    var dockRect = new Rect(_surface.PointToScreen(new Point()) - slide, _surface.PointToScreen(new Point(_surface.ActualWidth, _surface.ActualHeight)) - slide);
                    overlapsDock = bounds.Right > dockRect.Left && bounds.Left < dockRect.Right &&
                                   bounds.Bottom > dockRect.Top && bounds.Top < dockRect.Bottom;
                }
                covered = fullOrMax || overlapsDock;
            }
        }
        long now = Environment.TickCount64;
        if (_lastForeground != foreground || covered != _fullscreenCandidate)
        { _lastForeground = foreground; _fullscreenCandidate = covered; _fullscreenCandidateTick = now; return; }
        if (covered == _fullscreenActive || now - _fullscreenCandidateTick < 160) return;
        _fullscreenActive = covered;
        if (covered) SetHidden(true);
        else { SetHidden(false); if (ViewSettings.AutoHide && !IsPointerOverDock) _hideDelay.Start(); }
    }
    private void CheckEdge()
    {
        if ((!ContextAutoHide && !_fullscreenActive) || !_hidden || !NativeMethods.GetCursorPos(out var cursor)) return;
        if (((NativeMethods.GetAsyncKeyState(1) | NativeMethods.GetAsyncKeyState(2)) & 0x8000) != 0) return;
        var area = _screen.WorkingArea;
        var bounds = _screen.Bounds;
        var handle = new WindowInteropHelper(this).Handle;
        double dpi = Math.Max(1, NativeMethods.GetDpiForWindow(handle)) / 96d;
        bool alongDock = ViewSettings.Edge is DockEdge.Bottom or DockEdge.Top
            ? Math.Abs(cursor.X - (area.Left + area.Width / 2d)) <= Width * dpi / 2
            : Math.Abs(cursor.Y - (area.Top + area.Height / 2d)) <= Height * dpi / 2;
        int bottomTrigger = _fullscreenActive ? bounds.Bottom - 4 : area.Bottom - 4;
        int topTrigger = _fullscreenActive ? bounds.Top + 4 : area.Top + 4;
        int leftTrigger = _fullscreenActive ? bounds.Left + 4 : area.Left + 4;
        int rightTrigger = _fullscreenActive ? bounds.Right - 4 : area.Right - 4;
        bool atEdge = ViewSettings.Edge switch
        {
            DockEdge.Bottom => cursor.Y >= bottomTrigger && cursor.Y <= bounds.Bottom,
            DockEdge.Top => cursor.Y <= topTrigger && cursor.Y >= bounds.Top,
            DockEdge.Left => cursor.X <= leftTrigger && cursor.X >= bounds.Left,
            _ => cursor.X >= rightTrigger && cursor.X <= bounds.Right
        };
        if (alongDock && atEdge) { SetHidden(false); _hideDelay.Start(); }
    }
}
