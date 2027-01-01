using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DockForWindows.Services;

internal static class WindowSnapshotCache
{
    private const int MaxEntries = 5;
    private const int MaxEdgePixels = 220;
    private const long CaptureThrottleMs = 10000;

    private sealed record Entry(BitmapSource Image, double Aspect, long CapturedAt);
    private static readonly object Gate = new();
    private static readonly Dictionary<nint, Entry> Cache = new();
    private static readonly Dictionary<nint, long> LastAttempt = new();

    [DllImport("user32.dll")] private static extern bool PrintWindow(nint hwnd, nint hdcBlt, uint nFlags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out NativeMethods.WindowRect value, int size);

    internal static bool TryGet(nint hwnd, out BitmapSource? image, out double aspect)
    {
        lock (Gate)
        {
            if (Cache.TryGetValue(hwnd, out var entry))
            {
                image = entry.Image;
                aspect = entry.Aspect;
                return true;
            }
        }
        image = null;
        aspect = 0;
        return false;
    }

    internal static void QueueCapture(nint hwnd, bool force = false)
    {
        if (hwnd == 0 || !NativeMethods.IsWindow(hwnd) || NativeMethods.IsIconic(hwnd)) return;
        long now = Environment.TickCount64;
        lock (Gate)
        {
            if (!force && LastAttempt.TryGetValue(hwnd, out long last) && now - last < CaptureThrottleMs) return;
            LastAttempt[hwnd] = now;
        }
        _ = Task.Run(() => CaptureSync(hwnd));
    }

    internal static Task<BitmapSource?> CaptureAsync(nint hwnd) => Task.Run(() => CaptureSync(hwnd));

    internal static void TrimIdle()
    {
        lock (Gate)
        {
            if (Cache.Count > 0) Cache.Clear();
            if (LastAttempt.Count > 16) LastAttempt.Clear();
        }
    }

    internal static void Prune(IReadOnlyList<DockForWindows.Models.TrackedWindow> alive)
    {
        var live = new HashSet<nint>(alive.Select(w => w.Handle));
        lock (Gate)
        {
            foreach (var key in Cache.Keys.Where(k => !live.Contains(k)).ToArray())
                Cache.Remove(key);
            foreach (var key in LastAttempt.Keys.Where(k => !live.Contains(k)).ToArray())
                LastAttempt.Remove(key);
        }
    }

    private static BitmapSource? CaptureSync(nint hwnd)
    {
        try
        {
            if (hwnd == 0 || !NativeMethods.IsWindow(hwnd) || !NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd))
                return null;
            if (!NativeMethods.GetWindowRect(hwnd, out var bounds)) return null;
            int fullW = bounds.Right - bounds.Left, fullH = bounds.Bottom - bounds.Top;
            if (fullW < 64 || fullH < 64 || bounds.Left <= -16000 || bounds.Top <= -16000) return null;

            using var raw = new Bitmap(fullW, fullH, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            bool ok;
            using (var g = Graphics.FromImage(raw))
            {
                nint hdc = g.GetHdc();
                try { ok = PrintWindow(hwnd, hdc, 2) || PrintWindow(hwnd, hdc, 0); }
                finally { g.ReleaseHdc(hdc); }
            }
            if (!ok) return null;

            int cropX = 0, cropY = 0, cropW = fullW, cropH = fullH;
            if (DwmGetWindowAttribute(hwnd, 9, out var frame, Marshal.SizeOf<NativeMethods.WindowRect>()) >= 0)
            {
                int fx = Math.Clamp(frame.Left - bounds.Left, 0, fullW);
                int fy = Math.Clamp(frame.Top - bounds.Top, 0, fullH);
                int fr = Math.Clamp(frame.Right - bounds.Left, fx, fullW);
                int fb = Math.Clamp(frame.Bottom - bounds.Top, fy, fullH);
                if ((fr - fx) * 2 >= fullW && (fb - fy) * 2 >= fullH)
                {
                    cropX = fx; cropY = fy; cropW = fr - fx; cropH = fb - fy;
                }
            }

            double scale = Math.Min(1.0, (double)MaxEdgePixels / Math.Max(cropW, cropH));
            int tw = Math.Max(1, (int)Math.Round(cropW * scale));
            int th = Math.Max(1, (int)Math.Round(cropH * scale));

            using var thumb = new Bitmap(tw, th, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(thumb))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.CompositingQuality = CompositingQuality.HighSpeed;
                g.DrawImage(raw, new Rectangle(0, 0, tw, th), new Rectangle(cropX, cropY, cropW, cropH), GraphicsUnit.Pixel);
            }

            var data = thumb.LockBits(new Rectangle(0, 0, tw, th), ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            byte[] pixels;
            int stride = tw * 4;
            try
            {
                pixels = new byte[stride * th];
                for (int row = 0; row < th; row++)
                    Marshal.Copy(data.Scan0 + row * data.Stride, pixels, row * stride, stride);
            }
            finally
            {
                thumb.UnlockBits(data);
            }

            // Reject completely blank/black frames (e.g. protected or mid-minimize surfaces).
            if (!HasVisibleContent(pixels, tw, th)) return null;

            var source = BitmapSource.Create(tw, th, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
            source.Freeze();
            double aspect = (double)cropW / Math.Max(1, cropH);

            lock (Gate)
            {
                Cache[hwnd] = new Entry(source, aspect, Environment.TickCount64);
                while (Cache.Count > MaxEntries)
                {
                    var oldest = Cache.OrderBy(kv => kv.Value.CapturedAt).First().Key;
                    Cache.Remove(oldest);
                }
            }
            return source;
        }
        catch
        {
            return null;
        }
    }

    private static bool HasVisibleContent(byte[] pixels, int w, int h)
    {
        int stepX = Math.Max(1, w / 12), stepY = Math.Max(1, h / 12);
        int nonBlack = 0;
        for (int y = stepY / 2; y < h; y += stepY)
        {
            int row = y * w * 4;
            for (int x = stepX / 2; x < w; x += stepX)
            {
                int i = row + x * 4;
                if (pixels[i + 3] > 20 && (pixels[i] > 6 || pixels[i + 1] > 6 || pixels[i + 2] > 6))
                {
                    if (++nonBlack >= 4) return true;
                }
            }
        }
        return false;
    }
}
