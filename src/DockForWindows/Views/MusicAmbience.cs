using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DockForWindows.Views;

internal static class MusicArtwork
{
    internal static Color Emission(Color color){double low=Math.Min(color.R,Math.Min(color.G,color.B)),high=Math.Max(color.R,Math.Max(color.G,color.B));if(high<1)return color;double floor=high-low>10?low*.75:0,scale=255/(high-floor);return Color.FromRgb((byte)Math.Clamp(Math.Round((color.R-floor)*scale),0,255),(byte)Math.Clamp(Math.Round((color.G-floor)*scale),0,255),(byte)Math.Clamp(Math.Round((color.B-floor)*scale),0,255));}
    internal static Color RichEmission(Color color)
    {
        var neon = Emission(color);
        RgbToHsv(neon, out double h, out double s, out double v);
        if (s < .04) return Color.FromRgb(118, 134, 158);
        double sat = Math.Clamp(.36 + s * .82, .84, 1.0);
        double val = Math.Clamp(.70 + v * .16, .72, .86);
        var c = HsvToRgb(h, sat, val);
        // Prevent inherently high-luminance hues (yellow/cyan/lime) from washing out on pure white.
        double lum = (.2126 * c.R + .7152 * c.G + .0722 * c.B) / 255d;
        if (lum > .62) c = HsvToRgb(h, sat, val * (.62 / lum));
        return c;
    }
    internal static Color StainedTint(Color color)
    {
        var neon = Emission(color);
        RgbToHsv(neon, out double h, out double s, out double _);
        if (s < .04) return Color.FromRgb(86, 102, 128);
        // Pure jewel-tone chroma (S = 1, zero grey/black mud) simulating colored optical transmission on white glass.
        var c = HsvToRgb(h, 1.0, .64);
        double lum = (.2126 * c.R + .7152 * c.G + .0722 * c.B) / 255d;
        if (lum > .48) c = HsvToRgb(h, 1.0, .64 * (.48 / lum));
        return c;
    }
    internal static Color LerpColor(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromRgb(
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }
    private static void RgbToHsv(Color c, out double h, out double s, out double v)
    {
        double r = c.R / 255d, g = c.G / 255d, b = c.B / 255d;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        v = max;
        s = max <= 1e-6 ? 0 : d / max;
        if (d <= 1e-6) { h = 0; return; }
        if (max == r) h = ((g - b) / d) % 6;
        else if (max == g) h = (b - r) / d + 2;
        else h = (r - g) / d + 4;
        h *= 60;
        if (h < 0) h += 360;
    }
    private static Color HsvToRgb(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360;
        double c = v * s, x = c * (1 - Math.Abs((h / 60) % 2 - 1)), m = v - c;
        double r, g, b;
        if (h < 60) { r = c; g = x; b = 0; }
        else if (h < 120) { r = x; g = c; b = 0; }
        else if (h < 180) { r = 0; g = c; b = x; }
        else if (h < 240) { r = 0; g = x; b = c; }
        else if (h < 300) { r = x; g = 0; b = c; }
        else { r = c; g = 0; b = x; }
        return Color.FromRgb(
            (byte)Math.Clamp(Math.Round((r + m) * 255), 0, 255),
            (byte)Math.Clamp(Math.Round((g + m) * 255), 0, 255),
            (byte)Math.Clamp(Math.Round((b + m) * 255), 0, 255));
    }
    internal static (BitmapSource? Image,Color[] Colors) Decode(byte[]? bytes)
    {
        var fallback=new[]{Color.FromRgb(30,96,116),Color.FromRgb(64,81,143),Color.FromRgb(111,64,126)};if(bytes is not {Length:>0})return (null,fallback);
        using var input=new MemoryStream(bytes);var header=BitmapDecoder.Create(input,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None).Frames[0];int width=header.PixelWidth,height=header.PixelHeight;input.Position=0;
        var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;if(width>=height)image.DecodePixelWidth=128;else image.DecodePixelHeight=128;image.StreamSource=input;image.EndInit();image.Freeze();var converted=new FormatConvertedBitmap(image,PixelFormats.Bgra32,null,0);converted.Freeze();int stride=converted.PixelWidth*4;var pixels=new byte[stride*converted.PixelHeight];converted.CopyPixels(pixels,stride,0);
        var weights=new double[512];var red=new double[512];var green=new double[512];var blue=new double[512];var counts=new int[512];
        for(int y=0;y<converted.PixelHeight;y+=3)for(int x=0;x<converted.PixelWidth;x+=3){int p=y*stride+x*4;if(pixels[p+3]<64)continue;int r=pixels[p+2],g=pixels[p+1],b=pixels[p],max=Math.Max(r,Math.Max(g,b)),min=Math.Min(r,Math.Min(g,b)),key=(r>>5)*64+(g>>5)*8+(b>>5);double sat=(max-min)/255d;double neutralPenalty=(max<28||min>235)?.15:1d;weights[key]+=(.12+sat*1.4)*neutralPenalty;red[key]+=r;green[key]+=g;blue[key]+=b;counts[key]++;}
        var colors=new System.Collections.Generic.List<Color>();foreach(int index in Enumerable.Range(0,512).OrderByDescending(i=>weights[i])){if(counts[index]==0)break;var color=Color.FromRgb((byte)(red[index]/counts[index]),(byte)(green[index]/counts[index]),(byte)(blue[index]/counts[index]));if(colors.All(c=>Math.Abs(c.R-color.R)+Math.Abs(c.G-color.G)+Math.Abs(c.B-color.B)>85))colors.Add(color);if(colors.Count==3)break;}
        if(colors.Count==0)return (image,fallback);while(colors.Count<3)colors.Add(colors[0]);return (image,colors.ToArray());
    }
}
internal sealed class MusicAmbience : FrameworkElement
{
    private readonly SolidColorBrush _base=new(Color.FromArgb(118,16,18,24));private readonly RadialGradientBrush[] _glow={new(),new(),new()};
    private Color[] _colors={Color.FromRgb(30,96,116),Color.FromRgb(64,81,143),Color.FromRgb(111,64,126)};
    private double _lastTick=-1,_particleDarken,_lightFactor,_lastEnergy;
    internal MusicAmbience(){IsHitTestVisible=false;SetPalette(_colors);}
    private void UpdateBaseColor()
    {
        byte a=(byte)Math.Round(118+48*_particleDarken+22*_lightFactor);
        byte r=(byte)Math.Round(16-6*_particleDarken);
        byte g=(byte)Math.Round(18-6*_particleDarken);
        byte b=(byte)Math.Round(24-7*_particleDarken);
        _base.Color=Color.FromArgb(a,r,g,b);
    }
    private void ApplyGlowStops()
    {
        byte a0=(byte)Math.Round(76+52*_lightFactor);
        byte a1=(byte)Math.Round(28+24*_lightFactor);
        for(int i=0;i<3;i++){
            _glow[i].RadiusX=.82;_glow[i].RadiusY=1.25;_glow[i].GradientStops.Clear();
            var c=MusicArtwork.LerpColor(MusicArtwork.Emission(_colors[i]),MusicArtwork.RichEmission(_colors[i]),_lightFactor);
            _glow[i].GradientStops.Add(new GradientStop(Color.FromArgb(a0,c.R,c.G,c.B),0));
            _glow[i].GradientStops.Add(new GradientStop(Color.FromArgb(a1,c.R,c.G,c.B),.55));
            _glow[i].GradientStops.Add(new GradientStop(Color.FromArgb(0,c.R,c.G,c.B),1));
        }
    }
    internal void SetParticleDarken(double factor)
    {
        factor=Math.Clamp(factor,0,1);
        if(Math.Abs(_particleDarken-factor)<.01)return;
        _particleDarken=factor;
        UpdateBaseColor();
        InvalidateVisual();
    }
    internal void SetLightFactor(double factor)
    {
        factor=Math.Clamp(factor,0,1);
        if(Math.Abs(_lightFactor-factor)<.006)return;
        _lightFactor=factor;
        UpdateBaseColor();
        ApplyGlowStops();
        for(int i=0;i<3;i++)_glow[i].Opacity=Math.Min(1,(.72+Math.Clamp(_lastEnergy,0,1)*.28)*(1+.32*_lightFactor));
        InvalidateVisual();
    }
    internal void SetPalette(Color[] colors)
    {
        _colors=colors;
        ApplyGlowStops();
        _lastTick=-1;Tick(0,0);
    }
    internal void Tick(double time,double energy){_lastEnergy=energy;if(_lastTick>=0&&Math.Abs(time-_lastTick)<.05)return;_lastTick=time;for(int i=0;i<3;i++){_glow[i].Center=_glow[i].GradientOrigin=new Point(.5+.4*Math.Sin(time*.25+i*2.1),.5+.35*Math.Cos(time*.31+i*1.7));_glow[i].Opacity=Math.Min(1,(.72+Math.Clamp(energy,0,1)*.28)*(1+.32*_lightFactor));}InvalidateVisual();}
    protected override void OnRender(DrawingContext dc){var rect=new Rect(RenderSize);dc.DrawRectangle(_base,null,rect);foreach(var brush in _glow)dc.DrawRectangle(brush,null,rect);}
}
