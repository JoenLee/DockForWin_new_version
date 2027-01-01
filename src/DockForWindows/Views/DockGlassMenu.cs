using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DockForWindows.Models;
using DockForWindows.Services;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using Rectangle = System.Drawing.Rectangle;

namespace DockForWindows.Views;

/// <summary>
/// Styles Dock context menus as a live Liquid Glass / Frosted popover bubble
/// matching the Dock's current material, complete with a smooth pointer tail aimed at the clicked icon.
/// </summary>
internal static class DockGlassMenu
{
    internal const double ShadowPad = 14;
    internal const double TailHeight = 12;
    internal const double TailWidth = 26;
    internal const double TipGap = -2;
    // Constant physical outer corner radius & superellipse exponent regardless of menu size,
    // with exact concentric inner highlight radius: InnerCornerRadius = OuterCornerRadius - MenuInset.
    internal const double OuterCornerRadius = 20;
    internal const double MenuInset = 7;
    internal const double InnerCornerRadius = OuterCornerRadius - MenuInset;
    internal const double CornerExponent = 2.8;

    private static readonly ResourceDictionary Styles = (ResourceDictionary)XamlReader.Parse("""
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    xmlns:local="clr-namespace:DockForWindows.Views;assembly=DockForWindows">
  <Style TargetType="ContextMenu">
    <Setter Property="OverridesDefaultStyle" Value="True"/>
    <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
    <Setter Property="HasDropShadow" Value="False"/>
    <Setter Property="Background" Value="Transparent"/>
    <Setter Property="BorderThickness" Value="0"/>
    <Setter Property="FontSize" Value="13"/>
    <Setter Property="Foreground" Value="{DynamicResource MenuInk}"/>
    <Setter Property="MaxWidth" Value="420"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ContextMenu">
          <Grid x:Name="BubbleRoot" Margin="14" RenderTransformOrigin="0.5,0.5" UseLayoutRounding="True" SnapsToDevicePixels="True">
            <Grid.RenderTransform>
              <ScaleTransform x:Name="BubbleScale" ScaleX="1" ScaleY="1"/>
            </Grid.RenderTransform>
            <local:DockSurface x:Name="GlassSurface" ConstrainFrostToOutline="True" IsHitTestVisible="False"/>
            <Border x:Name="ItemsPadding" Padding="7">
              <StackPanel IsItemsHost="True" KeyboardNavigation.DirectionalNavigation="Cycle"/>
            </Border>
          </Grid>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType="MenuItem">
    <Setter Property="Foreground" Value="{DynamicResource MenuInk}"/>
    <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="MenuItem">
          <local:SquircleBorder x:Name="Choice" CornerRadius="13" Exponent="2.8" Background="Transparent" Padding="12,7,16,7" Margin="0" MinHeight="32" MinWidth="180">
            <TextBlock Text="{TemplateBinding Header}" Foreground="{TemplateBinding Foreground}" VerticalAlignment="Center" TextTrimming="CharacterEllipsis"/>
          </local:SquircleBorder>
          <ControlTemplate.Triggers>
            <Trigger Property="IsHighlighted" Value="True">
              <Setter TargetName="Choice" Property="Background" Value="{DynamicResource MenuHover}"/>
            </Trigger>
            <Trigger Property="IsEnabled" Value="False">
              <Setter Property="Opacity" Value="0.42"/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key="{x:Static MenuItem.SeparatorStyleKey}" TargetType="Separator">
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="Separator">
          <Border Height="1" Margin="12,4,12,4" SnapsToDevicePixels="True" UseLayoutRounding="True" Background="{DynamicResource MenuLine}"/>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType="Separator">
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="Separator">
          <Border Height="1" Margin="12,4,12,4" SnapsToDevicePixels="True" UseLayoutRounding="True" Background="{DynamicResource MenuLine}"/>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>
""");

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ContextMenu, LiveSession> Sessions = new();

