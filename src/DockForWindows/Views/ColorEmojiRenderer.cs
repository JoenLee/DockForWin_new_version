using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DockForWindows.Views;

/// <summary>
/// Renders native Windows color emojis (Segoe UI Emoji COLR/CPAL) via Direct2D + DirectWrite,
/// because WPF's built-in text pipeline draws color emoji glyphs in monochrome.
/// </summary>
internal static class ColorEmojiRenderer
{
    private const uint ClsCtxInprocServer = 1;
    private const uint WicBitmapCacheOnLoad = 2;
    private const uint DxgiFormatB8G8R8A8Unorm = 87;
    private const uint D2D1AlphaModePremultiplied = 1;
    private const uint D2D1DrawTextOptionsEnableColorFont = 4;
    private const uint DWriteFactoryTypeShared = 0;
    private const uint DWriteAlignmentCenter = 2;

    private static Guid ClsidWicImagingFactory = new("CACAF262-9370-4615-A13B-9F5539DA4C0A");
    private static Guid IidWicImagingFactory = new("EC5EC8A9-C395-4314-9C77-54D7A935FF70");
    private static Guid GuidWicPixelFormat32bppPbgra = new("6FDDC324-4E03-4BFE-B185-3D77768DC910");
    private static Guid IidD2D1Factory = new("06152247-6F50-465A-9245-118BFD3B6007");
    private static Guid IidDWriteFactory = new("B859EE5A-D838-4B5B-A2E8-1ADC7D93DB48");

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(ref Guid clsid, nint outer, uint clsContext, ref Guid iid, out nint instance);

    [DllImport("d2d1.dll")]
    private static extern int D2D1CreateFactory(uint factoryType, ref Guid riid, nint options, out nint factory);

    [DllImport("dwrite.dll")]
    private static extern int DWriteCreateFactory(uint factoryType, ref Guid iid, out nint factory);

    [StructLayout(LayoutKind.Sequential)]
    private struct D2D1PixelFormat { public uint Format, AlphaMode; }

    [StructLayout(LayoutKind.Sequential)]
    private struct D2D1RenderTargetProperties { public uint Type; public D2D1PixelFormat PixelFormat; public float DpiX, DpiY; public uint Usage, MinLevel; }

    [StructLayout(LayoutKind.Sequential)]
    private struct D2D1ColorF { public float R, G, B, A; }

    [StructLayout(LayoutKind.Sequential)]
    private struct D2D1RectF { public float Left, Top, Right, Bottom; }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int WicCreateBitmapDelegate(nint factory, uint width, uint height, ref Guid pixelFormat, uint option, out nint bitmap);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int WicCopyPixelsDelegate(nint bitmap, nint rect, uint stride, uint bufferSize, byte[] buffer);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int D2DCreateWicRenderTargetDelegate(nint factory, nint wicBitmap, ref D2D1RenderTargetProperties props, out nint renderTarget);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int D2DCreateSolidColorBrushDelegate(nint rt, ref D2D1ColorF color, nint brushProps, out nint brush);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void D2DDrawTextDelegate(nint rt, [MarshalAs(UnmanagedType.LPWStr)] string text, uint length, nint textFormat, ref D2D1RectF layoutRect, nint defaultFillBrush, uint options, uint measuringMode);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void D2DClearDelegate(nint rt, ref D2D1ColorF clearColor);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void D2DBeginDrawDelegate(nint rt);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int D2DEndDrawDelegate(nint rt, out ulong tag1, out ulong tag2);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int DWriteCreateTextFormatDelegate(nint factory, [MarshalAs(UnmanagedType.LPWStr)] string fontFamily, nint fontCollection, uint weight, uint style, uint stretch, float fontSize, [MarshalAs(UnmanagedType.LPWStr)] string locale, out nint textFormat);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int DWriteSetAlignmentDelegate(nint textFormat, uint alignment);

