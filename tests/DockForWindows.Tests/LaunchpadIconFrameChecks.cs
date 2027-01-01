using System;
using System.Windows;
using System.Windows.Media.Imaging;
using DockForWindows.Models;
using DockForWindows.Views;

internal static class LaunchpadIconFrameChecks
{
    internal static int Run()
    {
        const int size = 256;
        var pixels = new byte[size * size * 4];
        void Set(int x, int y, byte blue, byte green, byte red)
        { int p = (y * size + x) * 4; pixels[p] = blue; pixels[p + 1] = green; pixels[p + 2] = red; pixels[p + 3] = 255; }
        for (int p = 20; p <= 235; p++)
            for (int t = 0; t < 3; t++)
            {
                foreach (var (x, y) in new[] { (p, 20 + t), (p, 235 - t), (20 + t, p), (235 - t, p) })
                { int idx = (y * size + x) * 4; pixels[idx] = 50; pixels[idx + 1] = 50; pixels[idx + 2] = 50; pixels[idx + 3] = 55; }
            }
        for (int y = 105; y < 151; y++) for (int x = 105; x < 151; x++) Set(x, y, 0, 40, 235);
        var source = BitmapSource.Create(size, size, 96, 96, System.Windows.Media.PixelFormats.Pbgra32, null, pixels, size * 4);
        var result = (BitmapSource)IconPresentation.Normalize(source, ItemKind.Application, false)!;
        var frame = new byte[size * size * 4]; result.CopyPixels(frame, size * 4, 0);
        int left = size, right = -1;
        for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
            if (frame[(y * size + x) * 4 + 3] > 200) { left = Math.Min(left, x); right = Math.Max(right, x); }
        bool transparent = frame[(4 * size + 128) * 4 + 3] == 0;
        bool enlarged = right - left > 180;
        if (!transparent || !enlarged) throw new Exception($"Sparse icon frame must disappear and inner icon must scale up (span={right - left}).");
        Console.WriteLine("PASS faint icon frame removed and inner icon scaled to full size");
        return 0;
    }
}
