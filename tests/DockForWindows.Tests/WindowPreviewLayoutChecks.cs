using System;
using DockForWindows.Services;
using DockForWindows.Views;

internal static class WindowPreviewLayoutChecks
{
    internal static int Run()
    {
        double portrait = WindowPreviewStack.ImageWidth(.75, 76);
        double standard = WindowPreviewStack.ImageWidth(1.4, 76);
        double wide = WindowPreviewStack.ImageWidth(2, 76);
        if (!(portrait < standard && standard < wide)) throw new Exception("Preview width must follow window aspect ratio.");
        if (WindowPreviewStack.ImageWidth(1.4, 48) >= standard) throw new Exception("Preview must shrink with available screen span.");
        var size = new System.Drawing.Size(1014, 707);
        var normal = WindowPreviewStack.ResolveSourceCrop(size,
            new NativeMethods.WindowRect { Left = 100, Top = 100, Right = 1114, Bottom = 807 },
            new NativeMethods.WindowRect { Left = 107, Top = 100, Right = 1107, Bottom = 800 }, false);
        if (normal.Left != 7 || normal.Top != 0 || normal.Right != 1007 || normal.Bottom != 700)
            throw new Exception("Normal extended-frame crop was not applied.");
        var minimized = WindowPreviewStack.ResolveSourceCrop(size,
            new NativeMethods.WindowRect { Left = -32000, Top = -32000, Right = -31840, Bottom = -31972 },
            new NativeMethods.WindowRect { Left = 100, Top = 100, Right = 1100, Bottom = 800 }, true);
        if (minimized.Left != 0 || minimized.Top != 0 || minimized.Right != size.Width || minimized.Bottom != size.Height)
            throw new Exception("Minimized window thumbnail must keep full source bounds.");
        var degenerate = WindowPreviewStack.ResolveSourceCrop(size,
            new NativeMethods.WindowRect { Left = 100, Top = 100, Right = 1114, Bottom = 807 },
            new NativeMethods.WindowRect { Left = 100, Top = 100, Right = 200, Bottom = 200 }, false);
        if (degenerate.Right != size.Width || degenerate.Bottom != size.Height)
            throw new Exception("Degenerate extended-frame crop must fall back to full thumbnail.");
        Console.WriteLine("PASS preview width follows visible window ratio, scales down at screen edges, and preserves valid thumbnail source crop");
        return 0;
    }
}