    private static T Method<T>(nint instance, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * nint.Size));

    private static readonly object Gate = new();
    private static readonly Dictionary<(string Emoji, int PixelSize), BitmapSource?> Cache = new();
    private static nint _wicFactory, _d2dFactory, _dwriteFactory;
    private static bool _initFailed;

    internal static void ClearCache()
    {
        lock (Gate) Cache.Clear();
    }

    internal static BitmapSource? Render(string emoji, int pixelSize = 36)
    {
        if (string.IsNullOrEmpty(emoji) || pixelSize <= 0) return null;
        int size = Math.Clamp(pixelSize, 16, 96);
        var key = (emoji, size);
        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var cached)) return cached;
            var rendered = RenderUncached(emoji, size);
            Cache[key] = rendered;
            return rendered;
        }
    }

    private static bool EnsureFactories()
    {
        if (_initFailed) return false;
        if (_wicFactory != 0 && _d2dFactory != 0 && _dwriteFactory != 0) return true;
        try
        {
            if (_wicFactory == 0 && CoCreateInstance(ref ClsidWicImagingFactory, 0, ClsCtxInprocServer, ref IidWicImagingFactory, out _wicFactory) < 0)
            { _initFailed = true; return false; }
            if (_d2dFactory == 0 && D2D1CreateFactory(0, ref IidD2D1Factory, 0, out _d2dFactory) < 0)
            { _initFailed = true; return false; }
            if (_dwriteFactory == 0 && DWriteCreateFactory(DWriteFactoryTypeShared, ref IidDWriteFactory, out _dwriteFactory) < 0)
            { _initFailed = true; return false; }
            return true;
        }
        catch
        {
            _initFailed = true;
            return false;
        }
    }

    private static BitmapSource? RenderUncached(string emoji, int size)
    {
        if (!EnsureFactories()) return null;
        nint wicBitmap = 0, renderTarget = 0, brush = 0, textFormat = 0;
        try
        {
            var createBitmap = Method<WicCreateBitmapDelegate>(_wicFactory, 17);
            if (createBitmap(_wicFactory, (uint)size, (uint)size, ref GuidWicPixelFormat32bppPbgra, WicBitmapCacheOnLoad, out wicBitmap) < 0 || wicBitmap == 0)
                return null;

            var props = new D2D1RenderTargetProperties
            {
                Type = 0,
                PixelFormat = new D2D1PixelFormat { Format = DxgiFormatB8G8R8A8Unorm, AlphaMode = D2D1AlphaModePremultiplied },
                DpiX = 96f,
                DpiY = 96f,
                Usage = 0,
                MinLevel = 0
            };
            var createRt = Method<D2DCreateWicRenderTargetDelegate>(_d2dFactory, 13);
            if (createRt(_d2dFactory, wicBitmap, ref props, out renderTarget) < 0 || renderTarget == 0)
                return null;

            var createTextFormat = Method<DWriteCreateTextFormatDelegate>(_dwriteFactory, 15);
            float fontSize = size * 0.78f;
            if (createTextFormat(_dwriteFactory, "Segoe UI Emoji", 0, 400, 0, 5, fontSize, "en-us", out textFormat) < 0 || textFormat == 0)
                return null;

            Method<DWriteSetAlignmentDelegate>(textFormat, 3)(textFormat, DWriteAlignmentCenter);
            Method<DWriteSetAlignmentDelegate>(textFormat, 4)(textFormat, DWriteAlignmentCenter);

            var fallbackColor = new D2D1ColorF { R = 0.25f, G = 0.25f, B = 0.28f, A = 1f };
            var createBrush = Method<D2DCreateSolidColorBrushDelegate>(renderTarget, 8);
            if (createBrush(renderTarget, ref fallbackColor, 0, out brush) < 0 || brush == 0)
                return null;

            Method<D2DBeginDrawDelegate>(renderTarget, 48)(renderTarget);
            var clear = new D2D1ColorF { R = 0f, G = 0f, B = 0f, A = 0f };
            Method<D2DClearDelegate>(renderTarget, 47)(renderTarget, ref clear);
            var rect = new D2D1RectF { Left = 0f, Top = 0f, Right = size, Bottom = size };
            Method<D2DDrawTextDelegate>(renderTarget, 27)(renderTarget, emoji, (uint)emoji.Length, textFormat, ref rect, brush, D2D1DrawTextOptionsEnableColorFont, 0);
            if (Method<D2DEndDrawDelegate>(renderTarget, 49)(renderTarget, out _, out _) < 0)
                return null;

            int stride = size * 4;
            var pixels = new byte[stride * size];
            var copyPixels = Method<WicCopyPixelsDelegate>(wicBitmap, 7);
            if (copyPixels(wicBitmap, 0, (uint)stride, (uint)pixels.Length, pixels) < 0)
                return null;

            var source = BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (brush != 0) Marshal.Release(brush);
            if (textFormat != 0) Marshal.Release(textFormat);
            if (renderTarget != 0) Marshal.Release(renderTarget);
            if (wicBitmap != 0) Marshal.Release(wicBitmap);
        }
    }

    internal static bool IsEmojiCluster(string cluster)
    {
        if (string.IsNullOrEmpty(cluster)) return false;
        if (cluster.IndexOf('\uFE0F') >= 0) return true;
        if (!Rune.TryGetRuneAt(cluster, 0, out var rune)) return false;
        int v = rune.Value;
        return (v >= 0x1F000 && v <= 0x1FAFF)
            || (v >= 0x2600 && v <= 0x27BF)
            || v == 0x2B50 || v == 0x2B55 || v == 0x23F0 || v == 0x23F3;
    }

    /// <summary>
    /// Populates a TextBlock's Inlines with normal text Runs and crisp full-color inline emoji Images.
    /// </summary>
    internal static TextBlock Apply(TextBlock block, string text)
    {
        block.Inlines.Clear();
        if (string.IsNullOrEmpty(text)) return block;

        double fontSize = block.FontSize > 0 ? block.FontSize : 13.5;
        double displaySize = Math.Round(fontSize * 1.18, 1);
        int renderPx = Math.Clamp((int)Math.Ceiling(displaySize * 2.5), 28, 64);

        var enumerator = StringInfo.GetTextElementEnumerator(text);
        var buffer = new StringBuilder();

        void FlushBuffer()
        {
            if (buffer.Length == 0) return;
            block.Inlines.Add(new Run(buffer.ToString()));
            buffer.Clear();
        }

        while (enumerator.MoveNext())
        {
            string cluster = enumerator.GetTextElement();
            if (IsEmojiCluster(cluster))
            {
                var bmp = Render(cluster, renderPx);
                if (bmp is not null)
                {
                    FlushBuffer();
                    var img = new Image
                    {
                        Source = bmp,
                        Width = displaySize,
                        Height = displaySize,
                        Margin = new Thickness(1, 0, 1, -Math.Round(fontSize * 0.14, 1)),
                        VerticalAlignment = VerticalAlignment.Center,
                        IsHitTestVisible = false
                    };
                    RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                    block.Inlines.Add(new InlineUIContainer(img) { BaselineAlignment = BaselineAlignment.Center });
                    continue;
                }
            }
            buffer.Append(cluster);
        }
        FlushBuffer();
        return block;
    }

    internal static TextBlock CreateText(string text, double fontSize = 13.5, FontWeight? weight = null, FontFamily? fontFamily = null, Thickness? margin = null, bool wrap = true)
    {
        var block = new TextBlock
        {
            FontSize = fontSize,
            FontWeight = weight ?? FontWeights.Normal,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            Margin = margin ?? new Thickness(0)
        };
        if (fontFamily is not null) block.FontFamily = fontFamily;
        return Apply(block, text);
    }
}