    internal static void Attach(ContextMenu menu, Func<DockSettings> settingsProvider, Func<Palette> paletteProvider, bool bubbleTail, Func<DockEdge> edgeProvider)
    {
        if (!menu.Resources.MergedDictionaries.Contains(Styles))
            menu.Resources.MergedDictionaries.Add(Styles);
        menu.FontFamily = DesignSystem.TextFont;
        menu.HasDropShadow = false;
        ApplyThemeResources(menu, settingsProvider(), paletteProvider(), darkBackdrop: null);
        var session = new LiveSession(menu, settingsProvider, paletteProvider, bubbleTail, edgeProvider);
        Sessions.AddOrUpdate(menu, session);
    }

    internal static void RefreshMaterial(ContextMenu? menu)
    {
        if (menu is not null && Sessions.TryGetValue(menu, out var session))
            session.RefreshMaterial();
    }

    internal static BubbleTailEdge TailForDockEdge(DockEdge edge) => edge switch
    {
        DockEdge.Top => BubbleTailEdge.Top,
        DockEdge.Left => BubbleTailEdge.Left,
        DockEdge.Right => BubbleTailEdge.Right,
        _ => BubbleTailEdge.Bottom
    };

    private static void ApplyThemeResources(ContextMenu menu, DockSettings settings, Palette palette, bool? darkBackdrop)
    {
        bool dark = darkBackdrop ?? (settings.Theme == DockTheme.Glass ? true : palette.Dark);
        menu.Resources["MenuBackground"] = palette.WindowBackground;
        menu.Resources["MenuAccent"] = palette.Accent;
        menu.Resources["MenuOnAccent"] = palette.AccentText;
        menu.Resources["MenuInk"] = DesignSystem.Brush(dark ? Color.FromRgb(245, 247, 252) : Color.FromRgb(20, 24, 32));
        menu.Resources["MenuHover"] = DesignSystem.Brush(dark ? Color.FromArgb(46, 255, 255, 255) : Color.FromArgb(24, 0, 0, 0));
        menu.Resources["MenuLine"] = DesignSystem.Brush(dark ? Color.FromArgb(34, 255, 255, 255) : Color.FromArgb(24, 0, 0, 0));
    }

    private sealed class LiveSession
    {
        private readonly ContextMenu _menu;
        private readonly Func<DockSettings> _settingsProvider;
        private readonly Func<Palette> _paletteProvider;
        private readonly bool _bubbleTail;
        private readonly Func<DockEdge> _edgeProvider;
        private readonly AdaptiveGlassAppearance _contrast = new();
        private GlassBackdropService? _capture;
        private WriteableBitmap? _frame;
        private DispatcherTimer? _timer;
        private DockSurface? _surface;
        private Border? _itemsPadding;
        private Grid? _bubbleRoot;
        private ScaleTransform? _bubbleScale;
        private bool _busy;
        private bool? _lightInk;
        private int _generation;

        public LiveSession(ContextMenu menu, Func<DockSettings> settingsProvider, Func<Palette> paletteProvider, bool bubbleTail, Func<DockEdge> edgeProvider)
        {
            _menu = menu;
            _settingsProvider = settingsProvider;
            _paletteProvider = paletteProvider;
            _bubbleTail = bubbleTail;
            _edgeProvider = edgeProvider;
            menu.Opened += OnOpened;
            menu.Closed += OnClosed;
            menu.SizeChanged += (_, _) => UpdateTailAlignment();
            menu.LayoutUpdated += (_, _) => { if (_menu.IsOpen) UpdateTailAlignment(); };
        }

        private void ResolveTemplateParts()
        {
            if (_surface is not null) return;
            _menu.ApplyTemplate();
            _surface = _menu.Template?.FindName("GlassSurface", _menu) as DockSurface;
            _itemsPadding = _menu.Template?.FindName("ItemsPadding", _menu) as Border;
            _bubbleRoot = _menu.Template?.FindName("BubbleRoot", _menu) as Grid;
            _bubbleScale = _menu.Template?.FindName("BubbleScale", _menu) as ScaleTransform;
        }

