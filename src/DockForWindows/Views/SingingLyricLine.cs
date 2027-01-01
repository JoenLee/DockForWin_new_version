using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DockForWindows.Services;

namespace DockForWindows.Views;

internal sealed class SingingLyricLine : Control
{
    private sealed class Glyph
    {
        internal Geometry Shape=null!;internal double X,Width,RowX;internal int Row;internal bool Visible=true,IsWhitespace,IsCjkGlyph;internal BitmapSource? Glow,StrokeGlow,DepthVeil;internal Rect GlowBounds,StrokeGlowBounds;
        internal readonly MatrixTransform Transform=new();
        internal readonly LinearGradientBrush Ink=new(){MappingMode=BrushMappingMode.Absolute,GradientStops=new(){new(Colors.White,0),new(Color.FromArgb(102,255,255,255),1)}};
    }
    private sealed class Word
    {
        internal LyricWord? Timing;internal double X,Width;internal Glyph[] Glyphs=Array.Empty<Glyph>();internal LyricWordMotion.Parameters Motion;
    }
    private Word[] _words=Array.Empty<Word>();private LyricLine? _line;private string _text="";private double _width,_height,_mediaMs,_lineDuration=1000,_wrapWidth=-1;private bool _animate;
    private double[] _rowWidths=Array.Empty<double>();private int _usedRows=1;
    private readonly TranslateTransform _origin=new();
    private bool _hasStrokeGlow;
    private Color _strokeGlowColor=Colors.White;
    internal int MaxLines {get;set;}=1;
    internal bool LeftAlign {get;set;}
    internal double LineSpacing {get;set;}=2;
    internal double HorizontalInset {get;set;}
    internal double UnsungAlpha {get;set;}=.4;
    internal bool BreathingMotion {get;set;}
    internal double StrokeGlowLevel {get;set;}=.55;
    private double _backdropLightFactor;
    internal double BackdropLightFactor
    {
        get=>_backdropLightFactor;
        set{value=Math.Clamp(value,0,1);if(Math.Abs(_backdropLightFactor-value)<.008)return;_backdropLightFactor=value;InvalidateVisual();}
    }
    private static Color ResolveGlowColor(Brush brush)
    {
        if(brush is SolidColorBrush solid)return solid.Color;
        if(brush is GradientBrush gradient&&gradient.GradientStops.Count>0)return gradient.GradientStops[gradient.GradientStops.Count/2].Color;
        return Colors.White;
    }
    internal void SetStrokeGlowBrush(Brush? brush)
    {
        bool enabled=brush is not null;
        Color color=brush is null?Colors.White:ResolveGlowColor(brush);
        if(enabled==_hasStrokeGlow&&color==_strokeGlowColor)return;
        _hasStrokeGlow=enabled;_strokeGlowColor=color;
        if(_words.Length>0){
            foreach(var word in _words)
                foreach(var glyph in word.Glyphs)
                    BuildStrokeGlow(glyph);
        }
        InvalidateVisual();
    }
    internal string Text=>_text;
    internal double MediaMilliseconds=>_mediaMs;
    internal int CacheBuilds {get;private set;}
    internal SingingLyricLine(){FontFamily=DesignSystem.LyricFont;FontSize=14;FontWeight=FontWeights.SemiBold;ClipToBounds=true;IsHitTestVisible=false;MinHeight=28;}
    internal void Update(LyricLine? line,string text,double mediaMs,bool animate,double? lineEndMs=null)
    {
        text=TrimText(text.Replace('\r',' ').Replace('\n',' '),512);bool rebuild=!ReferenceEquals(line,_line)||text!=_text;
        double prevMs=_mediaMs;
        _line=line;_text=text;_mediaMs=mediaMs;_animate=animate;_lineDuration=Math.Max(1000,(line?.End?.TotalMilliseconds??lineEndMs??((line?.At.TotalMilliseconds??0)+1000))-(line?.At.TotalMilliseconds??0));
        if(rebuild)Rebuild();
        if(rebuild||((Math.Abs(mediaMs-prevMs)>.5)&&((line is not null&&animate)||(BreathingMotion&&animate&&text.Length>0))))InvalidateVisual();
    }
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);if(e.Property==ForegroundProperty)InvalidateVisual();if(e.Property==FontSizeProperty||e.Property==FontFamilyProperty||e.Property==FontWeightProperty||e.Property==FontStyleProperty||e.Property==FontStretchProperty||e.Property==FlowDirectionProperty){if(_words is not null)Rebuild();InvalidateMeasure();}
    }
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if(MaxLines>1&&Math.Abs(sizeInfo.NewSize.Width-_wrapWidth)>.5){LayoutRows(sizeInfo.NewSize.Width);InvalidateVisual();}
    }
    protected override void OnDpiChanged(DpiScale oldDpi,DpiScale newDpi){base.OnDpiChanged(oldDpi,newDpi);Rebuild();InvalidateMeasure();}
    private static string TrimText(string text,int limit){if(text.Length<=limit)return text;var indices=StringInfo.ParseCombiningCharacters(text);int end=Array.BinarySearch(indices,limit);if(end<0)end=~end-1;return text[..indices[Math.Max(0,end)]];}
    private FormattedText Format(string text)=>new(text,CultureInfo.CurrentUICulture,FlowDirection,new Typeface(FontFamily,FontStyle,FontWeight,FontStretch),FontSize,Brushes.White,VisualTreeHelper.GetDpi(this).PixelsPerDip);
    private static bool IsCjk(char c)=>c is >= '\u3400' and <= '\u9fff' or >= '\u3040' and <= '\u30ff' or >= '\uac00' and <= '\ud7af';
    private static List<string> SplitWrapUnits(string text)
    {
        var units=new List<string>();
        var indices=StringInfo.ParseCombiningCharacters(text);
        int i=0;
        while(i<indices.Length){
            int start=indices[i];
            int next=i+1<indices.Length?indices[i+1]:text.Length;
            char first=text[start];
            if(char.IsWhiteSpace(first)){
                int j=i+1;
                while(j<indices.Length&&char.IsWhiteSpace(text[indices[j]]))j++;
                int end=j<indices.Length?indices[j]:text.Length;
                units.Add(text[start..end]);i=j;
            }else if(IsCjk(first)){
                units.Add(text[start..next]);i++;
            }else{
                int j=i+1;
                while(j<indices.Length&&!char.IsWhiteSpace(text[indices[j]])&&!IsCjk(text[indices[j]]))j++;
                int end=j<indices.Length?indices[j]:text.Length;
                units.Add(text[start..end]);i=j;
            }
        }
        return units;
    }
    private void Rebuild()
    {
        CacheBuilds++;_width=0;_height=FontSize;var words=new List<Word>();var timing=_line?.Words;
        if(timing is {Count:>0}){
            int left=512;for(int i=0;i<timing.Count&&i<256&&left>0;i++){
                var source=timing[i];string text=TrimText(source.Text.Replace('\r',' ').Replace('\n',' '),left);left-=text.Length;if(text.Length==0)continue;
                bool cjk=false;foreach(char c in text)if(IsCjk(c)){cjk=true;break;}
                bool emphasis=(source.End-source.Start).TotalMilliseconds>=1000&&(cjk||text.Trim().Length is >=2 and <=7);
                var word=new Word{Timing=source,X=_width,Motion=LyricWordMotion.Parameters.Create((source.End-source.Start).TotalMilliseconds,emphasis,i==timing.Count-1)};var glyphs=new List<Glyph>();
                if(emphasis){string voiced=text.Trim();double x=Format(text[..(text.Length-text.TrimStart().Length)]).WidthIncludingTrailingWhitespace;var indices=StringInfo.ParseCombiningCharacters(voiced);for(int j=0;j<indices.Length;j++){var glyph=MakeGlyph(voiced[indices[j]..(j+1<indices.Length?indices[j+1]:voiced.Length)],x,word.Motion.Blur);glyphs.Add(glyph);x+=glyph.Width;}word.Width=Format(text).WidthIncludingTrailingWhitespace;}
                else if(MaxLines>1){double x=0;foreach(var unit in SplitWrapUnits(text)){var glyph=MakeGlyph(unit,x,0);glyphs.Add(glyph);x+=glyph.Width;}word.Width=x;}
                else{var glyph=MakeGlyph(text,0,0);glyphs.Add(glyph);word.Width=glyph.Width;}
                word.Glyphs=glyphs.ToArray();words.Add(word);_width+=word.Width;
            }
        }else if(_text.Length>0){
            if(MaxLines>1){
                var glyphs=new List<Glyph>();double x=0;
                foreach(var unit in SplitWrapUnits(_text)){var glyph=MakeGlyph(unit,x,0);glyphs.Add(glyph);x+=glyph.Width;}
                words.Add(new(){Width=x,Glyphs=glyphs.ToArray()});_width=x;
            }else{var glyph=MakeGlyph(_text,0,0);words.Add(new(){Width=glyph.Width,Glyphs=new[]{glyph}});_width=glyph.Width;}
        }
        _words=words.ToArray();
        if(MaxLines>1)LayoutRows(ActualWidth>0?ActualWidth:Width);
        InvalidateMeasure();
    }
    private void LayoutRows(double availableWidth)
    {
        if(MaxLines<=1)return;
        _wrapWidth=availableWidth;
        double usable=availableWidth-HorizontalInset*2;
        double maxWidth=double.IsFinite(usable)&&usable>1?usable:double.PositiveInfinity;
        var flat=new List<Glyph>();
        foreach(var word in _words)
            foreach(var glyph in word.Glyphs)
                flat.Add(glyph);
        var widths=new List<double>{0};
        int row=0;double cursorX=0;
        int i=0;
        while(i<flat.Count){
            var glyph=flat[i];
            if(glyph.IsWhitespace){
                if(cursorX==0){glyph.Visible=false;i++;continue;}
                if(cursorX+glyph.Width>maxWidth){glyph.Visible=false;row++;cursorX=0;widths.Add(0);i++;continue;}
                glyph.Visible=true;glyph.Row=row;glyph.RowX=cursorX;cursorX+=glyph.Width;i++;continue;
            }
            if(!glyph.IsCjkGlyph){
                // Keep contiguous alphabetic / English words indivisible across line wraps,
                // even when emphasis or syllable timing splits them into multiple glyphs.
                int end=i+1;
                double runWidth=glyph.Width;
                while(end<flat.Count&&!flat[end].IsWhitespace&&!flat[end].IsCjkGlyph){
                    runWidth+=flat[end].Width;
                    end++;
                }
                if(cursorX>0&&cursorX+runWidth>maxWidth){
                    row++;cursorX=0;widths.Add(0);
                }
                for(int k=i;k<end;k++){
                    var g=flat[k];
                    if(cursorX>0&&cursorX+g.Width>maxWidth){
                        row++;cursorX=0;widths.Add(0);
                    }
                    g.Visible=true;g.Row=row;g.RowX=cursorX;cursorX+=g.Width;widths[row]=cursorX;
                }
                i=end;
                continue;
            }
            if(cursorX>0&&cursorX+glyph.Width>maxWidth){
                row++;cursorX=0;widths.Add(0);
            }
            glyph.Visible=true;glyph.Row=row;glyph.RowX=cursorX;cursorX+=glyph.Width;widths[row]=cursorX;
            i++;
        }
        _rowWidths=widths.ToArray();
        _usedRows=Math.Max(1,widths.Count);
    }
    private Glyph MakeGlyph(string text,double x,double blur)
    {
        var formatted=Format(text);_height=Math.Max(_height,formatted.Height);
        var shape=formatted.BuildGeometry(new Point());
        bool isWhitespace=string.IsNullOrWhiteSpace(text);
        bool isCjk=text.Length>0&&IsCjk(text[0]);
        double width=formatted.WidthIncludingTrailingWhitespace;
        if(!isWhitespace&&!isCjk&&!shape.Bounds.IsEmpty&&shape.Bounds.Width>0){
            // Puff Latin/English rounded lyrics two weight levels bolder (Bold -> Heavy/Black) with unified rounded geometry
            // so semi-transparent unsung karaoke sweeps stay 100% seamless with zero stroke-overlap artifacts.
            double extraBold=Math.Clamp(FontSize*.058,.55,1.05);
            var boldPen=new Pen(Brushes.White,extraBold){LineJoin=PenLineJoin.Round,StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
            boldPen.Freeze();
            var widened=shape.GetWidenedPathGeometry(boldPen,.12,ToleranceType.Absolute);
            shape=Geometry.Combine(shape,widened,GeometryCombineMode.Union,null,.12,ToleranceType.Absolute);
            width+=extraBold*.55;
        }
        shape.Freeze();
        var glyph=new Glyph{Shape=shape,X=x,Width=width,IsWhitespace=isWhitespace,IsCjkGlyph=isCjk};
        if(blur>0&&!shape.Bounds.IsEmpty&&shape.Bounds.Width>0){
            double radius=Math.Min(.3,blur*.3)*FontSize,pad=Math.Ceiling(radius*3+2);var bounds=shape.Bounds;
            double dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip,w=bounds.Width+2*pad,h=bounds.Height+2*pad;
            int pw=Math.Max(1,(int)Math.Ceiling(w*dpi)),ph=Math.Max(1,(int)Math.Ceiling(h*dpi));var visual=new DrawingVisual();
            using(var dc=visual.RenderOpen()){dc.PushTransform(new TranslateTransform(pad-bounds.X,pad-bounds.Y));dc.DrawGeometry(Brushes.White,null,shape);dc.Pop();}
            var raster=new RenderTargetBitmap(pw,ph,96*dpi,96*dpi,PixelFormats.Pbgra32);raster.Render(visual);
            glyph.Glow=BlurAlpha(raster,radius*dpi*.5,Colors.White,1);glyph.GlowBounds=new Rect(bounds.X-pad,bounds.Y-pad,w,h);
        }
        BuildStrokeGlow(glyph);
        return glyph;
    }
    private static void DeriveGlowPalette(Color raw,out Color outerGlow,out Color innerGlow,out Color veilTint,out double brightT)
    {
        double r=raw.R/255d,g=raw.G/255d,b=raw.B/255d;
        double max=Math.Max(r,Math.Max(g,b)),min=Math.Min(r,Math.Min(g,b));
        double chroma=max-min;
        double lum=.2126*r+.7152*g+.0722*b;
        double lumT=Math.Clamp((lum-.56)/.34,0,1);
        lumT=lumT*lumT*(3-2*lumT);
        double lowChromaT=Math.Clamp((.22-chroma)/.18,0,1);
        lowChromaT=lowChromaT*lowChromaT*(3-2*lowChromaT);
        brightT=Math.Clamp(lumT*(.68+.32*lowChromaT),0,1);

        // Preserve vibrant album glow color; on near-white/silver covers add a subtle pearl-blue glow tint so it remains luminous.
        double tintMix=lowChromaT*lumT*.32;
        double or=r+(0.72-r)*tintMix,og=g+(0.84-g)*tintMix,ob=b+(1.00-b)*tintMix;
        outerGlow=Color.FromRgb((byte)Math.Clamp(Math.Round(or*255),0,255),(byte)Math.Clamp(Math.Round(og*255),0,255),(byte)Math.Clamp(Math.Round(ob*255),0,255));

        // Concentrated inner luminous halo in the exact same album hue (saturated jewel luminance, never black/muddy).
        double oLum=.2126*or+.7152*og+.0722*ob;
        double satBoost=1.36;
        double sr=Math.Clamp(oLum+(or-oLum)*satBoost,0,1);
        double sg=Math.Clamp(oLum+(og-oLum)*satBoost,0,1);
        double sb=Math.Clamp(oLum+(ob-oLum)*satBoost,0,1);
        if(lowChromaT>.45){
            double coolMix=lowChromaT*.55;
            sr=sr+(0.34-sr)*coolMix;sg=sg+(0.48-sg)*coolMix;sb=sb+(0.72-sb)*coolMix;
        }
        double sLum=Math.Max(.01,.2126*sr+.7152*sg+.0722*sb);
        double targetLum=Math.Clamp(Math.Min(sLum*.74,.46),.30,.48);
        double scale=targetLum/sLum;
        innerGlow=Color.FromRgb((byte)Math.Clamp(Math.Round(sr*scale*255),0,255),(byte)Math.Clamp(Math.Round(sg*scale*255),0,255),(byte)Math.Clamp(Math.Round(sb*scale*255),0,255));

        // Wide, ultra-soft atmospheric depth pocket tinted by the album color so bright particles softly recede behind words.
        veilTint=Color.FromRgb(
            (byte)Math.Clamp(Math.Round(10+or*28),10,42),
            (byte)Math.Clamp(Math.Round(13+og*30),12,46),
            (byte)Math.Clamp(Math.Round(20+ob*38),18,62));
    }
    private void BuildStrokeGlow(Glyph glyph)
    {
        if(!_hasStrokeGlow||glyph.IsWhitespace||glyph.Shape.Bounds.IsEmpty||glyph.Shape.Bounds.Width<=0){glyph.StrokeGlow=null;glyph.DepthVeil=null;glyph.StrokeGlowBounds=Rect.Empty;return;}
        double dpi=Math.Max(1,VisualTreeHelper.GetDpi(this).PixelsPerDip);
        double veilSigmaDip=4.5,pad=Math.Ceiling(veilSigmaDip*2.6+2);
        var bounds=glyph.Shape.Bounds;
        double w=bounds.Width+2*pad,h=bounds.Height+2*pad;
        int pw=Math.Max(1,(int)Math.Ceiling(w*dpi)),ph=Math.Max(1,(int)Math.Ceiling(h*dpi));
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen()){dc.PushTransform(new TranslateTransform(pad-bounds.X,pad-bounds.Y));dc.DrawGeometry(Brushes.White,null,glyph.Shape);dc.Pop();}
        var raster=new RenderTargetBitmap(pw,ph,96*dpi,96*dpi,PixelFormats.Pbgra32);raster.Render(visual);
        int stride=pw*4;var rawPixels=new byte[stride*ph];raster.CopyPixels(rawPixels,stride,0);
        var srcAlpha=new byte[pw*ph];
        for(int i=0;i<srcAlpha.Length;i++)srcAlpha[i]=rawPixels[i*4+3];

        DeriveGlowPalette(_strokeGlowColor,out var outerGlow,out var innerGlow,out var veilTint,out _);

        // 1) Wide soft depth cushion behind the text so bright background particles never visually collide with letter strokes.
        var veilBlur=BlurMask(srcAlpha,pw,ph,veilSigmaDip*dpi*.60);
        glyph.DepthVeil=TintMask(veilBlur,pw,ph,raster.DpiX,raster.DpiY,veilTint,1.15);

        // 2) Dual-layer pure luminous glow (outer dreamy album bloom + inner concentrated album-hue halo), zero hard/black stroke.
        var outerBlur=BlurMask(srcAlpha,pw,ph,2.9*dpi*.65);
        var innerBlur=BlurMask(srcAlpha,pw,ph,1.15*dpi*.65);
        var glowPixels=new byte[stride*ph];
        for(int i=0;i<outerBlur.Length;i++){
            double aOut=Math.Clamp(outerBlur[i]*1.48/255d,0,1);
            double aIn=Math.Clamp(innerBlur[i]*1.55/255d,0,1);
            double invIn=1.0-aIn;
            double outA=aIn+aOut*invIn;
            double premulR=innerGlow.R*aIn+outerGlow.R*aOut*invIn;
            double premulG=innerGlow.G*aIn+outerGlow.G*aOut*invIn;
            double premulB=innerGlow.B*aIn+outerGlow.B*aOut*invIn;
            int at=i*4;
            glowPixels[at+0]=(byte)Math.Clamp(Math.Round(premulB),0,255);
            glowPixels[at+1]=(byte)Math.Clamp(Math.Round(premulG),0,255);
            glowPixels[at+2]=(byte)Math.Clamp(Math.Round(premulR),0,255);
            glowPixels[at+3]=(byte)Math.Clamp(Math.Round(outA*255),0,255);
        }
        var glowBmp=BitmapSource.Create(pw,ph,raster.DpiX,raster.DpiY,PixelFormats.Pbgra32,null,glowPixels,stride);
        glowBmp.Freeze();
        glyph.StrokeGlow=glowBmp;
        glyph.StrokeGlowBounds=new Rect(bounds.X-pad,bounds.Y-pad,w,h);
    }
    private static double[] BlurMask(byte[] srcAlpha,int w,int h,double sigma)
    {
        sigma=Math.Max(.1,sigma);int r=(int)Math.Ceiling(sigma*2.6);var weights=new double[r*2+1];double total=0;
        for(int i=-r;i<=r;i++){double value=Math.Exp(-i*i/(2*sigma*sigma));weights[i+r]=value;total+=value;}
        for(int i=0;i<weights.Length;i++)weights[i]/=total;
        var pass=new double[w*h];
        for(int y=0;y<h;y++){
            int row=y*w;
            for(int x=0;x<w;x++){
                double value=0;
                int kMin=Math.Max(-r,-x),kMax=Math.Min(r,w-1-x);
                for(int k=kMin;k<=kMax;k++)value+=srcAlpha[row+x+k]*weights[k+r];
                pass[row+x]=value;
            }
        }
        var dst=new double[w*h];
        for(int y=0;y<h;y++){
            int row=y*w;
            int kMin=Math.Max(-r,-y),kMax=Math.Min(r,h-1-y);
            for(int x=0;x<w;x++){
                double value=0;
                for(int k=kMin;k<=kMax;k++)value+=pass[(y+k)*w+x]*weights[k+r];
                dst[row+x]=value;
            }
        }
        return dst;
    }
    private static BitmapSource TintMask(double[] mask,int w,int h,double dpiX,double dpiY,Color tint,double boost)
    {
        int stride=w*4;var pixels=new byte[stride*h];
        for(int i=0;i<mask.Length;i++){
            int at=i*4;byte a=(byte)Math.Clamp(Math.Round(mask[i]*boost),0,255);
            pixels[at+0]=(byte)(tint.B*a/255);pixels[at+1]=(byte)(tint.G*a/255);pixels[at+2]=(byte)(tint.R*a/255);pixels[at+3]=a;
        }
        var result=BitmapSource.Create(w,h,dpiX,dpiY,PixelFormats.Pbgra32,null,pixels,stride);result.Freeze();return result;
    }
    // Cache one Gaussian alpha image at line construction, avoiding a live per-character Effect or per-frame wide Pen tessellation.
    private static BitmapSource BlurAlpha(BitmapSource source,double sigma,Color tint,double boost)
    {
        int w=source.PixelWidth,h=source.PixelHeight,stride=w*4;var pixels=new byte[stride*h];source.CopyPixels(pixels,stride,0);
        var srcAlpha=new byte[w*h];for(int i=0;i<srcAlpha.Length;i++)srcAlpha[i]=pixels[i*4+3];
        return TintMask(BlurMask(srcAlpha,w,h,sigma),w,h,source.DpiX,source.DpiY,tint,boost);
    }
    // Continuous reveal frontier: pauses hold position; leading/trailing half-fades follow the reference mask timeline.
    private double Frontier(double fade)
    {
        double cursor=-1.5*fade;for(int i=0;i<_words.Length;i++){var word=_words[i];if(word.Timing is not {} timing)continue;double p=Math.Clamp((_mediaMs-timing.Start.TotalMilliseconds)/Math.Max(1,(timing.End-timing.Start).TotalMilliseconds),0,1);cursor+=(word.Width+(i==0?1.5*fade:0)+(i==_words.Length-1?.5*fade:0))*p;}return cursor;
    }
    protected override Size MeasureOverride(Size available)=>MaxLines>1
        ?new(double.IsFinite(available.Width)?available.Width:_width,double.IsFinite(available.Height)?available.Height:Math.Max(36,_height*MaxLines+LineSpacing*(MaxLines-1)))
        :new(Math.Min(double.IsFinite(available.Width)?available.Width:_width,_width),36);
    protected override void OnRender(DrawingContext dc)
    {
        if(MaxLines>1&&Math.Abs(ActualWidth-_wrapWidth)>.5)LayoutRows(ActualWidth);
        bool lineMotion=_line is not null&&_animate&&!SystemParameters.HighContrast;
        bool hasWordTiming=_line?.Words.Count>0&&lineMotion;
        bool syntheticSweep=!hasWordTiming&&lineMotion&&MaxLines>1&&_width>0;
        bool dynamic=hasWordTiming||syntheticSweep;
        double fade=_height*.82;
        double sweepDuration=_line?.End is not null?_lineDuration:Math.Min(_lineDuration,Math.Max(1200,_text.Length*420d));
        double frontier;
        if(hasWordTiming)frontier=Frontier(fade);
        else if(syntheticSweep){
            double p=Math.Clamp((_mediaMs-_line!.At.TotalMilliseconds)/Math.Max(300,sweepDuration),0,1);
            frontier=-fade*.5+(_width+fade)*p;
        }else frontier=0;
        double focus=dynamic?Math.Clamp(frontier,0,_width):0;
        double breathY=0;
        if(BreathingMotion&&_animate&&!SystemParameters.HighContrast&&_line is not null){
            double finishMs=_line.Words.Count>0?_line.Words[^1].End.TotalMilliseconds:_line.At.TotalMilliseconds+sweepDuration;
            double idleMs=_mediaMs-finishMs;
            if(idleMs>120){
                // Gently float up and down like breathing while waiting for the next lyric line.
                double weight=Math.Clamp((idleMs-120)/480d,0,1);
                weight=weight*weight*(3-2*weight);
                breathY=Math.Sin((idleMs-120)/1000d*2.4)*1.6*weight;
            }
        }
        bool multiline=MaxLines>1;
        double rowHeight=_height;
        double rowStep=rowHeight+LineSpacing;
        int page=0;
        if(multiline&&_usedRows>MaxLines){
            int pageCount=(_usedRows+MaxLines-1)/MaxLines;
            if(dynamic){
                int activeRow=0;
                foreach(var word in _words)
                    foreach(var glyph in word.Glyphs)
                        if(glyph.Visible&&word.X+glyph.X<=frontier)activeRow=Math.Max(activeRow,glyph.Row);
                page=Math.Clamp(activeRow/MaxLines,0,pageCount-1);
            }else if(_line is not null&&sweepDuration>0){
                double progress=Math.Clamp((_mediaMs-_line.At.TotalMilliseconds)/sweepDuration,0,.9999);
                page=Math.Clamp((int)(progress*pageCount),0,pageCount-1);
            }
        }
        int pageStart=page*MaxLines,pageEnd=Math.Min(_usedRows,pageStart+MaxLines);
        int visibleRows=multiline?Math.Max(1,pageEnd-pageStart):1;
        double totalHeight=multiline?visibleRows*rowHeight+Math.Max(0,visibleRows-1)*LineSpacing:_height;
        _origin.X=multiline?0:(_width<=ActualWidth?(ActualWidth-_width)/2:-Math.Clamp(focus-ActualWidth*.5,0,Math.Max(0,_width-ActualWidth)));
        _origin.Y=(ActualHeight-totalHeight)/2+breathY;
        dc.PushTransform(_origin);
        Color color=(Foreground as SolidColorBrush)?.Color??Colors.White;
        DeriveGlowPalette(_strokeGlowColor,out _,out _,out _,out double brightGlowT);
        // Wide, soft depth cushion separates lyrics from bright particles behind them; the letter edge itself stays a pure luminous glow.
        double depthVeilOp=_hasStrokeGlow?Math.Min(.84,.38+.28*brightGlowT+.12*_backdropLightFactor):0;
        double glowStrength=_hasStrokeGlow?Math.Clamp((.58+.50*StrokeGlowLevel)*(1.0+.30*_backdropLightFactor),0,1.24):0;
        foreach(var word in _words){
            bool timedWord=hasWordTiming&&word.Timing is not null;
            bool sweepGlyph=timedWord||syntheticSweep;
            for(int j=0;j<word.Glyphs.Length;j++){
                var glyph=word.Glyphs[j];
                if(multiline&&(!glyph.Visible||glyph.Row<pageStart||glyph.Row>=pageEnd))continue;
                LyricWordMotion.Pose pose;
                if(timedWord){
                    pose=LyricWordMotion.At(word.Motion,_mediaMs-word.Timing!.Start.TotalMilliseconds,j,word.Glyphs.Length);
                }else if(syntheticSweep){
                    double charStartMs=_line!.At.TotalMilliseconds+(word.X+glyph.X)/Math.Max(1,_width)*sweepDuration;
                    double charDur=Math.Max(220,glyph.Width/Math.Max(1,_width)*sweepDuration);
                    pose=LyricWordMotion.At(LyricWordMotion.Parameters.Create(charDur,false,false),_mediaMs-charStartMs);
                }else if(lineMotion&&_line?.Words.Count==0){
                    pose=LyricWordMotion.At(LyricWordMotion.Parameters.Create(_lineDuration,false,false),_mediaMs-_line.At.TotalMilliseconds);
                }else{
                    pose=new LyricWordMotion.Pose(0,0,1,0);
                }
                double baseX=multiline?(LeftAlign?HorizontalInset+glyph.RowX:Math.Max(HorizontalInset,(ActualWidth-_rowWidths[glyph.Row])/2)+glyph.RowX):word.X+glyph.X;
                double baseY=multiline?(glyph.Row-pageStart)*rowStep:0;
                double centerX=glyph.Width/2,centerY=_height/2;
                glyph.Transform.Matrix=new Matrix(pose.Scale,0,0,pose.Scale,baseX+pose.X*FontSize+centerX*(1-pose.Scale),baseY+pose.Y*FontSize+centerY*(1-pose.Scale));
                dc.PushTransform(glyph.Transform);
                double sang=1;
                if(sweepGlyph){
                    double glyphCenter=word.X+glyph.X+glyph.Width*.5;
                    double rawSang=Math.Clamp((frontier-(glyphCenter-fade*.5))/Math.Max(1,fade),0,1);
                    sang=rawSang*rawSang*(3-2*rawSang);
                }
                if(depthVeilOp>.02&&glyph.DepthVeil is not null){
                    double vOp=Math.Min(1,depthVeilOp*(.62+.38*sang));
                    dc.PushOpacity(vOp);
                    dc.DrawImage(glyph.DepthVeil,glyph.StrokeGlowBounds);
                    dc.Pop();
                }
                if(glowStrength>0&&glyph.StrokeGlow is not null){
                    double glyphGlow=Math.Min(1,glowStrength*(.26+.74*sang));
                    if(glyphGlow>.02){
                        dc.PushOpacity(glyphGlow);
                        dc.DrawImage(glyph.StrokeGlow,glyph.StrokeGlowBounds);
                        dc.Pop();
                    }
                }
                else if(pose.Glow>0&&glyph.Glow is not null){dc.PushOpacity(pose.Glow);dc.DrawImage(glyph.Glow,glyph.GlowBounds);dc.Pop();}
                Brush ink=Foreground;if(sweepGlyph){var unsung=Color.FromArgb((byte)Math.Round(color.A*UnsungAlpha),color.R,color.G,color.B);if(glyph.Ink.GradientStops[0].Color!=color)glyph.Ink.GradientStops[0].Color=color;if(glyph.Ink.GradientStops[1].Color!=unsung)glyph.Ink.GradientStops[1].Color=unsung;double center=frontier-word.X-glyph.X;glyph.Ink.StartPoint=new(center-fade/2,0);glyph.Ink.EndPoint=new(center+fade/2,0);ink=glyph.Ink;}
                dc.DrawGeometry(ink,null,glyph.Shape);dc.Pop();
            }
        }
        dc.Pop();
    }
}
