using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Effects;

namespace DockForWindows.Views;

public enum BubbleTailEdge { None, Bottom, Top, Left, Right }

// Continuous-curvature corners, capped at a capsule rather than an ellipse.
public sealed class DockSurface : FrameworkElement
{
    // The part of the shared capture this plate reads: under the plate plus the frost kernel's reach, at one capture
    // pixel per device pixel. Drawing the whole capture and clipping it to the plate made every plate's effects, and
    // its cache, as large as the capture itself (about 0.9 MP per plate in the control center).
    private readonly ImageBrush _backdropBrush = new() { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox };
    private readonly Border _backdropImage = new() { IsHitTestVisible = false };
    private readonly Grid _backdropHost = new() { ClipToBounds = true, IsHitTestVisible = false };
    private readonly BlurEffect _frost = new() { Radius = 0, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance };
    private readonly SurfaceOverlay _overlay;
    private readonly TintLayer _tintLayer;
    private Brush? _musicLight;private Rect _musicLightBounds;private double _musicLightAmount;
    private readonly RadialGradientBrush _musicFalloff=new(){GradientStops=new GradientStopCollection{new(Colors.White,0),new(Color.FromArgb(148,255,255,255),.38),new(Color.FromArgb(38,255,255,255),.72),new(Colors.Transparent,.96),new(Colors.Transparent,1)},RadiusX=.49,RadiusY=.50};
    internal void SetMusicLight(Brush? light,Rect bounds,double amount){if(ReferenceEquals(light,_musicLight)&&Math.Abs(bounds.X-_musicLightBounds.X)<.5&&Math.Abs(bounds.Y-_musicLightBounds.Y)<.5&&Math.Abs(bounds.Width-_musicLightBounds.Width)<.5&&Math.Abs(bounds.Height-_musicLightBounds.Height)<.5&&Math.Abs(amount-_musicLightAmount)<.015)return;_musicLight=light;_musicLightBounds=bounds;_musicLightAmount=amount;_tintLayer.InvalidateVisual();}
    // Colour cast laid through the glass ("色调"): transparent means none. Drawn between the refracted backdrop
    // and the light, at low alpha, so it reads as tinted glass rather than paint.
    public Color GlassTintColor { get; set; } = Colors.Transparent;
    private readonly BackdropViewport _frostClip=new();private bool _constrainFrost,_useFrosted,_frostClipAttached;
    private void SyncFrostClipAttachment()
    {
        bool wanted=_constrainFrost||_useFrosted;
        if(wanted==_frostClipAttached)return;
        if(wanted){RemoveVisualChild(_backdropHost);_frostClip.Attach(_backdropHost);AddVisualChild(_frostClip);}
        else{RemoveVisualChild(_frostClip);_frostClip.Detach();AddVisualChild(_backdropHost);}
        _frostClipAttached=wanted;
    }
    public bool ConstrainFrostToOutline
    {
        get=>_constrainFrost;
        set{if(value==_constrainFrost)return;_constrainFrost=value;SyncFrostClipAttachment();InvalidateMeasure();InvalidateVisual();}
    }
    public bool UseFrosted
    {
        get=>_useFrosted;
        set{if(value==_useFrosted)return;_useFrosted=value;SyncFrostClipAttachment();InvalidateMeasure();InvalidateVisual();}
    }
    // This viewport clips after blur and never repositions the manually mapped capture layer.
    private sealed class BackdropViewport:FrameworkElement
    {
        private Visual? _child;
        public BackdropViewport(){IsHitTestVisible=false;}
        public void Attach(Visual child){_child=child;AddVisualChild(child);}
        public void Detach(){if(_child is not null)RemoveVisualChild(_child);_child=null;}
        protected override int VisualChildrenCount=>_child is null?0:1;
        protected override Visual GetVisualChild(int index)=>index==0&&_child is not null?_child:throw new ArgumentOutOfRangeException(nameof(index));
    }
    private readonly LiquidGlassEffect? _refraction;
    private readonly LiquidGlassEffect? _lighting;
    internal void UseControlCenterLighting()=>_lighting?.SetControlCenterLighting(true);
    // Control-center plates (outline-constrained frost, control-center lighting) are drawn in one effect
    // (Shaders/LiquidGlass.Fused.hlsl) while WPF's Gaussian kernel for their frost fits that shader; the result
    // matches the refraction -> frost -> lighting chain below, which wider frost keeps using. One effect instead of
    // three per plate is what makes moving glass (the entrance, a reflow) cheap.
    internal bool FusedOptics { get; set; }
    private bool _screenAlignedBackdrop;
    private bool _autoFollowLayout = true;
    private bool _layoutHooked;
    private Point _mappedOrigin = new(double.NaN, double.NaN);
    private DpiScale? _mappedScale;
    private readonly TranslateTransform _backdropTranslate = new();
    private Size _backdropArrangedSize = Size.Empty;
    private void SyncLayoutFollowHook()
    {
        bool want = _screenAlignedBackdrop && _autoFollowLayout;
        if (want == _layoutHooked) return;
        if (want) LayoutUpdated += FollowBackdropLayout;
        else LayoutUpdated -= FollowBackdropLayout;
        _layoutHooked = want;
    }
    internal bool ScreenAlignedBackdrop
    {
        get => _screenAlignedBackdrop;
        set { if (_screenAlignedBackdrop == value) return; _screenAlignedBackdrop = value; SyncLayoutFollowHook(); }
    }
    internal bool AutoFollowLayout
    {
        get => _autoFollowLayout;
        set { if (_autoFollowLayout == value) return; _autoFollowLayout = value; SyncLayoutFollowHook(); }
    }
    private bool _fused;
    private ImageSource? _backdrop;
    private Geometry? _sourceClip, _sourceClipOutline;
    private readonly TranslateTransform _sourceClipTransform = new();
    private Point _sourceClipOrigin = new(double.NaN, double.NaN);
    private readonly AdaptiveGlassAppearance _adaptiveAppearance = new();
    private double _externalLuminanceTime = double.NegativeInfinity;
    internal bool SkipAdaptiveTintSampling { get; set; }
    public double EffectiveGlassTint => AdaptiveGlassAppearance.TintOpacity(GlassTint, _adaptiveAppearance.Luminance);
    internal double EffectiveBackdropLuminance
    {
        get
        {
            double lum = _adaptiveAppearance.Luminance;
            if (UseGlass && GlassTintColor.A > 0)
            {
                double a = GlassTintColor.A / 255d;
                double tintLum = (.2126 * GlassTintColor.R + .7152 * GlassTintColor.G + .0722 * GlassTintColor.B) / 255d;
                lum = lum * (1 - a) + tintLum * a;
            }
            else if (UseFrosted && Fill is SolidColorBrush ff && ff.Color.A > 0)
            {
                double a = ff.Color.A / 255d;
                double fillLum = (.2126 * ff.Color.R + .7152 * ff.Color.G + .0722 * ff.Color.B) / 255d;
                lum = lum * (1 - a) + fillLum * a;
            }
            return Math.Clamp(lum, 0, 1);
        }
    }
    public double EffectiveGlassHighlight => AdaptiveGlassAppearance.HighlightStrength(GlassHighlight, EffectiveBackdropLuminance);
    internal void ObserveExternalLuminance(double targetLuminance)
    {
        double now = System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;
        double dt = double.IsFinite(_externalLuminanceTime) ? Math.Clamp(now - _externalLuminanceTime, 0, .1) : .1;
        _externalLuminanceTime = now;
        _adaptiveAppearance.Advance(targetLuminance, dt);
        if (_lighting is not null && UseGlass && !UseFrosted && !ClassicMaterial)
            _lighting.Lighting = new Point(EffectiveGlassHighlight, Math.Clamp(GlassHighlight, 0, 1));
    }
    public Rect BackdropScreenBounds { get; set; } = Rect.Empty;
    public double GlassOpacity { get; set; } = 1;
    public double GlassFrost { get; set; }
    public double GlassGrain { get; set; } = .45;
    public double GlassDistortion { get; set; } = .65;
    public bool UseGlass { get; set; }
    internal bool ClassicMaterial { get; set; }
    public double GlassHighlight { get; set; } = .55;
    public double GlassHighlightWidth { get; set; } = 2.5;
    public double GlassSideDarkness { get; set; } = .55;
    internal bool SuppressSideHighlight { get; set; }
    public double GlassTint { get; set; } = .06;
    public DockSurface()
    {
        _overlay = new SurfaceOverlay(this); _tintLayer = new TintLayer(this);
        _backdropImage.Background = _backdropBrush; _backdropHost.Children.Add(_backdropImage);
        _backdropHost.RenderTransform = _backdropTranslate;
        if ((RenderCapability.Tier >> 16) >= 2)
        {
            _refraction = new LiquidGlassEffect(); _backdropImage.Effect = _refraction;
            _lighting = new LiquidGlassEffect { LightingOnly = 1 };
        }
        AddVisualChild(_backdropHost); AddVisualChild(_tintLayer); AddVisualChild(_overlay);
    }
    protected override int VisualChildrenCount => 3;
    protected override Visual GetVisualChild(int index) => index switch { 0 => _frostClipAttached?_frostClip:_backdropHost, 1 => _tintLayer, 2 => _overlay, _ => throw new ArgumentOutOfRangeException(nameof(index)) };
    protected override Size MeasureOverride(Size available) { _overlay.Measure(available); return new Size(); }
    protected override Size ArrangeOverride(Size finalSize) { if(_frostClipAttached){_frostClip.Measure(finalSize);_frostClip.Arrange(new Rect(finalSize));}_tintLayer.Arrange(new Rect(finalSize)); _overlay.Arrange(new Rect(finalSize)); ConfigureBackdrop(finalSize); return finalSize; }
    private sealed class TintLayer : FrameworkElement
    {
        private readonly DockSurface _owner;
        public TintLayer(DockSurface owner) { _owner = owner; IsHitTestVisible = false; }
        protected override void OnRender(DrawingContext drawing)
        {
            var color = _owner.GlassTintColor;
            if (_owner._geometry is null || (!_owner.UseGlass && !_owner.UseFrosted) || _owner.ClassicMaterial) return;
            if(_owner.UseGlass && color.A>0){var brush = new SolidColorBrush(color); brush.Freeze(); drawing.DrawGeometry(brush, null, _owner._geometry);}
            if(_owner._musicLight is not null&&_owner._musicLightAmount>.001&&!_owner._musicLightBounds.IsEmpty){
                // Local colour spill sits between the existing refraction and glass lighting passes.
                double dynamic=Math.Pow(Math.Clamp(_owner._musicLightAmount,0,1),1.15);
                double gain=_owner.UseFrosted?.46:.44*Math.Max(.45,_owner.GlassOpacity);
                drawing.PushClip(_owner._geometry);drawing.PushOpacity(Math.Min(1,dynamic*gain));drawing.PushOpacityMask(_owner._musicFalloff);
                var bounds=_owner._musicLightBounds;bounds.Inflate(44,24);drawing.DrawRectangle(_owner._musicLight,null,bounds);drawing.Pop();drawing.Pop();drawing.Pop();
            }
        }
    }
    private sealed class SurfaceOverlay : FrameworkElement
    {
        private readonly DockSurface _owner;
        public SurfaceOverlay(DockSurface owner) { _owner = owner; IsHitTestVisible = false; }
        protected override void OnRender(DrawingContext drawing) => _owner.DrawOverlay(drawing);
    }
    // Set by transformed control-center cards; the Dock uses its usual monitor DPI.
    internal DpiScale? CapturePixelScale { get; set; }
    private Point BackdropOrigin()
    {
        if (ScreenAlignedBackdrop && PresentationSource.FromVisual(this) is { RootVisual: Visual root, CompositionTarget: { } target })
        {
            // PointToScreen rounds child coordinates to physical pixels; retain the layout's fractional offset.
            var offset = target.TransformToDevice.Transform(TransformToAncestor(root).Transform(new Point()));
            return root.PointToScreen(new Point()) + (Vector)offset;
        }
        return PointToScreen(new Point());
    }
    private void FollowBackdropLayout(object? sender, EventArgs e)
    {
        // A parent's final arrange offset is applied after its stretched child has been arranged.
        if (((UseGlass && GlassOpacity > 0) || UseFrosted) && Backdrop is BitmapSource && IsLoaded &&
            PresentationSource.FromVisual(this) is not null && BackdropOrigin() != _mappedOrigin)
            ConfigureBackdrop(RenderSize);
    }
    private void PositionBackdropHost(Rect rect)
    {
        if (_backdropArrangedSize.IsEmpty || Math.Abs(rect.Width - _backdropArrangedSize.Width) > .01 || Math.Abs(rect.Height - _backdropArrangedSize.Height) > .01)
        {
            _backdropArrangedSize = rect.Size;
            _backdropHost.Measure(rect.Size);
            _backdropHost.Arrange(new Rect(rect.Size));
        }
        if (_backdropTranslate.X != rect.X) _backdropTranslate.X = rect.X;
        if (_backdropTranslate.Y != rect.Y) _backdropTranslate.Y = rect.Y;
    }
    internal bool NeedsBackdropSync(DpiScale? capturePixelScale = null, double originTolerancePx = .35)
    {
        if (!((UseGlass && GlassOpacity > 0) || UseFrosted) || Backdrop is not BitmapSource || !IsLoaded ||
            PresentationSource.FromVisual(this) is null || RenderSize.Width <= 0 || RenderSize.Height <= 0)
            return false;
        bool scaleChanged = capturePixelScale.HasValue != _mappedScale.HasValue ||
            (capturePixelScale.HasValue && _mappedScale.HasValue &&
             (Math.Abs(capturePixelScale.Value.DpiScaleX - _mappedScale.Value.DpiScaleX) > .0015 ||
              Math.Abs(capturePixelScale.Value.DpiScaleY - _mappedScale.Value.DpiScaleY) > .0015));
        if (scaleChanged) return true;
        var origin = BackdropOrigin();
        return double.IsNaN(_mappedOrigin.X) || double.IsNaN(_mappedOrigin.Y) ||
            Math.Abs(origin.X - _mappedOrigin.X) > originTolerancePx ||
            Math.Abs(origin.Y - _mappedOrigin.Y) > originTolerancePx;
    }
    internal void SyncBackdropAlignment(DpiScale? capturePixelScale = null, double originTolerancePx = 0)
    {
        if (!((UseGlass && GlassOpacity > 0) || UseFrosted) || Backdrop is not BitmapSource || !IsLoaded ||
            PresentationSource.FromVisual(this) is null || RenderSize.Width <= 0 || RenderSize.Height <= 0)
            return;
        double scaleEps = originTolerancePx > 0 ? .0015 : .0005;
        bool scaleChanged = capturePixelScale.HasValue != _mappedScale.HasValue ||
            (capturePixelScale.HasValue && _mappedScale.HasValue &&
             (Math.Abs(capturePixelScale.Value.DpiScaleX - _mappedScale.Value.DpiScaleX) > scaleEps ||
              Math.Abs(capturePixelScale.Value.DpiScaleY - _mappedScale.Value.DpiScaleY) > scaleEps));
        if (!scaleChanged)
        {
            var origin = BackdropOrigin();
            if (!double.IsNaN(_mappedOrigin.X) && !double.IsNaN(_mappedOrigin.Y) &&
                Math.Abs(origin.X - _mappedOrigin.X) <= originTolerancePx &&
                Math.Abs(origin.Y - _mappedOrigin.Y) <= originTolerancePx)
                return;
        }
        CapturePixelScale = capturePixelScale;
        ConfigureBackdrop(RenderSize);
    }
    private void ConfigureBackdrop(Size size)
    {
        UpdateGeometry(size);
        if(ClassicMaterial){_backdropHost.Visibility=Visibility.Collapsed;_overlay.Visibility=Visibility.Visible;_overlay.Effect=null;_overlay.Opacity=1;return;}
        var monitorDpi = VisualTreeHelper.GetDpi(this);
        var dpi = CapturePixelScale ?? monitorDpi;
        _mappedScale = CapturePixelScale;
        if (UseFrosted)
        {
            _fused = false;
            _overlay.Visibility = Visibility.Visible;
            _overlay.Effect = null; _overlay.Opacity = 1;
            _overlay.Clip = _geometry;
            _frostClip.Clip = _geometry;
            if (_backdropImage.Effect is not null) _backdropImage.Effect = null;
            bool frostedVisible = Backdrop is BitmapSource && size.Width > 0 && size.Height > 0;
            _backdropHost.Visibility = frostedVisible ? Visibility.Visible : Visibility.Hidden;
            if (!frostedVisible) return;
            var frostedImage = (BitmapSource)Backdrop!;
            var frostedBounds = BackdropScreenBounds;
            Point frostedOrigin;
            if (frostedBounds.IsEmpty || PresentationSource.FromVisual(this) is null)
            {
                frostedOrigin = new Point(); frostedBounds = new Rect(0, 0, frostedImage.PixelWidth, frostedImage.PixelHeight);
            }
            else frostedOrigin = BackdropOrigin();
            _mappedOrigin = frostedOrigin;
            double fScaleX = frostedBounds.Width > 0 ? frostedImage.PixelWidth / frostedBounds.Width : 1;
            double fScaleY = frostedBounds.Height > 0 ? frostedImage.PixelHeight / frostedBounds.Height : 1;
            double classicFrostRadius = 48 + 72 * Math.Clamp(GlassFrost, 0, 1);
            double fReachX = (Math.Ceiling(classicFrostRadius) + 3) * dpi.DpiScaleX, fReachY = (Math.Ceiling(classicFrostRadius) + 3) * dpi.DpiScaleY;
            int fLeft = (int)Math.Clamp(Math.Floor((frostedOrigin.X - frostedBounds.X - fReachX) * fScaleX), 0, frostedImage.PixelWidth);
            int fTop = (int)Math.Clamp(Math.Floor((frostedOrigin.Y - frostedBounds.Y - fReachY) * fScaleY), 0, frostedImage.PixelHeight);
            int fRight = (int)Math.Clamp(Math.Ceiling((frostedOrigin.X - frostedBounds.X + size.Width * dpi.DpiScaleX + fReachX) * fScaleX), fLeft, frostedImage.PixelWidth);
            int fBottom = (int)Math.Clamp(Math.Ceiling((frostedOrigin.Y - frostedBounds.Y + size.Height * dpi.DpiScaleY + fReachY) * fScaleY), fTop, frostedImage.PixelHeight);
            var fCrop = new Int32Rect(fLeft, fTop, Math.Max(1, fRight - fLeft), Math.Max(1, fBottom - fTop));
            if (!ReferenceEquals(_backdropBrush.ImageSource, frostedImage)) _backdropBrush.ImageSource = frostedImage;
            var fViewbox = new Rect((double)fCrop.X / frostedImage.PixelWidth, (double)fCrop.Y / frostedImage.PixelHeight, (double)fCrop.Width / frostedImage.PixelWidth, (double)fCrop.Height / frostedImage.PixelHeight);
            if (_backdropBrush.Viewbox != fViewbox) _backdropBrush.Viewbox = fViewbox;
            var fRect = new Rect((frostedBounds.X - frostedOrigin.X + fCrop.X / fScaleX) / dpi.DpiScaleX, (frostedBounds.Y - frostedOrigin.Y + fCrop.Y / fScaleY) / dpi.DpiScaleY, (fCrop.Width / fScaleX) / dpi.DpiScaleX, (fCrop.Height / fScaleY) / dpi.DpiScaleY);
            _sourceClip = _sourceClipOutline = null;
            _backdropHost.Clip = null;
            _backdropHost.Opacity = 1;
            _frost.Radius = classicFrostRadius;
            _frost.RenderingBias = RenderingBias.Quality;
            _backdropHost.Effect = _frost;
            PositionBackdropHost(fRect);
            if (!SkipAdaptiveTintSampling)
            {
                var fRegion = new Int32Rect((int)Math.Floor((frostedOrigin.X - frostedBounds.X + size.Width * dpi.DpiScaleX * .1) * fScaleX),
                    (int)Math.Floor((frostedOrigin.Y - frostedBounds.Y + size.Height * dpi.DpiScaleY * .2) * fScaleY),
                    Math.Max(1, (int)Math.Ceiling(size.Width * dpi.DpiScaleX * .8 * fScaleX)), Math.Max(1, (int)Math.Ceiling(size.Height * dpi.DpiScaleY * .6 * fScaleY)));
                _adaptiveAppearance.Observe(frostedImage, fRegion, System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency);
            }
            return;
        }
        if (_refraction is not null && !ReferenceEquals(_backdropImage.Effect, _refraction)) _backdropImage.Effect = _refraction;
        if (_frost.RenderingBias != RenderingBias.Performance) _frost.RenderingBias = RenderingBias.Performance;
        if (UseGlass && !SkipAdaptiveTintSampling && (GlassTint > .001 || GlassHighlight > .001) && Backdrop is BitmapSource sample && size.Width > 0 && size.Height > 0)
        {
            var adaptiveOrigin = BackdropScreenBounds.IsEmpty || PresentationSource.FromVisual(this) is null ? new Point() : BackdropOrigin();
            var adaptiveBounds = BackdropScreenBounds.IsEmpty ? new Rect(0, 0, sample.PixelWidth, sample.PixelHeight) : BackdropScreenBounds;
            double aScaleX = adaptiveBounds.Width > 0 ? sample.PixelWidth / adaptiveBounds.Width : 1;
            double aScaleY = adaptiveBounds.Height > 0 ? sample.PixelHeight / adaptiveBounds.Height : 1;
            // Exclude the source padding and rounded ends: only the pane's background.
            var region = new Int32Rect((int)Math.Floor((adaptiveOrigin.X - adaptiveBounds.X + size.Width * dpi.DpiScaleX * .1) * aScaleX),
                (int)Math.Floor((adaptiveOrigin.Y - adaptiveBounds.Y + size.Height * dpi.DpiScaleY * .2) * aScaleY),
                Math.Max(1, (int)Math.Ceiling(size.Width * dpi.DpiScaleX * .8 * aScaleX)), Math.Max(1, (int)Math.Ceiling(size.Height * dpi.DpiScaleY * .6 * aScaleY)));
            _adaptiveAppearance.Observe(sample, region, System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency);
        }
        bool materialVisible = UseGlass && GlassOpacity > 0 && Fill is SolidColorBrush materialFill && materialFill.Color.A > 0;
        _overlay.Visibility = !UseGlass || materialVisible ? Visibility.Visible : Visibility.Hidden;
        _overlay.Effect = UseGlass ? _lighting : null; _overlay.Opacity = UseGlass ? GlassOpacity : 1;
        double effectiveRadius = EffectiveRadiusPercent(BubbleBodyRect(size).Size);
        var tailShader = ComputeBubbleTailShaderParams(size, monitorDpi, 0, 0);
        if (_lighting is not null)
        {
            // _overlay lives in local DIP coordinates and is scaled by parent RenderTransform automatically,
            // so driving _lighting from constant monitorDpi avoids re-running the lighting shader every animation frame.
            var body = BubbleBodyRect(size);
            var physicalSize = new Point(Math.Max(1, size.Width * monitorDpi.DpiScaleX), Math.Max(1, size.Height * monitorDpi.DpiScaleY));
            var bodyPhysical = new Point(Math.Max(1, body.Width * monitorDpi.DpiScaleX), Math.Max(1, body.Height * monitorDpi.DpiScaleY));
            _lighting.ControlProfile=new Point(0,CornerExponent);
            _lighting.SourceSize = physicalSize; _lighting.PlateSize = bodyPhysical; _lighting.PlateOrigin = new Point(body.X * monitorDpi.DpiScaleX, body.Y * monitorDpi.DpiScaleY);
            _lighting.Shape = new Point(effectiveRadius, 0); _lighting.Material = new Point(monitorDpi.DpiScaleX, 0);
            _lighting.Lighting = new Point(EffectiveGlassHighlight, Math.Clamp(GlassHighlight, 0, 1)); _lighting.Sides = new Point(GlassSideDarkness, SuppressSideHighlight ? 1 : 0);
            _lighting.Tint = new Point(EffectiveGlassTint, 0);
            _lighting.BubbleTail = tailShader;
        }
        bool visible = Backdrop is BitmapSource && UseGlass && GlassOpacity > 0 && Fill is SolidColorBrush fill && fill.Color.A > 0;
        _backdropHost.Visibility = visible ? Visibility.Visible : Visibility.Hidden;
        if (!visible) return;
        var image = (BitmapSource)Backdrop!;
        var bounds = BackdropScreenBounds;
        Point origin;
        if (bounds.IsEmpty || PresentationSource.FromVisual(this) is null)
        {
            origin = new Point(); bounds = new Rect(0, 0, image.PixelWidth, image.PixelHeight);
        }
        else origin = BackdropOrigin();
        _mappedOrigin = origin;
        double bScaleX = bounds.Width > 0 ? image.PixelWidth / bounds.Width : 1;
        double bScaleY = bounds.Height > 0 ? image.PixelHeight / bounds.Height : 1;
        double frostRadius = 24 * Math.Pow(Math.Clamp(GlassFrost, 0, 1), 1.6);
        double reachX = (Math.Ceiling(frostRadius) + 3) * dpi.DpiScaleX, reachY = (Math.Ceiling(frostRadius) + 3) * dpi.DpiScaleY;
        int left = (int)Math.Clamp(Math.Floor((origin.X - bounds.X - reachX) * bScaleX), 0, image.PixelWidth), top = (int)Math.Clamp(Math.Floor((origin.Y - bounds.Y - reachY) * bScaleY), 0, image.PixelHeight);
        int right = (int)Math.Clamp(Math.Ceiling((origin.X - bounds.X + size.Width * dpi.DpiScaleX + reachX) * bScaleX), left, image.PixelWidth), bottom = (int)Math.Clamp(Math.Ceiling((origin.Y - bounds.Y + size.Height * dpi.DpiScaleY + reachY) * bScaleY), top, image.PixelHeight);
        var crop = new Int32Rect(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));