        internal void RefreshMaterial()
        {
            ResolveTemplateParts();
            var settings = _settingsProvider();
            var palette = _paletteProvider();
            ApplyThemeResources(_menu, settings, palette, _lightInk);
            if (_surface is null) return;

            DockPopupGlass.ApplyMaterial(_surface, settings, palette);
            // Constant outer corner radius (20 DIP) & superellipse equation (Exponent=2.8) for every menu size,
            // matching the MenuItem SquircleBorder concentric inset (20 - 7 = 13 DIP, Exponent=2.8).
            _surface.FixedCornerRadius = OuterCornerRadius;
            _surface.CornerExponent = CornerExponent;
            _surface.GlassIntensity = Math.Min(1.15, _surface.GlassIntensity * 1.15);
            _surface.BubbleTailEdge = _bubbleTail ? TailForDockEdge(_edgeProvider()) : BubbleTailEdge.None;
            _surface.BubbleTailWidth = TailWidth;
            _surface.BubbleTailHeight = TailHeight;
            _surface.ScreenAlignedBackdrop = true;

            if (_itemsPadding is not null)
            {
                double th = _surface.BubbleTailEdge == BubbleTailEdge.None ? 0 : TailHeight;
                _itemsPadding.Padding = _surface.BubbleTailEdge switch
                {
                    BubbleTailEdge.Bottom => new Thickness(MenuInset, MenuInset, MenuInset, MenuInset + th),
                    BubbleTailEdge.Top => new Thickness(MenuInset, MenuInset + th, MenuInset, MenuInset),
                    BubbleTailEdge.Left => new Thickness(MenuInset + th, MenuInset, MenuInset, MenuInset),
                    BubbleTailEdge.Right => new Thickness(MenuInset, MenuInset, MenuInset + th, MenuInset),
                    _ => new Thickness(MenuInset)
                };
            }

            bool showShadow = palette.ShadowEnabled || settings.Theme is DockTheme.Glass or DockTheme.Frosted;
            if (!showShadow)
            {
                _surface.Effect = null;
            }
            else
            {
                double blur = palette.ShadowEnabled ? Math.Clamp(palette.ShadowBlur, 12, 32) : 20;
                double opacity = palette.ShadowEnabled ? Math.Clamp(palette.ShadowOpacity, .22, .52) : (palette.Dark ? .42 : .24);
                if (_surface.Effect is DropShadowEffect existing)
                {
                    existing.BlurRadius = blur;
                    existing.Opacity = opacity;
                }
                else
                {
                    _surface.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = blur, ShadowDepth = 5, Direction = 270, Opacity = opacity, RenderingBias = RenderingBias.Performance };
                }
            }

            _surface.InvalidateVisual();
        }

        private void UpdateTailAlignment()
        {
            if (!_bubbleTail || _surface is null || _surface.BubbleTailEdge == BubbleTailEdge.None) return;
            if (_menu.PlacementTarget is not FrameworkElement target || !target.IsLoaded || !_surface.IsLoaded) return;
            if (PresentationSource.FromVisual(target) is null || PresentationSource.FromVisual(_surface) is null) return;
            try
            {
                var dpi = VisualTreeHelper.GetDpi(_surface);
                var targetCenter = target.PointToScreen(new Point(target.ActualWidth / 2, target.ActualHeight / 2));
                var surfaceOrigin = _surface.PointToScreen(new Point(0, 0));
                bool vertical = _surface.BubbleTailEdge is BubbleTailEdge.Left or BubbleTailEdge.Right;
                double center = vertical
                    ? (targetCenter.Y - surfaceOrigin.Y) / Math.Max(.5, dpi.DpiScaleY)
                    : (targetCenter.X - surfaceOrigin.X) / Math.Max(.5, dpi.DpiScaleX);
                if (double.IsFinite(center) && (double.IsNaN(_surface.BubbleTailCenter) || Math.Abs(_surface.BubbleTailCenter - center) > .5))
                {
                    _surface.BubbleTailCenter = center;
                    _surface.InvalidateVisual();
                }
            }
            catch { }
        }

