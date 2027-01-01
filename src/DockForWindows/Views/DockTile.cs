using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using DockForWindows.Models;

namespace DockForWindows.Views;

internal sealed class DockTile : Border
{
    private readonly Ellipse _dot;
    private readonly Border _badge;
    private readonly TextBlock _badgeText;
    private readonly SolidColorBrush _indicatorBrush;
    private readonly Color _originalIndicatorColor;
    private readonly AdaptiveGlassAppearance _indicatorBackground = new();
    private bool? _lightIndicator;
    private bool _attentionActive;
    private bool _showBadges = true;
    private bool _doNotDisturb;
    private double _iconSize;
    private readonly bool _animateAttention;
    private readonly bool _darkIconPlate;
    private readonly DockEdge _edge;
    private readonly Image _image;
    private readonly TranslateTransform _bounce = new();
    private bool _bouncing;
    public DockItem Item { get; }
    internal bool IsBouncing => _bouncing;
    public event Action? Invoked;
    public void Invoke() => Invoked?.Invoke();
    protected override AutomationPeer OnCreateAutomationPeer() => new TilePeer(this);
    public DockTile(DockItem item, Palette palette, DockSettings settings)
    {
        _animateAttention=settings.Animations&&!palette.ReducedMotion;
        Item = item; Background = Brushes.Transparent; Cursor = Cursors.Hand; Focusable = true; AllowDrop = item.Pin.Kind != ItemKind.RecycleBin;
        _darkIconPlate = palette.Dark;
        _edge = settings.Edge;
        _showBadges = settings.NotificationShowBadges;
        _doNotDisturb = settings.NotificationDoNotDisturb;
        bool vertical = _edge is DockEdge.Left or DockEdge.Right;
        double icon = _iconSize = settings.IconSize;
        Width = icon + 12; Height = icon + 12;
        AutomationProperties.SetName(this, item.Name);
        var canvas = new Canvas { Width = Width, Height = Height, Background = Brushes.Transparent };
        var image = new Image { Source = IconPresentation.Normalize(item.Icon,item.Pin.Kind,_darkIconPlate,targetSize:128), Width = icon, Height = icon, Stretch = Stretch.Uniform, RenderTransform = _bounce, IsHitTestVisible = false, SnapsToDevicePixels = true };
        _image = image;
        AutomationProperties.SetAutomationId(image, "dock-icon");
        AutomationProperties.SetName(image, item.Name + LocalizedText.Get("图标"));
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        Canvas.SetLeft(image, 6); Canvas.SetTop(image, vertical ? 6 : (_edge == DockEdge.Top ? 8 : 3)); canvas.Children.Add(image);
        _badgeText = new TextBlock { Foreground = Brushes.White, FontSize = 10, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -.5, 0, 0) };
        _badge = new Border
        {
            Background = DesignSystem.Brush(Color.FromRgb(255, 59, 48)),
            Child = _badgeText,
            RenderTransform = _bounce,
            IsHitTestVisible = false,
            SnapsToDevicePixels = true,
            Visibility = Visibility.Collapsed
        };
        AutomationProperties.SetAutomationId(_badge, "dock-notification-badge");
        canvas.Children.Add(_badge);
        _originalIndicatorColor = palette.Indicator is SolidColorBrush indicator ? indicator.Color : Colors.White;
        _indicatorBrush = new SolidColorBrush(_originalIndicatorColor);
        _dot = new Ellipse { Width = 4, Height = 4, Fill = _indicatorBrush, IsHitTestVisible = false };
        AutomationProperties.SetAutomationId(_dot, "dock-running-indicator");
        Canvas.SetLeft(_dot, vertical ? (_edge == DockEdge.Left ? 0 : icon + 8) : (Width - 4) / 2);
        Canvas.SetTop(_dot, vertical ? (Height - 4) / 2 : (_edge == DockEdge.Top ? 2 : icon + 6)); canvas.Children.Add(_dot);
        Child = canvas; UpdateStatus(); item.PropertyChanged += ItemChanged;
        Loaded+=(_,_)=>{item.PropertyChanged-=ItemChanged;item.PropertyChanged+=ItemChanged;UpdateAttention();};
        Unloaded += (_, _) => {item.PropertyChanged -= ItemChanged;_dot.BeginAnimation(OpacityProperty,null);};
        ToolTipService.SetInitialShowDelay(this, 400); ToolTipService.SetPlacement(this, _edge == DockEdge.Top ? System.Windows.Controls.Primitives.PlacementMode.Bottom : System.Windows.Controls.Primitives.PlacementMode.Top);
        // No hover/selection fill. The icon and running dot provide the visual feedback.
    }
    public void UpdateIconSize(double icon)
    {
        bool vertical = _edge is DockEdge.Left or DockEdge.Right;
        _iconSize = icon;
        Width = icon + 12; Height = icon + 12;
        if (Child is Canvas canvas) { canvas.Width = Width; canvas.Height = Height; }
        _image.Width = icon; _image.Height = icon;
        Canvas.SetLeft(_image, 6); Canvas.SetTop(_image, vertical ? 6 : (_edge == DockEdge.Top ? 8 : 3));
        Canvas.SetLeft(_dot, vertical ? (_edge == DockEdge.Left ? 0 : icon + 8) : (Width - 4) / 2);
        Canvas.SetTop(_dot, vertical ? (Height - 4) / 2 : (_edge == DockEdge.Top ? 2 : icon + 6));
        UpdateBadgeVisual();
    }
    internal void SetNotificationPolicy(bool showBadges, bool doNotDisturb)
    {
        if (_showBadges == showBadges && _doNotDisturb == doNotDisturb) return;
        _showBadges = showBadges;
        _doNotDisturb = doNotDisturb;
        UpdateStatus();
    }
    private void ItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if(e.PropertyName is nameof(DockItem.Windows) or nameof(DockItem.NeedsAttention) or nameof(DockItem.UnreadCount))UpdateStatus();
        if (e.PropertyName == nameof(DockItem.Icon)) _image.Source = IconPresentation.Normalize(Item.Icon,Item.Pin.Kind,_darkIconPlate,targetSize:192);
    }
    private void UpdateStatus()
    {
        bool attentionVisible = Item.NeedsAttention && !_doNotDisturb;
        _dot.Visibility = Item.IsRunning || attentionVisible ? Visibility.Visible : Visibility.Hidden;
        UpdateAttention();
        UpdateBadgeVisual();
        ToolTip = Item.IsRunning ? null : Item.Name + (!Item.IsPinned ? LocalizedText.Get(" · 最近使用") : "");
    }
    private void UpdateBadgeVisual()
    {
        bool allow = _showBadges && !_doNotDisturb && Item.Pin.Kind != ItemKind.RecycleBin;
        int count = allow ? Item.UnreadCount : 0;
        bool dotOnly = allow && count == 0 && Item.NeedsAttention;
        if (count <= 0 && !dotOnly)
        {
            _badge.Visibility = Visibility.Collapsed;
            return;
        }
        bool vertical = _edge is DockEdge.Left or DockEdge.Right;
        double imageTop = vertical ? 6 : (_edge == DockEdge.Top ? 8 : 3);
        if (count > 0)
        {
            string text = count > 99 ? "99+" : count.ToString();
            _badgeText.Text = text;
            _badgeText.Visibility = Visibility.Visible;
            double height = 16;
            double width = text.Length == 1 ? 16 : text.Length == 2 ? 21 : 26;
            _badge.Width = width;
            _badge.Height = height;
            _badge.CornerRadius = new CornerRadius(height / 2);
            Canvas.SetLeft(_badge, Math.Min(Width - width, 6 + _iconSize - width * .65));
            Canvas.SetTop(_badge, Math.Max(0, imageTop - 2));
        }
        else
        {
            _badgeText.Text = "";
            _badgeText.Visibility = Visibility.Collapsed;
            const double dotSize = 10;
            _badge.Width = dotSize;
            _badge.Height = dotSize;
            _badge.CornerRadius = new CornerRadius(dotSize / 2);
            Canvas.SetLeft(_badge, Math.Min(Width - dotSize, 6 + _iconSize - dotSize * .6));
            Canvas.SetTop(_badge, Math.Max(0, imageTop - 1));
        }
        _badge.Visibility = Visibility.Visible;
    }
    private void UpdateAttention()
    {
        bool wanted = Item.NeedsAttention && !_doNotDisturb;
        if(wanted==_attentionActive&&(!wanted||_dot.HasAnimatedProperties||!_animateAttention))return;
        _attentionActive=wanted;_dot.BeginAnimation(OpacityProperty,null);_dot.Opacity=1;
        _indicatorBrush.BeginAnimation(SolidColorBrush.ColorProperty,null);_lightIndicator=null;
        _indicatorBrush.Color=wanted?Color.FromRgb(255,159,10):_originalIndicatorColor;
        if(wanted&&IsLoaded&&_animateAttention&&SystemParameters.ClientAreaAnimation)
            _dot.BeginAnimation(OpacityProperty,new DoubleAnimation(.3,1,TimeSpan.FromMilliseconds(900)){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,EasingFunction=new SineEase{EasingMode=EasingMode.EaseInOut}});
    }
    public void RestoreIndicatorColor()
    {
        if(Item.NeedsAttention)return;
        if (_lightIndicator is null) return;
        _lightIndicator = null;
        _indicatorBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
        _indicatorBrush.Color = _originalIndicatorColor;
    }
    public void UpdateIndicatorBackdrop(BitmapSource backdrop, Rect bounds, double tintOpacity, double seconds, bool animate)
    {
        if(Item.NeedsAttention)return;
        if (!Item.IsRunning || !IsLoaded || PresentationSource.FromVisual(this) is null) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        var center = _dot.PointToScreen(new Point(2, 2));
        int pad = (int)Math.Ceiling(6 * dpi.DpiScaleX);
        var region = new Int32Rect((int)(center.X - bounds.X) - pad, (int)(center.Y - bounds.Y) - pad, pad * 2, pad * 2);
        _indicatorBackground.Observe(backdrop, region, seconds);
        bool light = AdaptiveGlassAppearance.LightIndicator(_indicatorBackground.Luminance * (1 - tintOpacity), _lightIndicator);
        if (_lightIndicator == light) return;
        _lightIndicator = light;
        var target = light ? Color.FromRgb(245, 246, 248) : Color.FromRgb(24, 26, 30);
        if (animate)
            _indicatorBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(target, TimeSpan.FromMilliseconds(240)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        else { _indicatorBrush.BeginAnimation(SolidColorBrush.ColorProperty, null); _indicatorBrush.Color = target; }
    }
    public void Bounce(bool enabled, double height, double milliseconds)
    {
        if (!enabled) return;
        DoubleAnimationUsingKeyFrames Create(double direction) => new()
        {
            Duration = TimeSpan.FromMilliseconds(milliseconds),
            FillBehavior = FillBehavior.Stop,
            KeyFrames =
            {
                new EasingDoubleKeyFrame(direction * height, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(milliseconds * .38)), new CubicEase { EasingMode = EasingMode.EaseOut }),
                new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(milliseconds)), new CubicEase { EasingMode = EasingMode.EaseInOut })
            }
        };
        var axis = _edge is DockEdge.Bottom or DockEdge.Top ? TranslateTransform.YProperty : TranslateTransform.XProperty;
        double direction = _edge is DockEdge.Left or DockEdge.Top ? 1 : -1;
        var animation = Create(direction);
        if (ControlMotion.RefreshRate > 1)
            Timeline.SetDesiredFrameRate(animation, (int)Math.Ceiling(ControlMotion.RefreshRate));
        _bouncing = true;
        animation.Completed += (_, _) => { _bouncing = false; _bounce.SetValue(axis, 0d); };
        _bounce.BeginAnimation(axis, animation);
    }
    private sealed class TilePeer : FrameworkElementAutomationPeer, IInvokeProvider
    {
        public TilePeer(DockTile owner) : base(owner) { }
        protected override string GetClassNameCore() => "DockTile";
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
        public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.Invoke ? this : base.GetPattern(pattern);
        public void Invoke() { if (!IsEnabled()) throw new ElementNotEnabledException(); Owner.Dispatcher.BeginInvoke(((DockTile)Owner).Invoke); }
    }
}