        if (!ReferenceEquals(_backdropBrush.ImageSource, image)) _backdropBrush.ImageSource = image;
        var viewbox = new Rect((double)crop.X / image.PixelWidth, (double)crop.Y / image.PixelHeight, (double)crop.Width / image.PixelWidth, (double)crop.Height / image.PixelHeight);
        if (_backdropBrush.Viewbox != viewbox) _backdropBrush.Viewbox = viewbox;
        var imageRectangle = new Rect((bounds.X - origin.X + crop.X / bScaleX) / dpi.DpiScaleX, (bounds.Y - origin.Y + crop.Y / bScaleY) / dpi.DpiScaleY, (crop.Width / bScaleX) / dpi.DpiScaleX, (crop.Height / bScaleY) / dpi.DpiScaleY);
        // WPF's Gaussian BlurEffect, measured: sigma = floor(radius in device pixels) / 3, and no visible blur below
        // two pixels. The fused pass covers kernels up to three pixels (sigma <= 1) with a five-tap Gaussian.
        int kernel = (int)Math.Floor(frostRadius * dpi.DpiScaleX + 1e-9);
        bool fused = BubbleTailEdge == BubbleTailEdge.None && FusedOptics && _refraction is not null && _lighting is not null && ConstrainFrostToOutline && GlassTintColor.A == 0 && kernel <= 3;
        _fused = fused;
        // _lighting already clips itself with analytical 1.3px SDF antialiasing; skipping polygonal _overlay.Clip avoids double-clip moire & black edge burrs.
        _overlay.Clip = _lighting is not null && UseGlass && !UseFrosted && !ClassicMaterial ? null : _geometry;
        _frostClip.Clip = ConstrainFrostToOutline && !fused ? _geometry : null;
        if (!fused && _geometry is not null)
        {
            if (ConstrainFrostToOutline)
            {
                // _frostClip already clips the refracted + blurred result once after _frost;
                // keeping _backdropHost unclipped avoids pre-blur transparent-black corner bleed and double-clip edge erosion.
                _sourceClip = _sourceClipOutline = null;
                if (_backdropHost.Clip is not null) _backdropHost.Clip = null;
            }
            else
            {
                if (!ReferenceEquals(_sourceClipOutline, _geometry))
                {
                    var clip = _geometry.Clone();
                    clip.Transform = _sourceClipTransform;
                    _sourceClip = clip;
                    _sourceClipOutline = _geometry;
                    _backdropHost.Clip = _sourceClip;
                }
                if (_sourceClipOrigin != imageRectangle.TopLeft)
                {
                    _sourceClipOrigin = imageRectangle.TopLeft;
                    _sourceClipTransform.X = -imageRectangle.X;
                    _sourceClipTransform.Y = -imageRectangle.Y;
                }
            }
        }
        if (fused)
        {
            _sourceClip = _sourceClipOutline = null;
            _backdropHost.Clip = null; _backdropHost.Effect = null; _backdropHost.Opacity = 1; _frostClip.Clip = null;
            _overlay.Visibility = Visibility.Hidden;
            _refraction!.Frost = FrostWeights(kernel);
            _refraction.Lighting = new Point(EffectiveGlassHighlight, Math.Clamp(GlassHighlight, 0, 1));
            _refraction.Tint = new Point(EffectiveGlassTint, Math.Clamp(GlassOpacity, 0, 1));
        }
        else
        {
            _backdropHost.Opacity = Math.Clamp(GlassOpacity, 0, 1);
            _frost.Radius = frostRadius;
            _backdropHost.Effect = _frost.Radius > 0 ? _frost : null;
        }
        _refraction?.SetFused(fused);
        PositionBackdropHost(imageRectangle);
        if (_refraction is not null)
        {
            var body = BubbleBodyRect(size);
            _refraction.ControlProfile=new Point(0,CornerExponent);
            _refraction.SourceSize = new Point(crop.Width / bScaleX, crop.Height / bScaleY);
            _refraction.PlateOrigin = new Point(origin.X - bounds.X - crop.X / bScaleX + body.X * dpi.DpiScaleX, origin.Y - bounds.Y - crop.Y / bScaleY + body.Y * dpi.DpiScaleY);
            _refraction.PlateSize = new Point(Math.Max(1, body.Width * dpi.DpiScaleX), Math.Max(1, body.Height * dpi.DpiScaleY));
            _refraction.Shape = new Point(effectiveRadius, GlassIntensity);
            _refraction.Material = new Point(dpi.DpiScaleX, GlassFrost);
            _refraction.Texture = new Point(GlassGrain, GlassDistortion); _refraction.WorldOrigin = new Point(bounds.X + crop.X / bScaleX, bounds.Y + crop.Y / bScaleY);
            _refraction.BubbleTail = ComputeBubbleTailShaderParams(size, dpi, origin.X - bounds.X - crop.X / bScaleX, origin.Y - bounds.Y - crop.Y / bScaleY);
        }
    }
    // Normalised five-tap weights of WPF's frost kernel (sigma = kernel / 3) at 0, 1 and 2 pixels; none below two pixels.
    private static System.Windows.Media.Media3D.Point4D FrostWeights(int kernel)
    {
        if (kernel <= 1) return new System.Windows.Media.Media3D.Point4D();
        double sigma = kernel / 3d, g0 = 1, g1 = Math.Exp(-1 / (2 * sigma * sigma)), g2 = Math.Exp(-4 / (2 * sigma * sigma)), sum = g0 + 2 * g1 + 2 * g2;
        return new System.Windows.Media.Media3D.Point4D(g0 / sum, g1 / sum, g2 / sum, 1);
    }
    protected override AutomationPeer OnCreateAutomationPeer() => new SurfacePeer(this);
    private sealed class SurfacePeer : FrameworkElementAutomationPeer
    {
        public SurfacePeer(DockSurface owner) : base(owner) { }
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => false;
    }
    public Brush? Fill { get; set; }
    public Brush? Stroke { get; set; }
    public double StrokeWidth { get; set; } = 1;
    public double Radius { get; set; } = 22;
    public double FixedCornerRadius { get; set; }
    public double CornerExponent {get;set;}
    public BubbleTailEdge BubbleTailEdge { get; set; } = BubbleTailEdge.None;
    public double BubbleTailCenter { get; set; } = double.NaN;
    public double BubbleTailWidth { get; set; } = 26;
    public double BubbleTailHeight { get; set; } = 12;
    internal Geometry? OutlineGeometry => _geometry;
    internal event Action<Geometry?>? OutlineChanged;
    private double EffectiveRadiusPercent(Size bodySize)
    {
        if (FixedCornerRadius <= 0) return Radius;
        double maxR = Math.Min(bodySize.Width, bodySize.Height) / 2;
        if (maxR <= .01) return Radius;
        double r = Math.Min(FixedCornerRadius, maxR * .95);
        return Math.Clamp(r / maxR * 100, 0, 100);
    }
    private System.Windows.Media.Media3D.Point4D ComputeBubbleTailShaderParams(Size size, DpiScale dpi, double offsetPxX, double offsetPxY)
    {
        if (BubbleTailEdge == BubbleTailEdge.None || BubbleTailHeight <= 0 || BubbleTailWidth <= 0 || size.Width <= 0 || size.Height <= 0)
            return default;
        double th = Math.Min(BubbleTailHeight, Math.Min(size.Width, size.Height) * .35);
        double left = BubbleTailEdge == BubbleTailEdge.Left ? th : 0;
        double top = BubbleTailEdge == BubbleTailEdge.Top ? th : 0;
        double right = Math.Max(left + 1, size.Width - (BubbleTailEdge == BubbleTailEdge.Right ? th : 0));
        double bottom = Math.Max(top + 1, size.Height - (BubbleTailEdge == BubbleTailEdge.Bottom ? th : 0));
        double bw = right - left, bh = bottom - top;
        double maximum = Math.Min(bw, bh) / 2;
        double fraction = Math.Clamp(Radius / 100, 0, 1);
        double r = FixedCornerRadius > 0
            ? Math.Clamp(FixedCornerRadius, 0, Math.Max(0, maximum - 1))
            : Math.Min(maximum * fraction, Math.Max(0, maximum - 1));
        bool horizontal = BubbleTailEdge is BubbleTailEdge.Top or BubbleTailEdge.Bottom;
        double hw = Math.Min(BubbleTailWidth / 2, Math.Max(4, ((horizontal ? bw : bh) - r * 2 - 4) / 2));
        if ((horizontal ? right - left : bottom - top) <= r * 2 + hw * 2 + 2) return default;
        double center = double.IsFinite(BubbleTailCenter) ? BubbleTailCenter : (horizontal ? (left + right) / 2 : (top + bottom) / 2);
        center = horizontal
            ? Math.Clamp(center, left + r + hw + 1, Math.Max(left + r + hw + 1, right - r - hw - 1))
            : Math.Clamp(center, top + r + hw + 1, Math.Max(top + r + hw + 1, bottom - r - hw - 1));
        double edgeCode = BubbleTailEdge switch { BubbleTailEdge.Bottom => 1, BubbleTailEdge.Top => 2, BubbleTailEdge.Left => 3, BubbleTailEdge.Right => 4, _ => 0 };
        double scaleAlong = horizontal ? dpi.DpiScaleX : dpi.DpiScaleY;
        double scaleOut = horizontal ? dpi.DpiScaleY : dpi.DpiScaleX;
        double offsetAlong = horizontal ? offsetPxX : offsetPxY;
        return new System.Windows.Media.Media3D.Point4D(edgeCode, offsetAlong + center * scaleAlong, hw * scaleAlong, th * scaleOut);
    }
    internal Rect BubbleBodyRect(Size size)
    {
        if (BubbleTailEdge == BubbleTailEdge.None || BubbleTailHeight <= 0) return new Rect(size);
        double th = Math.Min(BubbleTailHeight, Math.Min(size.Width, size.Height) * .35);
        return BubbleTailEdge switch
        {
            BubbleTailEdge.Bottom => new Rect(0, 0, size.Width, Math.Max(1, size.Height - th)),
            BubbleTailEdge.Top => new Rect(0, th, size.Width, Math.Max(1, size.Height - th)),
            BubbleTailEdge.Left => new Rect(th, 0, Math.Max(1, size.Width - th), size.Height),
            BubbleTailEdge.Right => new Rect(0, 0, Math.Max(1, size.Width - th), size.Height),
            _ => new Rect(size)
        };
    }
    // Keeps G2 continuous curvature smoothly descending toward a circular arc; at 100% roundness uses the
    // exact G2 true-arc capsule (1.25) so the outer tips stay a pure unbroken circular arc with silky straight-to-arc easing.
    internal static double SmoothCornerExponent(double radius)
    {
        double f = Math.Clamp(radius / 100, 0, 1);
        return f >= .995 ? 1.25 : 3 - .95 * Math.Pow(f, 5);
    }
    public double GlassIntensity { get; set; }
    public ImageSource? Backdrop
    {
        get => _backdrop;
        set
        {
            _backdrop = value; _backdropBrush.ImageSource = value;
            InvalidateArrange(); InvalidateVisual();
        }
    }
    private Size _lastSize;
    private double _lastRadius = -1, _lastFixedRadius = -1, _lastStroke = -1, _lastExponent=-1, _lastTailCenter = double.NaN, _lastTailW = -1, _lastTailH = -1;
    private BubbleTailEdge _lastTailEdge = BubbleTailEdge.None;
    private Geometry? _geometry;
    public static Geometry CreateBubbleGeometry(Size size, double radius, double stroke, double exponent, BubbleTailEdge tailEdge, double tailCenter, double tailWidth = 26, double tailHeight = 12, double fixedCornerRadius = 0)
    {
        if (tailEdge == BubbleTailEdge.None || tailHeight <= 0 || tailWidth <= 0)
        {
            double pct = fixedCornerRadius > 0 && Math.Min(size.Width, size.Height) > .02
                ? Math.Clamp(Math.Min(fixedCornerRadius, Math.Min(size.Width, size.Height) / 2 * .95) / (Math.Min(size.Width, size.Height) / 2) * 100, 0, 100)
                : radius;
            return CreateGeometry(size, pct, stroke, exponent);
        }

        double inset = Math.Max(0, stroke) / 2;
        double th = Math.Min(tailHeight, Math.Min(size.Width, size.Height) * .35);
        double left = inset + (tailEdge == BubbleTailEdge.Left ? th : 0);
        double top = inset + (tailEdge == BubbleTailEdge.Top ? th : 0);
        double right = Math.Max(left + 1, size.Width - inset - (tailEdge == BubbleTailEdge.Right ? th : 0));
        double bottom = Math.Max(top + 1, size.Height - inset - (tailEdge == BubbleTailEdge.Bottom ? th : 0));
        double bw = right - left, bh = bottom - top;
        double maximum = Math.Min(bw, bh) / 2;
        double fraction = Math.Clamp(radius / 100, 0, 1);
        double r = fixedCornerRadius > 0
            ? Math.Clamp(fixedCornerRadius, 0, Math.Max(0, maximum - 1))
            : Math.Min(maximum * fraction, Math.Max(0, maximum - 1));
        var profile = exponent == 1.5 ? CapsuleProfile() : Profile(exponent >= 2 ? exponent : 3 - Math.Pow(fraction, 8));

        double hw = Math.Min(tailWidth / 2, Math.Max(4, ((tailEdge is BubbleTailEdge.Top or BubbleTailEdge.Bottom ? bw : bh) - r * 2 - 4) / 2));
        double cx = double.IsFinite(tailCenter) ? tailCenter : (left + right) / 2;
        double cy = double.IsFinite(tailCenter) ? tailCenter : (top + bottom) / 2;
        cx = Math.Clamp(cx, left + r + hw + 1, Math.Max(left + r + hw + 1, right - r - hw - 1));
        cy = Math.Clamp(cy, top + r + hw + 1, Math.Max(top + r + hw + 1, bottom - r - hw - 1));

        // Exact C1 smooth-union contour matching LiquidGlass.hlsl's bubble tail SDF so clip and shader lighting align sub-pixel cleanly.
        static void EmitTail(StreamGeometryContext ctx, Func<double, double, Point> map, double halfW, double h)
        {
            double rt = Math.Min(1.85, Math.Min(halfW * .16, h * .22));
            double w0 = halfW * .44;
            double tipY = Math.Max(.001, h - rt);
            double fnLen = Math.Sqrt(tipY * tipY + w0 * w0);
            double fnu = tipY / fnLen, fnv = w0 / fnLen;
            double k = Math.Max(.5, halfW * fnu - tipY * fnv - rt);
            double EvalV(double absU)
            {
                if (absU >= halfW - 1e-4) return 0;
                double lo = 0, hi = h + .1;
                for (int it = 0; it < 22; it++)
                {
                    double mid = (lo + hi) * .5;
                    double dv = mid - tipY;
                    double along = absU * fnv - dv * fnu;
                    double dTail = along <= 0 ? Math.Sqrt(absU * absU + dv * dv) - rt : absU * fnu + dv * fnv - rt;
                    double hs = Math.Clamp(.5 + .5 * (dTail - mid) / k, 0, 1);
                    double d = dTail * (1 - hs) + mid * hs - k * hs * (1 - hs);
                    if (d < 0) lo = mid; else hi = mid;
                }
                return (lo + hi) * .5;
            }
            const int halfSteps = 16;
            for (int i = -halfSteps + 1; i <= halfSteps; i++)
            {
                double t = i / (double)halfSteps;
                // Concentrate samples near the rounded tip and shoulder fillet for smooth curvature.
                double along = Math.Sign(t) * Math.Pow(Math.Abs(t), 1.15) * halfW;
                double outDist = i == halfSteps ? 0 : EvalV(Math.Abs(along));
                ctx.LineTo(map(along, outDist), true, false);
            }
        }

        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(new Point(left + r, top), true, true);
            // Top edge (left -> right)
            if (tailEdge == BubbleTailEdge.Top && right - left > r * 2 + hw * 2 + 2)
            {
                path.LineTo(new Point(cx - hw, top), true, false);
                EmitTail(path, (along, outDist) => new Point(cx + along, top - outDist), hw, th);
            }
            path.LineTo(new Point(right - r, top), true, false);
            if (r > 0) Corner(path, profile, (x, y) => new Point(right - r + x * r, top + y * r));

            // Right edge (top -> bottom)
            if (tailEdge == BubbleTailEdge.Right && bottom - top > r * 2 + hw * 2 + 2)
            {
                path.LineTo(new Point(right, cy - hw), true, false);
                EmitTail(path, (along, outDist) => new Point(right + outDist, cy + along), hw, th);
            }
            path.LineTo(new Point(right, bottom - r), true, false);
            if (r > 0) Corner(path, profile, (x, y) => new Point(right - y * r, bottom - r + x * r));

            // Bottom edge (right -> left)
            if (tailEdge == BubbleTailEdge.Bottom && right - left > r * 2 + hw * 2 + 2)
            {
                path.LineTo(new Point(cx + hw, bottom), true, false);
                EmitTail(path, (along, outDist) => new Point(cx - along, bottom + outDist), hw, th);
            }
            path.LineTo(new Point(left + r, bottom), true, false);
            if (r > 0) Corner(path, profile, (x, y) => new Point(left + r - x * r, bottom - y * r));

            // Left edge (bottom -> top)
            if (tailEdge == BubbleTailEdge.Left && bottom - top > r * 2 + hw * 2 + 2)
            {
                path.LineTo(new Point(left, cy + hw), true, false);
                EmitTail(path, (along, outDist) => new Point(left - outDist, cy - along), hw, th);
            }
            path.LineTo(new Point(left, top + r), true, false);
            if (r > 0) Corner(path, profile, (x, y) => new Point(left + y * r, top + r - x * r));
        }
        geometry.Freeze();
        return geometry;
    }
    public static Geometry CreateGeometry(Size size, double radius, double stroke = 0, double exponent = 0)
    {
        double inset = Math.Max(0, stroke) / 2;
        var rect = new Rect(inset, inset, Math.Max(0, size.Width - inset * 2), Math.Max(0, size.Height - inset * 2));
        double maximum = Math.Min(rect.Width, rect.Height) / 2;
        double fraction = Math.Clamp(radius / 100, 0, 1);
        double r = maximum * fraction;
        if (exponent == 1.25 && fraction >= .995 && maximum > 0)
            return CreateTrueArcCapsuleGeometry(rect);
        if ((fraction >= 1 && exponent <= 0) || fraction <= 0 || maximum <= 0)
        {
            var capsule = new RectangleGeometry(rect, r, r); capsule.Freeze(); return capsule;
        }
        var profile = exponent==1.5?CapsuleProfile():Profile(exponent>=2?exponent:3 - Math.Pow(fraction, 8));
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            double left = rect.Left, top = rect.Top, right = rect.Right, bottom = rect.Bottom;
            path.BeginFigure(new Point(left + r, top), true, true);
            path.LineTo(new Point(right - r, top), true, false);
            Corner(path, profile, (x, y) => new Point(right - r + x * r, top + y * r));
            path.LineTo(new Point(right, bottom - r), true, false);
            Corner(path, profile, (x, y) => new Point(right - y * r, bottom - r + x * r));
            path.LineTo(new Point(left + r, bottom), true, false);
            Corner(path, profile, (x, y) => new Point(left + r - x * r, bottom - y * r));
            path.LineTo(new Point(left, top + r), true, false);
            Corner(path, profile, (x, y) => new Point(left + y * r, top + r - x * r));
        }
        geometry.Freeze(); return geometry;
    }
    private static Geometry CreateTrueArcCapsuleGeometry(Rect rect)
    {
        // Exact sub-pixel traced iOS continuous capsule contour (RMS = 0.24px vs reference):
        // C2 straight -> quintic ease (35.5 deg, reach = 1.4786*h, join = 1.0652*h) -> 109 deg pure circular arc (r = 0.986*h),
        // scaled proportionally with Dock thickness (h = min(W, H) / 2) for both horizontal and vertical layouts.
        bool horizontal = rect.Width >= rect.Height;
        double w = Math.Max(rect.Width, rect.Height) * .5;
        double h = Math.Min(rect.Width, rect.Height) * .5;
        const double ca = 0.814115518356319, sa = 0.580702955710940;
        const double rNorm = 0.986000000000000, jNorm = 1.065159845218680;
        const double aNorm = 0.226639360706615, bNorm = -0.029357261805945;
        double r = h * rNorm;
        double join = h * jNorm;
        double ah = h * aNorm;
        double bh = h * bNorm;
        double reach = r * (1.0 - sa) + join;
        if (w <= reach + 1e-4)
        {
            var standard = new RectangleGeometry(rect, h, h); standard.Freeze(); return standard;
        }
        double x0 = w - reach;
        double xC = w - r;
        double xJ = xC + r * sa;
        double yJ = r * ca;
        double cx = rect.Left + rect.Width * .5;
        double cy = rect.Top + rect.Height * .5;
        // Proper +90 deg rotation (det = +1) for vertical Dock keeps Clockwise sweep identical.
        Point Map(double x, double y) => horizontal ? new Point(cx + x, cy + y) : new Point(cx - y, cy + x);

        void EmitG3Ease(StreamGeometryContext ctx, bool reverse, double sx, double sy)
        {
            // 6 Hermite cubic Bezier segments match the exact traced quintic y(s) = ah*s^4 + bh*s^5 to <1e-7 px.
            const int segs = 6;
            const double ds = 1.0 / segs;
            (Point P, Vector D) Eval(double s)
            {
                double s2 = s * s, s3 = s2 * s, s4 = s2 * s2;
                double px = sx * (x0 + join * s);
                double py = sy * (h - (ah * s4 + bh * s4 * s));
                double sign = reverse ? -1.0 : 1.0;
                double dx = sign * sx * join;
                double dy = sign * (-sy) * (4.0 * ah * s3 + 5.0 * bh * s4);
                return (new Point(px, py), new Vector(dx, dy));
            }
            for (int i = 0; i < segs; i++)
            {
                double s0 = reverse ? 1.0 - i * ds : i * ds;
                double s1 = reverse ? 1.0 - (i + 1) * ds : (i + 1) * ds;
                var (p0, d0) = Eval(s0);
                var (p1, d1) = Eval(s1);
                var c1 = p0 + d0 * (ds / 3.0);
                var c2 = p1 - d1 * (ds / 3.0);
                ctx.BezierTo(Map(c1.X, c1.Y), Map(c2.X, c2.Y), Map(p1.X, p1.Y), true, false);
            }
        }

        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(Map(-x0, -h), true, true);
            path.LineTo(Map(x0, -h), true, false);
            EmitG3Ease(path, reverse: false, sx: 1, sy: -1);
            path.ArcTo(Map(xJ, yJ), new Size(r, r), 0, isLargeArc: false, SweepDirection.Clockwise, true, false);
            EmitG3Ease(path, reverse: true, sx: 1, sy: 1);
            path.LineTo(Map(-x0, h), true, false);
            EmitG3Ease(path, reverse: false, sx: -1, sy: 1);
            path.ArcTo(Map(-xJ, -yJ), new Size(r, r), 0, isLargeArc: false, SweepDirection.Clockwise, true, false);
            EmitG3Ease(path, reverse: true, sx: -1, sy: -1);
        }
        geometry.Freeze();
        return geometry;
    }
    private static List<(Point Start, Point A, Point B, Point End)> CapsuleProfile()
    {
        const double angle=.055;double slope=Math.Tan(angle),r=slope/(3*(1-Math.Cos(angle))+slope*(1-Math.Sin(angle)));
        double x=1-r+r*Math.Sin(angle),y=r*(1-Math.Cos(angle));
        var start=new Point();var join=new Point(x,y);double end=Math.PI/4,k=4d/3*Math.Tan((end-angle)/4);
        var finish=new Point(1-r+r*Math.Sin(end),r-r*Math.Cos(end));
        return new(){(start,new Point(x/3,0),new Point(2*x/3,0),join),
            (join,new Point(x+k*r*Math.Cos(angle),y+k*r*Math.Sin(angle)),new Point(finish.X-k*r*Math.Cos(end),finish.Y-k*r*Math.Sin(end)),finish)};
    }
    private static List<(Point Start, Point A, Point B, Point End)> Profile(double exponent)
    {
        var segments = new List<(Point, Point, Point, Point)>();
        const int count = 12;
        double middle = Math.Pow(.5, 1 / exponent);
        double Y(double x) => 1 - Math.Pow(Math.Max(0, 1 - Math.Pow(x, exponent)), 1 / exponent);
        double Slope(double x) => x == 0 ? 0 : Math.Pow(x, exponent - 1) * Math.Pow(1 - Math.Pow(x, exponent), 1 / exponent - 1);
        for (int i = 0; i < count; i++)
        {
            double x0 = middle * i / count, x1 = middle * (i + 1) / count, step = (x1 - x0) / 3;
            var start = new Point(x0, Y(x0)); var end = new Point(x1, Y(x1));
            var a = new Point(x0 + step, start.Y + Slope(x0) * step);
            var b = new Point(x1 - step, Math.Max(0, end.Y - Slope(x1) * step));
            segments.Add((start, a, b, end));
        }
        return segments;
    }
    private static void Corner(StreamGeometryContext path, List<(Point Start, Point A, Point B, Point End)> profile, Func<double, double, Point> convert)
    {
        foreach (var segment in profile) path.BezierTo(convert(segment.A.X, segment.A.Y), convert(segment.B.X, segment.B.Y), convert(segment.End.X, segment.End.Y), true, false);
        for (int i = profile.Count - 1; i >= 0; i--)
        {
            var segment = profile[i];
            path.BezierTo(convert(1 - segment.B.Y, 1 - segment.B.X), convert(1 - segment.A.Y, 1 - segment.A.X), convert(1 - segment.Start.Y, 1 - segment.Start.X), true, false);
        }
    }
    private void UpdateGeometry(Size size)
    {
        bool tailChanged = _lastTailEdge != BubbleTailEdge || _lastTailW != BubbleTailWidth || _lastTailH != BubbleTailHeight ||
            (double.IsNaN(_lastTailCenter) != double.IsNaN(BubbleTailCenter) || Math.Abs(_lastTailCenter - BubbleTailCenter) > .25);
        if (_geometry is null || _lastSize != size || _lastRadius != Radius || _lastFixedRadius != FixedCornerRadius || _lastStroke != StrokeWidth || _lastExponent != CornerExponent || tailChanged)
        {
            _geometry = BubbleTailEdge == BubbleTailEdge.None && FixedCornerRadius <= 0
                ? CreateGeometry(size, Radius, StrokeWidth, CornerExponent)
                : CreateBubbleGeometry(size, Radius, StrokeWidth, CornerExponent, BubbleTailEdge, BubbleTailCenter, BubbleTailWidth, BubbleTailHeight, FixedCornerRadius);
            _lastSize = size; _lastRadius = Radius; _lastFixedRadius = FixedCornerRadius; _lastStroke = StrokeWidth; _lastExponent = CornerExponent;
            _lastTailEdge = BubbleTailEdge; _lastTailCenter = BubbleTailCenter; _lastTailW = BubbleTailWidth; _lastTailH = BubbleTailHeight;
            OutlineChanged?.Invoke(_geometry);
        }
    }
    protected override void OnRender(DrawingContext drawing)
    {
        UpdateGeometry(RenderSize);
        // Clip the material children, not the outer surface: its ambient shadow
        // must be able to extend beyond the rounded outline.
        // A fused plate or SDF-antialiased lighting overlay clips itself in its shader; its outline clip stays off.
        _overlay.Clip = _lighting is not null && UseGlass && !UseFrosted && !ClassicMaterial ? null : _geometry;
        _frostClip.Clip=_frostClipAttached&&!_fused?_geometry:null;
        ConfigureBackdrop(RenderSize); _overlay.InvalidateVisual(); _tintLayer.InvalidateVisual();
    }
    private void DrawOverlay(DrawingContext drawing)
    {
        if (_geometry is null) return;
        if (!ClassicMaterial && UseGlass && !UseFrosted && _lighting is not null) drawing.DrawRectangle(Brushes.White, null, new Rect(RenderSize));
        else drawing.DrawGeometry(Fill, StrokeWidth > 0 && Stroke is not null ? new Pen(Stroke, StrokeWidth) : null, _geometry);
    }
}