        private void OnOpened(object sender, RoutedEventArgs e)
        {
            _generation++;
            _lightInk = null;
            RefreshMaterial();
            UpdateTailAlignment();
            PlayOpenAnimation();

            var settings = _settingsProvider();
            bool wantsBackdrop = settings.Theme is DockTheme.Glass or DockTheme.Frosted && !SystemParameters.IsRemoteSession && !SystemParameters.HighContrast;
            if (!wantsBackdrop) return;

            _capture ??= new GlassBackdropService { RetainWindowSamples = false };
            SeedBackdropSync();
            _timer ??= new DispatcherTimer(DispatcherPriority.Render, _menu.Dispatcher) { Interval = TimeSpan.FromMilliseconds(36) };
            _timer.Tick -= OnTick;
            _timer.Tick += OnTick;
            _timer.Start();
            _menu.Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
            {
                if (_menu.IsOpen) { UpdateTailAlignment(); _ = CaptureAsync(_generation); }
            });
        }

        private void SeedBackdropSync()
        {
            if (!_menu.IsOpen || _surface is null) return;
            if (PresentationSource.FromVisual(_menu) is not HwndSource source || source.Handle == 0) return;
            if (!NativeMethods.GetWindowRect(source.Handle, out var bounds)) return;
            int w = bounds.Right - bounds.Left, h = bounds.Bottom - bounds.Top;
            if (w <= 0 || h <= 0) return;
            var request = Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
            double dpi = Math.Max(.5, NativeMethods.GetDpiForWindow(source.Handle) / 96d);
            try
            {
                var result = GlassBackdropService.ReadScreen(request, dpi, .5);
                if (result is not { } pixels) return;
                bool resized = _frame is null || _frame.PixelWidth != pixels.Width || _frame.PixelHeight != pixels.Height;
                if (resized) _frame = new WriteableBitmap(pixels.Width, pixels.Height, 96, 96, PixelFormats.Bgra32, null);
                _frame!.WritePixels(new Int32Rect(0, 0, pixels.Width, pixels.Height), pixels.Pixels, pixels.Width * 4, 0);
                int pad = (int)Math.Ceiling(24 * dpi);
                var screenBounds = new Rect(request.Left - pad, request.Top - pad, request.Width + pad * 2, request.Height + pad * 2);
                _surface.BackdropScreenBounds = screenBounds;
                _surface.Backdrop = _frame;
                UpdateAdaptiveInk(_frame, screenBounds);
            }
            catch { }
        }

        private void PlayOpenAnimation()
        {
            if (_bubbleRoot is null || _bubbleScale is null) return;
            var settings = _settingsProvider();
            if (!settings.Animations || !SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast)
            {
                _bubbleRoot.BeginAnimation(UIElement.OpacityProperty, null);
                _bubbleRoot.Opacity = 1;
                _bubbleScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                _bubbleScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                _bubbleScale.ScaleX = _bubbleScale.ScaleY = 1;
                return;
            }
            _bubbleRoot.RenderTransformOrigin = (_surface?.BubbleTailEdge ?? BubbleTailEdge.None) switch
            {
                BubbleTailEdge.Bottom => new Point(.5, 1),
                BubbleTailEdge.Top => new Point(.5, 0),
                BubbleTailEdge.Left => new Point(0, .5),
                BubbleTailEdge.Right => new Point(1, .5),
                _ => new Point(.5, .5)
            };
            var duration = TimeSpan.FromMilliseconds(105);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            _bubbleRoot.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
            _bubbleScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(.94, 1, duration) { EasingFunction = ease });
            _bubbleScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(.94, 1, duration) { EasingFunction = ease });
        }

        private void OnTick(object? sender, EventArgs e) => _ = CaptureAsync(_generation);

        private async Task CaptureAsync(int generation)
        {
            if (_busy || generation != _generation || !_menu.IsOpen || _surface is null || _capture is null) return;
            if (PresentationSource.FromVisual(_menu) is not HwndSource source || source.Handle == 0) return;
            nint handle = source.Handle;
            if (!NativeMethods.GetWindowRect(handle, out var bounds)) return;
            int w = bounds.Right - bounds.Left, h = bounds.Bottom - bounds.Top;
            if (w <= 0 || h <= 0) return;

            var request = Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
            double dpi = Math.Max(.5, NativeMethods.GetDpiForWindow(handle) / 96d);
            _busy = true;
            try
            {
                var capture = _capture;
                var result = await Task.Run(() => capture.ReadPixels(handle, request, dpi));
                if (generation != _generation || !_menu.IsOpen || _surface is null || result is not { } pixels) return;
                if (!NativeMethods.GetWindowRect(handle, out var current) ||
                    current.Left != request.Left || current.Top != request.Top || current.Right != request.Right || current.Bottom != request.Bottom)
                    return;

                bool resized = _frame is null || _frame.PixelWidth != pixels.Width || _frame.PixelHeight != pixels.Height;
                if (resized) _frame = new WriteableBitmap(pixels.Width, pixels.Height, 96, 96, PixelFormats.Bgra32, null);
                if (resized || pixels.Changed)
                    _frame!.WritePixels(new Int32Rect(0, 0, pixels.Width, pixels.Height), pixels.Pixels, pixels.Width * 4, 0);

                int pad = (int)Math.Ceiling(24 * dpi);
                var screenBounds = new Rect(request.Left - pad, request.Top - pad, request.Width + pad * 2, request.Height + pad * 2);
                if (resized || pixels.Changed || _surface.BackdropScreenBounds != screenBounds)
                {
                    _surface.BackdropScreenBounds = screenBounds;
                    _surface.Backdrop = _frame;
                    if (_frame is not null) UpdateAdaptiveInk(_frame, screenBounds);
                }
            }
            catch { }
            finally
            {
                _busy = false;
                if (generation != _generation) DisposeCapture();
            }
        }

        private void UpdateAdaptiveInk(BitmapSource frame, Rect screenBounds)
        {
            if (_surface is null || !_surface.IsLoaded || PresentationSource.FromVisual(_surface) is null || _surface.ActualWidth <= 0 || _surface.ActualHeight <= 0) return;
            var settings = _settingsProvider();
            var palette = _paletteProvider();
            double lum;
            if (settings.Theme == DockTheme.Frosted && palette.Surface is SolidColorBrush frostFill && frostFill.Color.A > 0)
            {
                // Observe actual backdrop behind the menu and blend with the Frosted tint layer.
                var a = _surface.PointToScreen(new Point(0, 0));
                var b = _surface.PointToScreen(new Point(_surface.ActualWidth, _surface.ActualHeight));
                double sx = screenBounds.Width > 0 ? frame.PixelWidth / screenBounds.Width : 1;
                double sy = screenBounds.Height > 0 ? frame.PixelHeight / screenBounds.Height : 1;
                var region = new Int32Rect((int)Math.Floor((a.X - screenBounds.X) * sx), (int)Math.Floor((a.Y - screenBounds.Y) * sy),
                    Math.Max(1, (int)Math.Ceiling((b.X - a.X) * sx)), Math.Max(1, (int)Math.Ceiling((b.Y - a.Y) * sy)));
                _contrast.Observe(frame, region, Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency, synchronize: _lightInk is null);
                double alpha = frostFill.Color.A / 255d;
                double fillLum = (.2126 * frostFill.Color.R + .7152 * frostFill.Color.G + .0722 * frostFill.Color.B) / 255d;
                lum = _contrast.Luminance * (1 - alpha) + fillLum * alpha;
            }
            else
            {
                var a = _surface.PointToScreen(new Point(0, 0));
                var b = _surface.PointToScreen(new Point(_surface.ActualWidth, _surface.ActualHeight));
                double sx = screenBounds.Width > 0 ? frame.PixelWidth / screenBounds.Width : 1;
                double sy = screenBounds.Height > 0 ? frame.PixelHeight / screenBounds.Height : 1;
                var region = new Int32Rect((int)Math.Floor((a.X - screenBounds.X) * sx), (int)Math.Floor((a.Y - screenBounds.Y) * sy),
                    Math.Max(1, (int)Math.Ceiling((b.X - a.X) * sx)), Math.Max(1, (int)Math.Ceiling((b.Y - a.Y) * sy)));
                _contrast.Observe(frame, region, Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency, synchronize: _lightInk is null);
                double veil = _surface.EffectiveGlassTint * _surface.GlassOpacity;
                lum = _contrast.Luminance * (1 - veil);
            }
            bool lightText = AdaptiveGlassAppearance.LightIndicator(lum, _lightInk);
            if (_lightInk == lightText) return;
            _lightInk = lightText;
            ApplyThemeResources(_menu, settings, palette, lightText);
        }

        private void OnClosed(object sender, RoutedEventArgs e)
        {
            _generation++;
            _timer?.Stop();
            if (_surface is not null) _surface.Backdrop = null;
            _frame = null;
            if (!_busy) DisposeCapture();
        }

        private void DisposeCapture()
        {
            _capture?.Dispose();
            _capture = null;
        }
    }
}
