using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DockForWindows.Models;

namespace DockForWindows.Views;

public static class IconPresentation
{
    private sealed class Variants { public ImageSource? Light, Dark, Naked, NakedHiRes; }
    private static readonly ConditionalWeakTable<ImageSource,Variants> Cache = new();
    [ThreadStatic] private static byte[]? _scratch;
    public static ImageSource? Normalize(ImageSource? source, ItemKind kind, bool dark, bool preservePlate=false, int targetSize=128)
    {
        if(source is null)return source;
        if(kind==ItemKind.RecycleBin&&preservePlate)return source;
        bool hiRes=!preservePlate&&targetSize>128;
        var cache=Cache.GetOrCreateValue(source);
        var ready=preservePlate?(dark?cache.Dark:cache.Light):(hiRes?cache.NakedHiRes:cache.Naked);
        if(ready is not null)return ready;
        int size=preservePlate?256:Math.Clamp(targetSize,96,256);
        int analyzeSize=preservePlate?Math.Max(size,192):Math.Max(size,128);
        double aspect=source.Width>0 && source.Height>0?source.Width/source.Height:1;
        double drawWidth=aspect>=1?analyzeSize:analyzeSize*aspect,drawHeight=aspect>=1?analyzeSize/aspect:analyzeSize;
        var drawing=new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(drawing,BitmapScalingMode.HighQuality);
        using(var dc=drawing.RenderOpen()) dc.DrawImage(source,new Rect((analyzeSize-drawWidth)/2,(analyzeSize-drawHeight)/2,drawWidth,drawHeight));
        var bitmap=new RenderTargetBitmap(analyzeSize,analyzeSize,96,96,PixelFormats.Pbgra32); bitmap.Render(drawing);
        int byteCount=analyzeSize*analyzeSize*4;
        var pixels=_scratch is {Length:var len}&&len>=byteCount?_scratch:_scratch=new byte[byteCount];
        bitmap.CopyPixels(pixels,analyzeSize*4,0);
        int left=analyzeSize,top=analyzeSize,right=-1,bottom=-1,opaque=0,white=0;
        for(int y=0;y<analyzeSize;y++)for(int x=0;x<analyzeSize;x++){
            int p=(y*analyzeSize+x)*4; if(pixels[p+3]<40)continue;
            left=Math.Min(left,x);right=Math.Max(right,x);top=Math.Min(top,y);bottom=Math.Max(bottom,y); opaque++;
            if(Math.Min(pixels[p],Math.Min(pixels[p+1],pixels[p+2]))>pixels[p+3]*.88)white++;
        }
        if(right<left||bottom<top)return source;
        int width=right-left+1,height=bottom-top+1;
        bool square=Math.Abs(width-height)<=Math.Max(width,height)*.12;
        int edge=0,frameEdge=0,moatEmpty=0,total=0;
        int frameRim=Math.Max(8,Math.Min(width,height)/24);
        int moatInset=Math.Max(frameRim+4,Math.Min(width,height)/10);
        for(int i=1;i<9;i++){
            int x=left+width*i/10,y=top+height*i/10;
            foreach(var p in new[]{(top*analyzeSize+x)*4,((bottom)*analyzeSize+x)*4,(y*analyzeSize+left)*4,(y*analyzeSize+right)*4}){total++;if(pixels[p+3]>150)edge++;}
            byte MaxBand(int sx,int sy,int dx,int dy){byte m=0;for(int d=0;d<6;d++){int px=Math.Clamp(sx+dx*d,0,analyzeSize-1),py=Math.Clamp(sy+dy*d,0,analyzeSize-1);m=Math.Max(m,pixels[(py*analyzeSize+px)*4+3]);}return m;}
            if(MaxBand(x,top,0,1)>=30)frameEdge++;
            if(MaxBand(x,bottom,0,-1)>=30)frameEdge++;
            if(MaxBand(left,y,1,0)>=30)frameEdge++;
            if(MaxBand(right,y,-1,0)>=30)frameEdge++;
            if(width>moatInset*2&&height>moatInset*2){
                if(pixels[((top+moatInset)*analyzeSize+x)*4+3]<25)moatEmpty++;
                if(pixels[((bottom-moatInset)*analyzeSize+x)*4+3]<25)moatEmpty++;
                if(pixels[(y*analyzeSize+(left+moatInset))*4+3]<25)moatEmpty++;
                if(pixels[(y*analyzeSize+(right-moatInset))*4+3]<25)moatEmpty++;
            }
        }
        bool regular=square && opaque/(double)(width*height)>.83 && edge>total*.5;
        bool hasOuterFrame=square && !regular && frameEdge>=total*.75 && moatEmpty>=total*.9;
        bool cleanedPixels=false;
        if(hasOuterFrame)
        {
            // Legacy Windows shell icons often carry a faint square border around a small centered icon.
            // Clear the outer frame band and tightly re-crop so the icon scales up to match normal icons.
            int innerLeft=analyzeSize,innerTop=analyzeSize,innerRight=-1,innerBottom=-1,innerOpaque=0,innerWhite=0;
            int minX=left+frameRim,maxX=right-frameRim,minY=top+frameRim,maxY=bottom-frameRim;
            for(int y=minY;y<=maxY;y++)for(int x=minX;x<=maxX;x++){
                int p=(y*analyzeSize+x)*4; if(pixels[p+3]<25)continue;
                innerLeft=Math.Min(innerLeft,x);innerRight=Math.Max(innerRight,x);innerTop=Math.Min(innerTop,y);innerBottom=Math.Max(innerBottom,y);
                if(pixels[p+3]>=40){innerOpaque++;if(Math.Min(pixels[p],Math.Min(pixels[p+1],pixels[p+2]))>pixels[p+3]*.88)innerWhite++;}
            }
            if(innerRight-innerLeft>=15 && innerBottom-innerTop>=15){
                for(int y=0;y<analyzeSize;y++)for(int x=0;x<analyzeSize;x++)
                    if(x<minX||x>maxX||y<minY||y>maxY)
                    {int p=(y*analyzeSize+x)*4;pixels[p]=pixels[p+1]=pixels[p+2]=pixels[p+3]=0;}
                left=innerLeft;top=innerTop;right=innerRight;bottom=innerBottom;
                width=right-left+1;height=bottom-top+1;opaque=innerOpaque;white=innerWhite;
                square=Math.Abs(width-height)<=Math.Max(width,height)*.12;
                regular=square && opaque/(double)(width*height)>.83;
                cleanedPixels=true;
            }
        }
        bool monochromeWhite=!regular && white>opaque*.88;
        BitmapSource foreground;
        if(cleanedPixels)
        {
            var cleaned=BitmapSource.Create(analyzeSize,analyzeSize,96,96,PixelFormats.Pbgra32,null,pixels,analyzeSize*4);
            foreground=new CroppedBitmap(cleaned,new Int32Rect(left,top,width,height));
        }
        else if(source is BitmapSource rawBitmap && rawBitmap.PixelWidth>=analyzeSize && rawBitmap.PixelHeight>=analyzeSize)
        {
            // Crop directly from the full-resolution source bitmap (single resample pass -> razor sharp).
            double sx=rawBitmap.PixelWidth/drawWidth, sy=rawBitmap.PixelHeight/drawHeight;
            double ox=(analyzeSize-drawWidth)/2, oy=(analyzeSize-drawHeight)/2;
            int rx=Math.Clamp((int)Math.Floor((left-ox)*sx),0,rawBitmap.PixelWidth-1);
            int ry=Math.Clamp((int)Math.Floor((top-oy)*sy),0,rawBitmap.PixelHeight-1);
            int rw=Math.Clamp((int)Math.Ceiling(width*sx),1,rawBitmap.PixelWidth-rx);
            int rh=Math.Clamp((int)Math.Ceiling(height*sy),1,rawBitmap.PixelHeight-ry);
            foreground=new CroppedBitmap(rawBitmap,new Int32Rect(rx,ry,rw,rh));
        }
        else
        {
            foreground=new CroppedBitmap(bitmap,new Int32Rect(left,top,width,height));
        }
        foreground.Freeze();
        int outBytes=size*size*4;
        var outPixels=_scratch is {Length:var olen}&&olen>=outBytes?_scratch:_scratch=new byte[outBytes];
        if(!preservePlate){
            var naked=new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(naked,BitmapScalingMode.HighQuality);
            using(var dc=naked.RenderOpen()){
                double scale=size*.88/Math.Max(width,height);
                dc.DrawImage(foreground,new Rect((size-width*scale)/2,(size-height*scale)/2,width*scale,height*scale));
            }
            var normalized=new RenderTargetBitmap(size,size,96,96,PixelFormats.Pbgra32);normalized.Render(naked);
            // Flatten RenderTargetBitmap into a pure frozen pixel bitmap so MIL render-target/GPU surfaces
            // and upstream CroppedBitmap/raw HBITMAP chains are released immediately.
            normalized.CopyPixels(outPixels,size*4,0);
            var compact=BitmapSource.Create(size,size,96,96,PixelFormats.Pbgra32,null,outPixels,size*4);
            compact.Freeze();
            if(hiRes)return cache.NakedHiRes=compact;
            return cache.Naked=compact;
        }
        ImageSource icon=foreground;
        if(monochromeWhite){
            // Preserve alpha/antialiasing, remove only the white glyph's RGB.
            for(int p=0;p<byteCount;p+=4)for(int c=0;c<3;c++)pixels[p+c]=(byte)(pixels[p+3]-pixels[p+c]);
            var black=BitmapSource.Create(analyzeSize,analyzeSize,96,96,PixelFormats.Pbgra32,null,pixels,analyzeSize*4);
            icon=new CroppedBitmap(black,new Int32Rect(left,top,width,height)); icon.Freeze();
        }
        var output=new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(output,BitmapScalingMode.HighQuality);
        using(var dc=output.RenderOpen()){
            var outline=SquircleBorder.Outline(new Size(size,size),size*.24);
            dc.PushClip(outline);
            if(!regular){
                var face=monochromeWhite||!dark
                    ? new LinearGradientBrush(new GradientStopCollection{new(Colors.White,0),new(Color.FromRgb(245,245,248),.55),new(Colors.White,1)},new Point(0,0),new Point(0,1))
                    : new LinearGradientBrush(new GradientStopCollection{new(Color.FromRgb(25,25,28),0),new(Color.FromRgb(12,12,14),.55),new(Color.FromRgb(23,23,26),1)},new Point(0,0),new Point(0,1));
                dc.DrawGeometry(face,null,outline);
                double inset=size*.16,scale=Math.Min((size-2*inset)/width,(size-2*inset)/height);
                dc.DrawImage(icon,new Rect((size-width*scale)/2,(size-height*scale)/2,width*scale,height*scale));
                var rim=new LinearGradientBrush(new GradientStopCollection{new(Color.FromArgb(dark&&!monochromeWhite?(byte)110:(byte)220,255,255,255),0),new(Colors.Transparent,.12),new(Colors.Transparent,.88),new(Color.FromArgb(65,255,255,255),1)},new Point(0,0),new Point(0,1));
                dc.DrawGeometry(null,new Pen(rim,1.8),outline);
            }else dc.DrawImage(foreground,new Rect(0,0,size,size));
            dc.Pop();
        }
        var result=new RenderTargetBitmap(size,size,96,96,PixelFormats.Pbgra32);result.Render(output);
        result.CopyPixels(outPixels,size*4,0);
        var flat=BitmapSource.Create(size,size,96,96,PixelFormats.Pbgra32,null,outPixels,size*4);
        flat.Freeze();
        if(dark)cache.Dark=flat;else cache.Light=flat;return flat;
    }
}
