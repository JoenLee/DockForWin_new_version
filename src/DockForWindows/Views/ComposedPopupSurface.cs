using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
namespace DockForWindows.Views;

// DWM per-pixel alpha path without a GPU readback for every frame.
internal static class ComposedPopupSurface
{
    [StructLayout(LayoutKind.Sequential)] private struct Margins { public int Left, Right, Top, Bottom; }
    [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(nint window, ref Margins margins);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(nint window, nint region, bool redraw);
    [DllImport("gdi32.dll")] private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] private static extern int CombineRgn(nint destination, nint source1, nint source2, int mode);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint handle);
    private const long WsExTransparent = 0x20L;
    private const int RgnOr = 2;
    private const int RgnDiff = 4;
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, ClickThroughState> ClickThroughStates = new();
    private sealed class ClickThroughState
    {
        public bool? Transparent;
        public bool HasRegion;
        public bool EmptyRegion;
        public Int32Rect VisibleBounds;
        public Int32Rect CursorHole;
        public Int32Rect ExtraBounds;
        public Int32Rect[]? MultiBounds;
    }

    internal static void SetClickThrough(Window? window, bool clickThrough)
    {
        if (window is null) return;
        var state = ClickThroughStates.GetOrCreateValue(window);
        if (state.Transparent == clickThrough) return;
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == 0) return;
        long style = (long)DockForWindows.Services.NativeMethods.GetWindowLongPtr(handle, -20);
        long updated = clickThrough ? (style | WsExTransparent) : (style & ~WsExTransparent);
        if (updated != style) SetWindowLongPtr(handle, -20, new nint(updated));
        state.Transparent = clickThrough;
    }

    // Win32 ignores WS_EX_TRANSPARENT / HTTRANSPARENT across processes on non-layered DWM windows.
    // SetWindowRgn enforces true kernel-level cross-process click-through outside the visible region.
    internal static void SetHitRegion(Window? window, bool empty, Int32Rect visibleBounds = default, Int32Rect cursorHole = default, Int32Rect extraBounds = default)
    {
        if (window is null) return;
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == 0) return;
        var state = ClickThroughStates.GetOrCreateValue(window);
        if (empty)
        {
            if (state.HasRegion && state.EmptyRegion) return;
            nint rgn = CreateRectRgn(0, 0, 0, 0);
            if (rgn == 0) return;
            if (SetWindowRgn(handle, rgn, true) == 0) { DeleteObject(rgn); return; }
            state.HasRegion = true;
            state.EmptyRegion = true;
            state.VisibleBounds = default;
            state.CursorHole = default;
            state.ExtraBounds = default;
            state.MultiBounds = null;
            return;
        }
        if (visibleBounds.Width <= 0 || visibleBounds.Height <= 0)
        {
            if (!state.HasRegion) return;
            SetWindowRgn(handle, 0, true);
            state.HasRegion = false;
            state.EmptyRegion = false;
            state.VisibleBounds = default;
            state.CursorHole = default;
            state.ExtraBounds = default;
            state.MultiBounds = null;
            return;
        }
        if (state.HasRegion && !state.EmptyRegion && state.MultiBounds is null && state.VisibleBounds == visibleBounds && state.CursorHole == cursorHole && state.ExtraBounds == extraBounds) return;
        nint region = CreateRectRgn(visibleBounds.X, visibleBounds.Y, visibleBounds.X + visibleBounds.Width, visibleBounds.Y + visibleBounds.Height);
        if (region == 0) return;
        if (extraBounds.Width > 0 && extraBounds.Height > 0)
        {
            nint extra = CreateRectRgn(extraBounds.X, extraBounds.Y, extraBounds.X + extraBounds.Width, extraBounds.Y + extraBounds.Height);
            if (extra != 0)
            {
                CombineRgn(region, region, extra, RgnOr);
                DeleteObject(extra);
            }
        }
        if (cursorHole.Width > 0 && cursorHole.Height > 0)
        {
            nint hole = CreateRectRgn(cursorHole.X, cursorHole.Y, cursorHole.X + cursorHole.Width, cursorHole.Y + cursorHole.Height);
            if (hole != 0)
            {
                CombineRgn(region, region, hole, RgnDiff);
                DeleteObject(hole);
            }
        }
        if (SetWindowRgn(handle, region, true) == 0) { DeleteObject(region); return; }
        state.HasRegion = true;
        state.EmptyRegion = false;
        state.VisibleBounds = visibleBounds;
        state.CursorHole = cursorHole;
        state.ExtraBounds = extraBounds;
        state.MultiBounds = null;
    }

    internal static void SetHitRegion(Window? window, bool empty, ReadOnlySpan<Int32Rect> visibleRects, Int32Rect cursorHole = default)
    {
        if (window is null) return;
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == 0) return;
        var state = ClickThroughStates.GetOrCreateValue(window);
        if (empty || visibleRects.Length == 0)
        {
            SetHitRegion(window, empty: true);
            return;
        }
        var prev = state.MultiBounds;
        bool same = state.HasRegion && !state.EmptyRegion && state.CursorHole == cursorHole &&
            prev is not null && prev.Length == visibleRects.Length;
        if (same)
        {
            for (int i = 0; i < visibleRects.Length; i++)
                if (prev![i] != visibleRects[i]) { same = false; break; }
            if (same) return;
        }
        nint region = 0;
        for (int i = 0; i < visibleRects.Length; i++)
        {
            var r = visibleRects[i];
            if (r.Width <= 0 || r.Height <= 0) continue;
            nint part = CreateRectRgn(r.X, r.Y, r.X + r.Width, r.Y + r.Height);
            if (part == 0) continue;
            if (region == 0) region = part;
            else
            {
                CombineRgn(region, region, part, RgnOr);
                DeleteObject(part);
            }
        }
        if (region == 0)
        {
            SetHitRegion(window, empty: true);
            return;
        }
        if (cursorHole.Width > 0 && cursorHole.Height > 0)
        {
            nint hole = CreateRectRgn(cursorHole.X, cursorHole.Y, cursorHole.X + cursorHole.Width, cursorHole.Y + cursorHole.Height);
            if (hole != 0)
            {
                CombineRgn(region, region, hole, RgnDiff);
                DeleteObject(hole);
            }
        }
        if (SetWindowRgn(handle, region, true) == 0) { DeleteObject(region); return; }
        state.HasRegion = true;
        state.EmptyRegion = false;
        state.VisibleBounds = default;
        state.ExtraBounds = default;
        state.CursorHole = cursorHole;
        var copy = new Int32Rect[visibleRects.Length];
        visibleRects.CopyTo(copy);
        state.MultiBounds = copy;
    }

    internal static bool ComposedTransparency { get; } =
        (RenderCapability.Tier >> 16) >= 2 && !SystemParameters.IsRemoteSession && RenderOptions.ProcessRenderMode != RenderMode.SoftwareOnly;

    internal static void Attach(Window window, DockSurface? surface)
    {
        if (!ComposedTransparency || window.ResizeMode != ResizeMode.NoResize) return;
        window.AllowsTransparency = false;
        window.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;
            var source = HwndSource.FromHwnd(handle);
            if (source?.CompositionTarget is not { } target) return;
            target.BackgroundColor = Colors.Transparent;
            var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            DwmExtendFrameIntoClientArea(handle, ref margins);
            int none = 1;
            DwmSetWindowAttribute(handle, 33, ref none, 4);
            int border = unchecked((int)0xFFFFFFFE);
            DwmSetWindowAttribute(handle, 34, ref border, 4);
            nint Hit(nint h, int message, nint w, nint l, ref bool handled)
            {
                if (message != 0x84 || handled) return 0;
                long packed = l.ToInt64();
                var screen = new Point((short)(packed & 0xFFFF), (short)((packed >> 16) & 0xFFFF));
                if (!Contains(window, surface, screen)) { handled = true; return -1; }
                return 0;
            }
            // Existing orb and resize hooks get first refusal.
            window.Dispatcher.BeginInvoke(DispatcherPriority.Send, () => { if (!source.IsDisposed) source.AddHook(Hit); });
        };
    }

    internal static bool Contains(Window window, DockSurface? surface, Point screen)
    {
        if (!window.IsHitTestVisible) return false;
        if (window is DockWindow { IsDockHidden: true }) return false;
        if (surface is { IsVisible: true, ActualWidth: > 0, ActualHeight: > 0 } && PresentationSource.FromVisual(surface) is not null)
        {
            var point = surface.PointFromScreen(screen);
            if (point.X >= 0 && point.Y >= 0 && point.X <= surface.ActualWidth && point.Y <= surface.ActualHeight)
            {
                var outline = surface.OutlineGeometry ?? DockSurface.CreateGeometry(surface.RenderSize, surface.Radius, 0, surface.CornerExponent);
                if (outline.FillContains(point)) return true;
            }
        }
        var local = window.PointFromScreen(screen);
        if (!new Rect(window.RenderSize).Contains(local)) return false;
        for (var hit = window.InputHitTest(local) as DependencyObject; hit is not null && hit != window; hit = hit is Visual ? VisualTreeHelper.GetParent(hit) : null)
            if (hit is ButtonBase or Thumb or Slider or TextBoxBase or DockTile or DockMusicPlayer) return true;
        return false;
    }
}
