using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DockForWindows.Models;
using DockForWindows.Services;
using Forms = System.Windows.Forms;

namespace DockForWindows.Views;

/// <summary>
/// Multi-position Liquid Glass / Frosted notification stack supporting TopCenter and all four screen corners.
/// TopCenter keeps a sleek elongated bar sliding down from the top edge; corner notifications use a shorter,
/// plumper card sliding horizontally from the left/right edges with identical C2 spring deceleration and solid retract.
/// </summary>
internal sealed class NotificationBannerHost : IDisposable
{
    internal const double CardWidth = 464;
    internal const double CardHeight = 62;
    internal const double CardCornerRadius = 25.5;
    internal const double CardCornerExponent = 2.65;
    internal const double CornerCardWidth = 356;
    internal const double CornerCardHeight = 76;
    internal const double CornerCardCornerRadius = 26;
    internal const double LayerStepY = 8;
    internal const double ShadowPad = 28;
    internal const double TopMargin = 14;
    internal const double SideMargin = 14;
    internal const double HeaderHeight = 30;
    internal const double HeaderGap = 8;
    internal const double HeaderBand = HeaderHeight + HeaderGap;
    internal const double ExpandedGap = 10;
    internal const int MaxVisibleLayers = 3;
    internal const int MaxStackedCards = 5;
    internal const int MaxCardsPerApp = 5;
    internal const int MaxTotalStackedCards = 12;
    internal static readonly TimeSpan AutoStashTimeout = TimeSpan.FromMinutes(5);

    private sealed record StashedEntry(DockNotification Notification, ImageSource? AppIcon, int UnreadCount);

    private readonly DockWindow _owner;
    private readonly Action<DockNotification> _onActivate;
    private readonly Action<DockNotification> _onDismiss;
    private readonly List<StashedEntry> _stashed = new();
    private StackWindow? _window;
    private EdgePullTabWindow? _pullTab;
    private DockSettings? _lastSettings;
    private Palette? _lastPalette;
    private Forms.Screen? _lastScreen;
    private bool _disposed;

    internal NotificationBannerHost(DockWindow owner, Action<DockNotification> onActivate, Action<DockNotification> onDismiss)
    {
        _owner = owner;
        _onActivate = onActivate;
        _onDismiss = onDismiss;
    }

    internal static NotificationPosition NormalizePosition(NotificationPosition position)
        => position == NotificationPosition.TopCenter ? NotificationPosition.TopRight : position;

    internal static (double Width, double Height, double CornerRadius) GetCardMetrics(NotificationPosition position, NotificationBannerSize size = NotificationBannerSize.Medium)
    {
        position = NormalizePosition(position);
        return size switch
        {
            NotificationBannerSize.Small => (264, 56, 19.5),
            NotificationBannerSize.Medium => (304, 64, 22),
            _ => (CornerCardWidth, CornerCardHeight, CornerCardCornerRadius)
        };
    }

    internal static double GetVisualScale(NotificationPosition position, NotificationBannerSize size)
    {
        position = NormalizePosition(position);
        return size switch
        {
            NotificationBannerSize.Small => 0.78,
            NotificationBannerSize.Medium => 0.88,
            _ => 1.00
        };
    }

    internal static (double HeaderHeight, double HeaderGap, double ExpandedGap, double LayerStepY) GetStackMetrics(NotificationPosition position, NotificationBannerSize size)
    {
        double scale = GetVisualScale(position, size);
        double hh = Math.Round(HeaderHeight * Math.Clamp(scale, 0.84, 1.06));
        double hg = Math.Round(HeaderGap * Math.Clamp(scale, 0.85, 1.05));
        double eg = Math.Round(ExpandedGap * Math.Clamp(scale, 0.80, 1.08));
        double step = Math.Round(LayerStepY * Math.Clamp(scale, 0.85, 1.06));
        return (hh, hg, eg, step);
    }

    internal static bool IsBottomPosition(NotificationPosition position)
        => position is NotificationPosition.BottomLeft or NotificationPosition.BottomRight;

    internal static Point ComputeTopCenterWindowOrigin(Rect workAreaDip, double cardWidth = CardWidth, double topMargin = TopMargin)
        => new(workAreaDip.Left + (workAreaDip.Width - cardWidth) / 2, workAreaDip.Top + topMargin);

    internal static double ComputeDeckHeight(int cardCount, bool expanded, double cardHeight, double headerBand = HeaderBand, double expandedGap = ExpandedGap, double layerStepY = LayerStepY)
    {
        if (cardCount <= 1) return cardHeight + layerStepY * (MaxVisibleLayers - 1);
        if (expanded) return headerBand + cardCount * cardHeight + (cardCount - 1) * expandedGap;
        return headerBand + cardHeight + layerStepY * (MaxVisibleLayers - 1);
    }

    internal static (double OffsetY, double ScaleX, double ScaleY, double Opacity) ComputeCardLayout(
        int layerIndex, int totalCount, bool expanded, bool stackUpward, double cardHeight, double headerBand = HeaderBand, double expandedGap = ExpandedGap, double layerStepY = LayerStepY)
    {
        if (expanded && totalCount > 1)
        {
            double step = cardHeight + expandedGap;
            double offsetY = stackUpward ? -layerIndex * step : headerBand + layerIndex * step;
            return (offsetY, 1.0, 1.0, 1.0);
        }
        double baseTop = !stackUpward && totalCount > 1 ? headerBand : 0;
        double sign = stackUpward ? -1 : 1;
        return layerIndex switch
        {
            <= 0 => (baseTop, 1.0, 1.0, 1.0),
            1 => (baseTop + sign * layerStepY, 0.955, 0.97, 0.88),
            2 => (baseTop + sign * layerStepY * 2, 0.91, 0.94, 0.72),
            _ => (baseTop + sign * layerStepY * 2, 0.88, 0.91, 0.0)
        };
    }

    internal static string ResolveAppGroupKey(DockNotification notification)
    {
        string aumid = (notification.AppUserModelId ?? "").Trim();
        string app = (notification.AppDisplayName ?? "").Trim();
        string normAumid = aumid.ToLowerInvariant();
        string normApp = app.ToLowerInvariant();
        if (normAumid == "qq" || normAumid.Contains("tencent.qq", StringComparison.Ordinal) || normApp == "qq" || normApp == "tim")
            return "app:qq";
        if (normAumid.Contains("wechat", StringComparison.Ordinal) || normAumid.Contains("weixin", StringComparison.Ordinal) || normApp == "微信" || normApp == "wechat")
            return "app:wechat";
        if (normAumid.Contains("openai.codex", StringComparison.Ordinal) || normAumid.Contains("chatgpt", StringComparison.Ordinal) || normApp == "chatgpt")
            return "app:chatgpt";
        if (normAumid.Contains("antigravity", StringComparison.Ordinal) || normApp == "antigravity")
            return "app:antigravity";
        if (normAumid.Contains("msedge", StringComparison.Ordinal) || normApp.Contains("edge", StringComparison.Ordinal))
            return "app:edge";
        if (!string.IsNullOrEmpty(normAumid))
        {
            int bang = normAumid.IndexOf('!');
            string left = bang > 0 ? normAumid[..bang] : normAumid;
            int under = left.IndexOf('_');
            return "aumid:" + (under > 0 ? left[..under] : left);
        }
        return string.IsNullOrEmpty(normApp) ? "app:system" : "name:" + normApp;
    }

    internal static double ComputeGroupedDeckHeight(
        IReadOnlyList<int> groupSizes, bool expanded, double cardHeight, bool showHeader, double headerBand = HeaderBand, double expandedGap = ExpandedGap, double layerStepY = LayerStepY)
    {
        double header = showHeader ? headerBand : 0;
        if (groupSizes.Count == 0) return header + cardHeight;
        double groupGap = expanded ? expandedGap + 8 : expandedGap + 4;
        double total = header;
        for (int g = 0; g < groupSizes.Count; g++)
        {
            int count = Math.Max(1, groupSizes[g]);
            if (g > 0) total += groupGap;
            if (expanded)
            {
                total += count * cardHeight + (count - 1) * expandedGap;
            }
            else
            {
                int peekLayers = Math.Min(count - 1, MaxVisibleLayers - 1);
                total += cardHeight + peekLayers * layerStepY;
            }
        }
        return total;
    }

    internal static List<(double OffsetY, double ScaleX, double ScaleY, double Opacity, bool Interactive)> ComputeGroupedCardLayouts(
        IReadOnlyList<int> groupSizes, bool expanded, bool stackUpward, double cardHeight, bool showHeader, double headerBand = HeaderBand, double expandedGap = ExpandedGap, double layerStepY = LayerStepY)
    {
        var result = new List<(double, double, double, double, bool)>();
        if (groupSizes.Count == 0) return result;
        double groupGap = expanded ? expandedGap + 8 : expandedGap + 4;
        double cursor = !stackUpward && showHeader ? headerBand : 0;
        double sign = stackUpward ? -1 : 1;

        for (int g = 0; g < groupSizes.Count; g++)
        {
            int count = Math.Max(1, groupSizes[g]);
            if (expanded)
            {
                for (int i = 0; i < count; i++)
                {
                    double y = stackUpward ? -cursor : cursor;
                    result.Add((y, 1.0, 1.0, 1.0, true));
                    cursor += cardHeight + (i + 1 < count ? expandedGap : 0);
                }
                if (g + 1 < groupSizes.Count) cursor += groupGap;
            }
            else
            {
                double baseY = stackUpward ? -cursor : cursor;
                for (int i = 0; i < count; i++)
                {
                    var (dy, sx, sy, op) = i switch
                    {
                        <= 0 => (0.0, 1.0, 1.0, 1.0),
                        1 => (sign * layerStepY, 0.955, 0.97, 0.88),
                        2 => (sign * layerStepY * 2, 0.91, 0.94, 0.72),
                        _ => (sign * layerStepY * 2, 0.88, 0.91, 0.0)
                    };
                    result.Add((baseY + dy, sx, sy, op, i == 0));
                }
                int peekLayers = Math.Min(count - 1, MaxVisibleLayers - 1);
                cursor += cardHeight + peekLayers * layerStepY;
                if (g + 1 < groupSizes.Count) cursor += groupGap;
            }
        }
        return result;
    }

    internal static Point ComputeDeckOrigin(Rect workAreaDip, NotificationPosition position, double deckHeight = -1, NotificationBannerSize size = NotificationBannerSize.Medium, double bottomClearance = 0)
    {
        position = NormalizePosition(position);
        var (w, h, _) = GetCardMetrics(position, size);
        var (_, _, _, layerStepY) = GetStackMetrics(position, size);
        double resolvedDeckH = deckHeight > 0 ? deckHeight : h + layerStepY * (MaxVisibleLayers - 1);
        double x = position switch
        {
            NotificationPosition.TopLeft or NotificationPosition.BottomLeft => workAreaDip.Left + SideMargin,
            _ => workAreaDip.Right - SideMargin - w
        };
        double bottomMargin = Math.Max(TopMargin, bottomClearance);
        double y = IsBottomPosition(position)
            ? workAreaDip.Bottom - bottomMargin - resolvedDeckH
            : workAreaDip.Top + TopMargin;
        return new Point(x, y);
    }

    internal static (double OffsetY, double ScaleX, double ScaleY, double Opacity) ComputeLayerTransform(int layerIndex, bool stackUpward = false)
    {
        double sign = stackUpward ? -1 : 1;
        return layerIndex switch
        {
            <= 0 => (0, 1.0, 1.0, 1.0),
            1 => (sign * LayerStepY, 0.955, 0.97, 0.88),
            _ => (sign * LayerStepY * 2, 0.91, 0.94, 0.72)
        };
    }

    internal static Vector ComputeSlideOffset(double cardHeight = CardHeight)
        => new(0, -(cardHeight + TopMargin + 12));

    internal static Vector ComputeSlideOffset(NotificationPosition position, NotificationBannerSize size = NotificationBannerSize.Medium)
    {
        position = NormalizePosition(position);
        var (w, h, _) = GetCardMetrics(position, size);
        return position switch
        {
            NotificationPosition.TopLeft or NotificationPosition.BottomLeft => new(-(w + SideMargin + 12), 0),
            _ => new(w + SideMargin + 12, 0)
        };
    }

    internal static Vector ComputeExitOffset(NotificationPosition position, NotificationBannerSize size = NotificationBannerSize.Medium)
    {
        position = NormalizePosition(position);
        var (w, h, _) = GetCardMetrics(position, size);
        return position switch
        {
            NotificationPosition.TopLeft or NotificationPosition.BottomLeft => new(-(w + ShadowPad + 16), 0),
            _ => new(w + ShadowPad + 16, 0)
        };
    }

    internal static (string Heading, string Subtitle) FormatBannerCopy(DockNotification notification, bool showContent, int unreadCount)
    {
        string appName = string.IsNullOrWhiteSpace(notification.AppDisplayName)
            ? LocalizedText.Get("系统通知")
            : notification.AppDisplayName.Trim();
        if (!showContent)
        {
            string hidden = unreadCount > 1
                ? LocalizedText.Format($"收到 {unreadCount} 条新通知")
                : LocalizedText.Get("收到一条新通知");
            return (appName, hidden);
        }
        string title = string.IsNullOrWhiteSpace(notification.Title) ? appName : notification.Title.Trim();
        string body = (notification.Body ?? "").Trim();
        if (string.IsNullOrEmpty(body))
            body = string.Equals(title, appName, StringComparison.OrdinalIgnoreCase)
                ? LocalizedText.Get("收到一条新通知")
                : appName;
        return (title, body);
    }

    internal static bool IsLightInkForLuminance(double luminance, bool? previous)
    {
        if (previous is null) return luminance < .50;
        return previous.Value ? luminance < .53 : luminance < .47;
    }

    [ThreadStatic] private static byte[]? _rowSampleBuffer;

    internal static void SampleHorizontalLuminance(
        BitmapSource source,
        Rect backdropScreenBounds,
        Rect targetScreenRect,
        Span<double> output,
        Color glassTintColor,
        double glassDarkVeil,
        double frostFillAlpha,
        double frostFillLum)
    {
        int buckets = output.Length;
        if (buckets <= 0) return;
        if ((source.Format != PixelFormats.Bgra32 && source.Format != PixelFormats.Pbgra32 && source.Format != PixelFormats.Bgr32) ||
            backdropScreenBounds.Width <= 0 || backdropScreenBounds.Height <= 0 ||
            targetScreenRect.Width <= 0 || targetScreenRect.Height <= 0)
        {
            output.Fill(.5);
            return;
        }

        double sx = source.PixelWidth / backdropScreenBounds.Width;
        double sy = source.PixelHeight / backdropScreenBounds.Height;
        int left = Math.Clamp((int)Math.Floor((targetScreenRect.X - backdropScreenBounds.X) * sx), 0, source.PixelWidth - 1);
        int top = Math.Clamp((int)Math.Floor((targetScreenRect.Y - backdropScreenBounds.Y) * sy), 0, source.PixelHeight - 1);
        int right = Math.Clamp((int)Math.Ceiling((targetScreenRect.Right - backdropScreenBounds.X) * sx), left + 1, source.PixelWidth);
        int bottom = Math.Clamp((int)Math.Ceiling((targetScreenRect.Bottom - backdropScreenBounds.Y) * sy), top + 1, source.PixelHeight);
        int w = right - left, h = bottom - top;
        if (w <= 0 || h <= 0)
        {
            output.Fill(.5);
            return;
        }

        int stride = w * 4;
        int needed = stride * h;
        var buf = _rowSampleBuffer;
        if (buf is null || buf.Length < needed)
            buf = _rowSampleBuffer = new byte[Math.Max(needed, 4096)];
        source.CopyPixels(new Int32Rect(left, top, w, h), buf, stride, 0);

        bool hasAlpha = source.Format != PixelFormats.Bgr32;
        bool premul = source.Format == PixelFormats.Pbgra32;
        double tintAlpha = glassTintColor.A / 255d;
        double tintLum = (.2126 * glassTintColor.R + .7152 * glassTintColor.G + .0722 * glassTintColor.B) / 255d;
        double veilKeep = 1 - Math.Clamp(glassDarkVeil, 0, 1);
        double frostKeep = 1 - Math.Clamp(frostFillAlpha, 0, 1);

        for (int b = 0; b < buckets; b++)
        {
            int x0 = (int)(b * (double)w / buckets);
            int x1 = Math.Max(x0 + 1, (int)((b + 1) * (double)w / buckets));
            double sum = 0;
            int count = 0;
            for (int r = 0; r < 3; r++)
            {
                int py = Math.Clamp((int)((r + .5) * h / 3d), 0, h - 1);
                int rowOff = py * stride;
                for (int c = 0; c < 2; c++)
                {
                    int px = Math.Clamp(x0 + (int)((c + .5) * (x1 - x0) / 2d), 0, w - 1);
                    int idx = rowOff + px * 4;
                    double a = hasAlpha ? buf[idx + 3] / 255d : 1;
                    if (a <= .01) continue;
                    double inv = premul ? 1 / a : 1;
                    double l = (.2126 * buf[idx + 2] + .7152 * buf[idx + 1] + .0722 * buf[idx]) * inv / 255d;
                    sum += Math.Clamp(l, 0, 1);
                    count++;
                }
            }

            double lum = count > 0 ? sum / count : .5;
            if (tintAlpha > 0) lum = lum * (1 - tintAlpha) + tintLum * tintAlpha;
            if (glassDarkVeil > 0) lum *= veilKeep;
            if (frostFillAlpha > 0) lum = lum * frostKeep + frostFillLum * frostFillAlpha;
            output[b] = Math.Clamp(lum, 0, 1);
        }
    }

    internal event Action? LivePreviewClosed;
    internal bool IsLivePreviewActive => _window is { IsClosed: false, HasLivePreviewCard: true };

    internal static (DockSettings EffectiveSettings, Palette EffectivePalette, bool IsCustom, double ShadowOpacity, double WhiteTint) ResolveMaterial(DockSettings settings, Palette fallbackPalette)
    {
        var mat = settings.NotificationMaterial ?? new NotificationMaterialOptions();
        var resolved = mat.ResolveSettings(settings);
        if (mat.MaterialMode == NotificationMaterialMode.FollowDock)
            return (resolved, fallbackPalette, false, fallbackPalette.Dark ? .42 : .24, mat.WhiteTint);
        return (resolved, new Palette(resolved), true, mat.ShadowOpacity, mat.WhiteTint);
    }

    internal void Show(DockNotification notification, ImageSource? appIcon, int unreadCount, DockSettings settings, Palette palette, Forms.Screen screen)
    {
        if (_disposed || !settings.NotificationsEnabled || settings.NotificationDoNotDisturb) return;
        _lastSettings = settings.Copy();
        _lastPalette = palette;
        _lastScreen = screen;
        if (_window is not null && !_window.IsClosed && (_window.Position != NormalizePosition(settings.NotificationPosition) || _window.BannerSize != settings.NotificationSize))
            CloseStackOnly();
        bool restoringFromStash = _stashed.Count > 0;
        if (restoringFromStash) ClosePullTab();
        if (_window is null || _window.IsClosed)
        {
            var created = new StackWindow(this, _owner, settings, palette, screen);
            created.Closed += (_, _) => { if (ReferenceEquals(_window, created)) _window = null; };
            _window = created;
        }
        if (restoringFromStash)
        {
            var restored = _stashed.ToArray();
            _stashed.Clear();
            _window.RestoreBatch(restored, settings, palette, screen, animate: false);
        }
        _window.PushNotification(notification, appIcon, unreadCount, settings, palette, screen, persistent: false);
    }

    internal void ShowOrUpdateLivePreview(DockNotification notification, ImageSource? appIcon, DockSettings settings, Palette palette, Forms.Screen screen)
    {
        if (_disposed) return;
        if (_window is not null && !_window.IsClosed && _window.Position == NormalizePosition(settings.NotificationPosition) && _window.BannerSize == settings.NotificationSize && _window.HasLivePreviewCard)
        {
            _window.UpdateLivePreview(notification, settings, palette);
            return;
        }
        if (_window is not null && !_window.IsClosed && (_window.Position != NormalizePosition(settings.NotificationPosition) || _window.BannerSize != settings.NotificationSize))
            CloseStackOnly();
        if (_window is null || _window.IsClosed)
        {
            var created = new StackWindow(this, _owner, settings, palette, screen);
            created.Closed += (_, _) => { if (ReferenceEquals(_window, created)) _window = null; };
            _window = created;
        }
        _window.PushNotification(notification, appIcon, 1, settings, palette, screen, persistent: true);
    }

    internal void CloseLivePreview()
    {
        _window?.DismissLivePreviewCards();
    }

    private void CloseStackOnly()
    {
        var w = _window;
        _window = null;
        w?.CloseImmediate();
    }

    private void ClosePullTab()
    {
        var tab = _pullTab;
        _pullTab = null;
        tab?.CloseImmediate();
    }

    private void OnStashedToEdge(List<StashedEntry> entries, DockSettings settings, Palette palette, Forms.Screen screen)
    {
        if (_disposed || entries.Count == 0) return;
        _lastSettings = settings.Copy();
        _lastPalette = palette;
        _lastScreen = screen;
        _stashed.Clear();
        _stashed.AddRange(entries);
        ShowOrUpdatePullTab(settings, palette, screen);
    }

    private void ShowOrUpdatePullTab(DockSettings settings, Palette palette, Forms.Screen screen)
    {
        if (_disposed || _stashed.Count == 0 || !settings.NotificationsEnabled || settings.NotificationDoNotDisturb)
        {
            ClosePullTab();
            return;
        }
        if (_pullTab is null || _pullTab.IsClosed)
        {
            var tab = new EdgePullTabWindow(this, _owner, settings, palette, screen, _stashed.Count);
            tab.Closed += (_, _) => { if (ReferenceEquals(_pullTab, tab)) _pullTab = null; };
            _pullTab = tab;
            tab.ShowAnimated();
        }
        else
        {
            _pullTab.UpdateState(_stashed.Count, settings, palette, screen);
        }
    }

    internal void RestoreFromEdge()
    {
        if (_disposed || _stashed.Count == 0) { ClosePullTab(); return; }
        var settings = _lastSettings;
        var palette = _lastPalette;
        var screen = _lastScreen;
        ClosePullTab();
        if (settings is null || palette is null || screen is null) { _stashed.Clear(); return; }
        if (!settings.NotificationsEnabled || settings.NotificationDoNotDisturb) { _stashed.Clear(); return; }
        var restored = _stashed.ToArray();
        _stashed.Clear();
        if (_window is not null && !_window.IsClosed && (_window.Position != NormalizePosition(settings.NotificationPosition) || _window.BannerSize != settings.NotificationSize))
            CloseStackOnly();
        if (_window is null || _window.IsClosed)
        {
            var created = new StackWindow(this, _owner, settings, palette, screen);
            created.Closed += (_, _) => { if (ReferenceEquals(_window, created)) _window = null; };
            _window = created;
        }
        _window.RestoreBatch(restored, settings, palette, screen, animate: true);
    }

    internal void EnsureAboveDock()
    {
        if (_disposed) return;
        _window?.PromoteToTopmost();
        _pullTab?.PromoteToTopmost();
    }

    internal bool NeedsZOrderAbove(nint dockHandle, nint orbHandle)
    {
        if (_disposed) return false;
        return (_window is { IsClosed: false, IsVisible: true } && _window.IsBelowAny(dockHandle, orbHandle)) ||
               (_pullTab is { IsClosed: false, IsVisible: true } && _pullTab.IsBelowAny(dockHandle, orbHandle));
    }

    internal void RepositionForDock()
    {
        if (_disposed) return;
        _window?.RepositionForDock();
    }

    internal void DismissAll()
    {
        _stashed.Clear();
        ClosePullTab();
        CloseStackOnly();
    }

    internal void RefreshMaterial(DockSettings settings, Palette palette)
    {
        _lastSettings = settings.Copy();
        _lastPalette = palette;
        if (settings.NotificationDoNotDisturb || !settings.NotificationsEnabled)
        {
            if (_window is null || !_window.HasLivePreviewCard) DismissAll();
            else ClosePullTab();
            return;
        }
        if (_pullTab is not null && !_pullTab.IsClosed && _lastScreen is not null)
            _pullTab.UpdateState(_stashed.Count, settings, palette, _lastScreen);
        if (_window is null || _window.IsClosed) return;
        if (_window.Position != NormalizePosition(settings.NotificationPosition) || _window.BannerSize != settings.NotificationSize)
        {
            if (!_window.HasLivePreviewCard)
            {
                var carried = _window.ExportRealEntries();
                CloseStackOnly();
                if (carried.Count > 0 && _lastScreen is not null)
                {
                    var created = new StackWindow(this, _owner, settings, palette, _lastScreen);
                    created.Closed += (_, _) => { if (ReferenceEquals(_window, created)) _window = null; };
                    _window = created;
                    _window.RestoreBatch(carried.ToArray(), settings, palette, _lastScreen, animate: false);
                }
            }
            return;
        }
        _window.RefreshMaterial(settings, palette);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DismissAll();
    }

    private sealed class StackWindow : Window
    {
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        private static extern nint SetWindowLongPtr(nint window, int index, nint value);

        private readonly NotificationBannerHost _host;
        private readonly DockWindow _owner;
        private readonly DockPopupGlass _glass;
        private readonly Grid _deckHost;
        private readonly StackPanel _headerBar;
        private readonly DockSurface _stashSurface;
        private readonly DockSurface _expandSurface;
        private readonly DockSurface _clearSurface;
        private readonly Grid _stashPill;
        private readonly Grid _expandPill;
        private readonly Grid _clearPill;
        private readonly TextBlock _expandLabel;
        private readonly List<Action<Point>> _pillGlowUpdaters = new(3);
        private readonly RotateTransform _chevronRotate = new(0);
        private readonly SolidColorBrush _headerInk = new(Color.FromRgb(252, 253, 255));
        private readonly DispatcherTimer _shrinkTimer;
        private readonly DispatcherTimer _settleTimer;
        private readonly DispatcherTimer _autoStashTimer;
        private long _motionUntilTick;
        private int _backdropSyncCursor;
        private readonly double _cardW, _cardH;
        private readonly double _headerH, _headerGap, _headerBand, _expandedGap, _layerStepY;
        private readonly double _padLeft, _padRight, _padTop, _padBottom;
        private readonly List<BannerCard> _cards = new(); // ordered by app group recency, newest first within each app group
        private readonly List<BannerCard> _exitingCards = new();
        private DockSettings _settings;
        private Palette _palette;
        private Forms.Screen _screen;
        private double _deckHeight;
        private bool _expanded;
        private bool? _headerLightInk;
        private bool _closing;
        private bool _stashing;
        internal NotificationPosition Position { get; }
        internal NotificationBannerSize BannerSize { get; }
        internal bool IsClosed { get; private set; }

        internal StackWindow(NotificationBannerHost host, DockWindow owner, DockSettings settings, Palette palette, Forms.Screen screen)
        {
            _host = host;
            _owner = owner;
            _settings = settings.Copy();
            _palette = palette;
            _screen = screen;
            Position = NormalizePosition(_settings.NotificationPosition);
            BannerSize = _settings.NotificationSize;
            (_cardW, _cardH, _) = GetCardMetrics(Position, BannerSize);
            (_headerH, _headerGap, _expandedGap, _layerStepY) = GetStackMetrics(Position, BannerSize);
            _headerBand = _headerH + _headerGap;
            double cardW = _cardW, cardH = _cardH;
            double visualScale = GetVisualScale(Position, BannerSize);
            var (matSettings, matPalette, _, _, _) = ResolveMaterial(_settings, _palette);
            bool bottom = IsBottomPosition(Position);
            bool leftEdge = Position is NotificationPosition.TopLeft or NotificationPosition.BottomLeft;
            bool rightEdge = Position is NotificationPosition.TopRight or NotificationPosition.BottomRight;
            // Extra headroom lets the jelly bloom & overshoot move freely without clipping edges or shadow.
            _padLeft = rightEdge ? ShadowPad + 42 : leftEdge ? ShadowPad : ShadowPad + 28;
            _padRight = leftEdge ? ShadowPad + 42 : rightEdge ? ShadowPad : ShadowPad + 28;
            _padTop = bottom ? ShadowPad + 22 : ShadowPad;
            _padBottom = bottom ? ShadowPad : ShadowPad + (Position == NotificationPosition.TopCenter ? 28 : 22);
            _deckHeight = ComputeDeckHeight(1, expanded: false, cardH, _headerBand, _expandedGap, _layerStepY);

            Title = LocalizedText.Get("通知");
            FontFamily = DesignSystem.TextFont;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Width = cardW + _padLeft + _padRight;
            Height = _deckHeight + _padTop + _padBottom;

            // Reuse the desktop drawer's smooth AdaptiveFramePacing + SeedFromScreenOnStart capture pipeline,
            // with a short 45ms idle check so adaptive text contrast still reacts immediately to background shifts.
            _glass = new DockPopupGlass(this, matSettings.Copy(), matPalette)
            {
                AdaptiveFramePacing = true,
                IdleRefreshMs = 45,
                SeedFromScreenOnStart = true,
                BackdropScale = .5
            };
            _glass.Surface.Opacity = 0;
            _glass.Surface.IsHitTestVisible = false;
            _glass.BackdropUpdated += SyncBackdropToCards;
            _glass.FirstFrameReady += SyncBackdropToCards;

            // Match DesktopDrawerWindow: avoid UseLayoutRounding on the glass host so fractional motion never snaps by 1px.
            // Keep _deckHost full-window (Margin=0) so padded BannerCard roots fit strictly inside with zero WPF LayoutClip.
            var root = new Grid { ClipToBounds = false };
            root.Children.Add(_glass.Surface);
            _deckHost = new Grid
            {
                ClipToBounds = false,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            root.Children.Add(_deckHost);

            // Stacked notification top action pills: [ › ]  [ ⌄ 展开 / 更少内容 ]  [ × ]
            // Stash & clear buttons use exact circles (Radius=100, CornerExponent=2.0); expand pill uses G2 smooth-join full capsule (CornerExponent=1.5).
            _stashSurface = new DockSurface
            {
                IsHitTestVisible = false,
                ConstrainFrostToOutline = true,
                Radius = 100,
                FixedCornerRadius = 0,
                CornerExponent = 2.0,
                FusedOptics = false,
                SuppressSideHighlight = true,
                SkipAdaptiveTintSampling = true,
                ScreenAlignedBackdrop = true,
                AutoFollowLayout = false
            };
            _expandSurface = new DockSurface
            {
                IsHitTestVisible = false,
                ConstrainFrostToOutline = true,
                Radius = 100,
                FixedCornerRadius = 0,
                CornerExponent = 1.5,
                FusedOptics = false,
                SuppressSideHighlight = true,
                SkipAdaptiveTintSampling = true,
                ScreenAlignedBackdrop = true,
                AutoFollowLayout = false
            };
            _clearSurface = new DockSurface
            {
                IsHitTestVisible = false,
                ConstrainFrostToOutline = true,
                Radius = 100,
                FixedCornerRadius = 0,
                CornerExponent = 2.0,
                FusedOptics = false,
                SuppressSideHighlight = true,
                SkipAdaptiveTintSampling = true,
                ScreenAlignedBackdrop = true,
                AutoFollowLayout = false
            };

            _stashPill = new Grid
            {
                Width = _headerH,
                Height = _headerH,
                Margin = new Thickness(0, 0, _headerGap, 0),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = LocalizedText.Get("收起到侧边")
            };
            _stashPill.Children.Add(_stashSurface);
            _stashPill.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 1,0 L 6,5 L 1,10"),
                Stroke = _headerInk,
                StrokeThickness = 1.9,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Width = 7,
                Height = 10,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(1, 0, 0, 0),
                IsHitTestVisible = false
            });
            _stashPill.PreviewMouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                StashAllToEdge();
            };

            var chevron = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 0,1 L 5,6 L 10,1"),
                Stroke = _headerInk,
                StrokeThickness = 1.9,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Width = 10,
                Height = 7,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 1, 7, 0),
                RenderTransformOrigin = new Point(.5, .5),
                RenderTransform = _chevronRotate,
                IsHitTestVisible = false
            };
            double headerFont = Math.Round(12.5 * Math.Clamp(0.45 + 0.55 * visualScale, 0.86, 1.06), 1);
            double headerPadX = Math.Round(12 * Math.Clamp(visualScale, 0.84, 1.06));
            _expandLabel = new TextBlock
            {
                Text = LocalizedText.Get("展开"),
                Foreground = _headerInk,
                FontSize = headerFont,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            var expandContent = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(headerPadX, 0, headerPadX + 2, 0),
                IsHitTestVisible = false
            };
            expandContent.Children.Add(chevron);
            expandContent.Children.Add(_expandLabel);
            _expandPill = new Grid
            {
                Height = _headerH,
                MinWidth = Math.Round(76 * Math.Clamp(visualScale, 0.84, 1.06)),
                Margin = new Thickness(0, 0, _headerGap, 0),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand
            };
            _expandPill.Children.Add(_expandSurface);
            _expandPill.Children.Add(expandContent);
            _expandPill.PreviewMouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                ToggleExpanded();
            };

            _clearPill = new Grid
            {
                Width = _headerH,
                Height = _headerH,
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = LocalizedText.Get("清除全部通知")
            };
            _clearPill.Children.Add(_clearSurface);
            _clearPill.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 0,0 L 9,9 M 9,0 L 0,9"),
                Stroke = _headerInk,
                StrokeThickness = 1.9,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Width = 9,
                Height = 9,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            });
            _clearPill.PreviewMouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                ClearAllStackedCards();
            };

            _pillGlowUpdaters.Add(AttachPillHoverGlow(_stashPill, 2.0, radiusX: 34, radiusY: 24));
            _pillGlowUpdaters.Add(AttachPillHoverGlow(_expandPill, 1.5, radiusX: 54, radiusY: 26));
            _pillGlowUpdaters.Add(AttachPillHoverGlow(_clearPill, 2.0, radiusX: 34, radiusY: 24));

            _headerBar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = leftEdge ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(_padLeft, _padTop, _padRight, 0),
                Opacity = 0,
                IsHitTestVisible = false
            };
            _headerBar.Children.Add(_stashPill);
            _headerBar.Children.Add(_expandPill);
            _headerBar.Children.Add(_clearPill);
            Panel.SetZIndex(_headerBar, 200);
            _deckHost.Children.Add(_headerBar);
            ApplyHeaderMaterial();

            _shrinkTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(760) };
            _shrinkTimer.Tick += (_, _) =>
            {
                _shrinkTimer.Stop();
                if (_closing || IsClosed) return;
                ApplyDeckHeightNow(ComputeCurrentDeckHeight());
                _glass.SuspendCapture = false;
            };

            _settleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(720) };
            _settleTimer.Tick += (_, _) =>
            {
                _settleTimer.Stop();
                if (_closing || IsClosed) return;
                _motionUntilTick = 0;
                _glass.SuspendCapture = false;
                if (IsVisible && PresentationSource.FromVisual(_deckHost) is not null)
                {
                    var dpi = VisualTreeHelper.GetDpi(_deckHost);
                    for (int i = 0; i < _cards.Count; i++) _cards[i].SyncTransformBackdrop(dpi, forceExact: true);
                    SyncBackdropToCards(forceInkRefresh: true);
                }
            };

            _autoStashTimer = new DispatcherTimer { Interval = AutoStashTimeout };
            _autoStashTimer.Tick += (_, _) =>
            {
                _autoStashTimer.Stop();
                if (!_closing && !IsClosed && !_stashing && !IsMouseOver && HasRealCards)
                    StashAllToEdge();
            };

            MouseEnter += (_, _) => _autoStashTimer.Stop();
            MouseLeave += (_, _) => ResetAutoStashTimer();

            Content = root;

            CompositionTarget.Rendering += OnCompositionRendering;
            SourceInitialized += (_, _) =>
            {
                var handle = new WindowInteropHelper(this).Handle;
                long ex = (long)NativeMethods.GetWindowLongPtr(handle, -20);
                SetWindowLongPtr(handle, -20, new nint(ex | 0x08000000 | 0x80)); // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
                if (HwndSource.FromHwnd(handle) is { } src)
                    src.AddHook(NotificationHitTest);
            };
            Closed += (_, _) =>
            {
                _shrinkTimer.Stop();
                _settleTimer.Stop();
                _autoStashTimer.Stop();
                CompositionTarget.Rendering -= OnCompositionRendering;
                IsClosed = true;
                _cards.Clear();
                _exitingCards.Clear();
                _glass.Dispose();
            };

            PositionWindow();
        }

        private bool HasRealCards
        {
            get
            {
                for (int i = 0; i < _cards.Count; i++)
                    if (!_cards[i].IsPersistent) return true;
                return false;
            }
        }

        private bool ShowHeaderBar => HasRealCards;

        private void ResetAutoStashTimer()
        {
            _autoStashTimer.Stop();
            if (!_closing && !IsClosed && !_stashing && HasRealCards && !IsMouseOver)
                _autoStashTimer.Start();
        }

        private List<int> GetGroupSizes()
        {
            var sizes = new List<int>();
            int i = 0;
            while (i < _cards.Count)
            {
                string key = _cards[i].AppGroupKey;
                int count = 1;
                while (i + count < _cards.Count && string.Equals(_cards[i + count].AppGroupKey, key, StringComparison.Ordinal))
                    count++;
                sizes.Add(count);
                i += count;
            }
            return sizes;
        }

        private double ComputeCurrentDeckHeight()
            => ComputeGroupedDeckHeight(GetGroupSizes(), _expanded, _cardH, ShowHeaderBar, _headerBand, _expandedGap, _layerStepY);

        private static readonly RadialGradientBrush PillSpotlightBrush = CreateSpotlightBrush(42);
        private static readonly RadialGradientBrush CardSpotlightLightBackdropBrush = CreateSpotlightBrush(68);
        private static readonly RadialGradientBrush CardSpotlightDarkBackdropBrush = CreateSpotlightBrush(48);

        private static RadialGradientBrush CreateSpotlightBrush(byte peakAlpha)
        {
            // Multi-stop Gaussian-like falloff so the light reads as a soft ambient glass sheen with no visible circle edge.
            var b = new RadialGradientBrush
            {
                Center = new Point(.5, .5),
                GradientOrigin = new Point(.5, .5),
                RadiusX = .5,
                RadiusY = .5,
                GradientStops = new GradientStopCollection
                {
                    new(Color.FromArgb(peakAlpha, 255, 255, 255), 0.00),
                    new(Color.FromArgb((byte)Math.Round(peakAlpha * .68), 255, 255, 255), 0.24),
                    new(Color.FromArgb((byte)Math.Round(peakAlpha * .34), 255, 255, 255), 0.50),
                    new(Color.FromArgb((byte)Math.Round(peakAlpha * .10), 255, 255, 255), 0.76),
                    new(Color.FromArgb(0, 255, 255, 255), 1.00)
                }
            };
            b.Freeze();
            return b;
        }

        private static Action<Point> AttachPillHoverGlow(Grid pill, double exponent, double radiusX, double radiusY)
        {
            var translate = new TranslateTransform(-radiusX * 2, -radiusY * 2);
            var spot = new System.Windows.Shapes.Ellipse
            {
                Width = radiusX * 2,
                Height = radiusY * 2,
                Fill = PillSpotlightBrush,
                RenderTransform = translate,
                IsHitTestVisible = false
            };
            // Zero-sized Canvas never participates in parent Grid layout measure, preventing any resize feedback loop.
            var overlay = new Canvas
            {
                Width = 0,
                Height = 0,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                ClipToBounds = false,
                Opacity = 0,
                IsHitTestVisible = false
            };
            overlay.Children.Add(spot);
            pill.SizeChanged += (_, _) =>
            {
                if (pill.ActualWidth <= 0 || pill.ActualHeight <= 0) return;
                var outline = DockSurface.CreateBubbleGeometry(new Size(pill.ActualWidth, pill.ActualHeight), 100, 0, exponent, BubbleTailEdge.None, double.NaN);
                outline.Freeze();
                overlay.Clip = outline;
            };
            pill.Children.Insert(1, overlay);
            return screenCursor =>
            {
                if (pill.Visibility != Visibility.Visible || pill.ActualWidth <= 0 || pill.ActualHeight <= 0 || PresentationSource.FromVisual(pill) is null)
                {
                    if (overlay.Opacity > 0) overlay.Opacity = 0;
                    return;
                }
                var local = pill.PointFromScreen(screenCursor);
                bool inside = local.X >= 0 && local.X <= pill.ActualWidth && local.Y >= 0 && local.Y <= pill.ActualHeight;
                if (inside)
                {
                    translate.X = local.X - radiusX;
                    translate.Y = local.Y - radiusY;
                }
                double target = inside ? 1 : 0;
                double next = overlay.Opacity + (target - overlay.Opacity) * (inside ? .22 : .14);
                if (Math.Abs(target - next) < .008) next = target;
                if (overlay.Opacity != next) overlay.Opacity = next;
            };
        }

        private void ApplyHeaderMaterial()
        {
            ApplyGlassMaterial(_stashSurface, _settings, _palette, 0, 2.0);
            ApplyGlassMaterial(_expandSurface, _settings, _palette, 0, 1.5);
            ApplyGlassMaterial(_clearSurface, _settings, _palette, 0, 2.0);
        }

        private void ToggleExpanded()
        {
            if (_closing || IsClosed || _cards.Count <= 1) return;
            _expanded = !_expanded;
            ResetAutoStashTimer();
            bool animate = _settings.Animations && !_palette.ReducedMotion;
            if (animate)
            {
                _motionUntilTick = System.Diagnostics.Stopwatch.GetTimestamp() + (long)(System.Diagnostics.Stopwatch.Frequency * 0.72);
                _settleTimer.Stop();
                _settleTimer.Start();
            }
            if (!_expanded && animate)
            {
                // Full-height backdrop is already captured; pause recaptures until collapse finishes so no WritePixels or Window resize hitches mid-flight.
                _glass.SuspendCapture = true;
            }
            else
            {
                _glass.SuspendCapture = false;
            }
            UpdateDeckBoundsForState();
            if (_expanded) _glass.TriggerImmediateCapture();
            LayoutLayers(newFrontCard: null, animate: animate);
        }

        internal List<StashedEntry> ExportRealEntries()
        {
            var list = new List<StashedEntry>(_cards.Count);
            for (int i = 0; i < _cards.Count; i++)
                if (!_cards[i].IsPersistent)
                    list.Add(new StashedEntry(_cards[i].Notification, _cards[i].AppIcon, _cards[i].UnreadCount));
            return list;
        }

        private void StashAllToEdge()
        {
            if (_closing || IsClosed || _stashing) return;
            var entries = ExportRealEntries();
            if (entries.Count == 0) return;
            _stashing = true;
            _autoStashTimer.Stop();
            _expanded = false;
            bool animate = _settings.Animations && !_palette.ReducedMotion && IsVisible;
            _host.OnStashedToEdge(entries, _settings, _palette, _screen);

            var toRetract = new List<BannerCard>(_cards.Count);
            for (int i = _cards.Count - 1; i >= 0; i--)
            {
                if (_cards[i].IsPersistent) continue;
                toRetract.Add(_cards[i]);
                _cards.RemoveAt(i);
            }
            if (_cards.Count == 0)
            {
                _headerBar.IsHitTestVisible = false;
                ControlMotion.To(_headerBar, UIElement.OpacityProperty, 0, speed: 1.4, damping: .95);
            }
            for (int i = 0; i < toRetract.Count; i++)
            {
                var card = toRetract[i];
                card.SetInteractive(false);
                _exitingCards.Add(card);
                card.AnimateExit(animate, () =>
                {
                    _exitingCards.Remove(card);
                    _deckHost.Children.Remove(card.Root);
                    if (_cards.Count == 0 && _exitingCards.Count == 0 && !_closing && !IsClosed)
                    {
                        _closing = true;
                        try { Close(); } catch { }
                    }
                });
            }
            if (_cards.Count == 0 && NativeMethods.GetCursorPos(out var stashCursor))
                UpdateClickThroughAndHitRegion(true, stashCursor);
            if (_cards.Count > 0)
            {
                _stashing = false;
                UpdateDeckBoundsForState();
                LayoutLayers(newFrontCard: null, animate: animate);
            }
        }

        private void ClearAllStackedCards()
        {
            if (_closing || IsClosed) return;
            _autoStashTimer.Stop();
            _expanded = false;
            var snapshot = _cards.ToArray();
            for (int i = 0; i < snapshot.Length; i++)
                DismissCard(snapshot[i], userDismissed: true, userActivated: false);
        }

        private void UpdateDeckBoundsForState()
        {
            double needed = ComputeCurrentDeckHeight();
            if (needed >= _deckHeight - .5)
            {
                _shrinkTimer.Stop();
                ApplyDeckHeightNow(needed);
            }
            else
            {
                _shrinkTimer.Stop();
                _shrinkTimer.Start();
            }
        }

        private void ApplyDeckHeightNow(double targetDeckHeight)
        {
            if (Math.Abs(targetDeckHeight - _deckHeight) < .5) return;
            _deckHeight = targetDeckHeight;
            Height = _deckHeight + _padTop + _padBottom;
            PositionWindow();
        }

        private double ResolveMonitorDpi()
        {
            // Always resolve real monitor DPI BEFORE Show() using the live DockWindow or screen handle
            // so the notification never starts misaligned on 150%/175%/200% high-DPI displays.
            var selfHwnd = new WindowInteropHelper(this).Handle;
            if (selfHwnd != 0)
            {
                double d = NativeMethods.GetDpiForWindow(selfHwnd) / 96d;
                if (d >= .5) return d;
            }
            if (_owner.IsLoaded && PresentationSource.FromVisual(_owner) is not null)
            {
                double d = VisualTreeHelper.GetDpi(_owner).DpiScaleX;
                if (d >= .5) return d;
            }
            return 1.0;
        }

        private void PositionWindow()
        {
            double dpi = ResolveMonitorDpi();
            var area = _screen.WorkingArea;
            var workDip = new Rect(area.Left / dpi, area.Top / dpi, area.Width / dpi, area.Height / dpi);
            double bottomClearance = IsBottomPosition(Position) ? _owner.GetNotificationBottomClearanceDip(_screen) : 0;
            var origin = ComputeDeckOrigin(workDip, Position, _deckHeight, BannerSize, bottomClearance);
            Left = origin.X - _padLeft;
            Top = origin.Y - _padTop;
        }

        internal void RepositionForDock()
        {
            if (_closing || IsClosed || !IsVisible) return;
            if (!IsBottomPosition(Position)) return;
            double oldTop = Top;
            PositionWindow();
            if (Math.Abs(Top - oldTop) > .5)
            {
                _glass.TriggerImmediateCapture();
                SyncBackdropToCards(forceInkRefresh: true);
            }
        }

        internal void PromoteToTopmost()
        {
            if (_closing || IsClosed || !IsVisible) return;
            var handle = new WindowInteropHelper(this).Handle;
            if (handle != 0)
                NativeMethods.SetWindowPos(handle, new nint(-1), 0, 0, 0, 0, 0x0213);
        }

        internal bool IsBelowAny(nint dockHandle, nint orbHandle)
        {
            if (_closing || IsClosed || !IsVisible) return false;
            var self = new WindowInteropHelper(this).Handle;
            if (self == 0) return false;
            nint above = NativeMethods.GetWindow(self, 3);
            int limit = 24;
            while (above != 0 && limit-- > 0)
            {
                if ((dockHandle != 0 && above == dockHandle) || (orbHandle != 0 && above == orbHandle))
                    return true;
                above = NativeMethods.GetWindow(above, 3);
            }
            return false;
        }

        private void ShowWindowZeroFlash()
        {
            if (IsVisible) return;
            PositionWindow();
            double dpi = ResolveMonitorDpi();
            var physRect = new System.Drawing.Rectangle(
                (int)Math.Floor(Left * dpi),
                (int)Math.Floor(Top * dpi),
                Math.Max(1, (int)Math.Ceiling(Width * dpi)),
                Math.Max(1, (int)Math.Ceiling(Height * dpi)));
            _glass.SeedFromScreenSync(physRect, dpi);
            SyncBackdropToCards(forceInkRefresh: true);
            Show();
            PositionWindow();
            PromoteToTopmost();
            _glass.Start();
            if (NativeMethods.GetCursorPos(out var c)) UpdateClickThroughAndHitRegion(true, c);
            else UpdateClickThroughAndHitRegion(false, default);
        }

        private static bool PillContainsScreenPoint(Grid pill, Point screen)
        {
            if (pill.Visibility != Visibility.Visible || pill.ActualWidth <= 0 || pill.ActualHeight <= 0 || PresentationSource.FromVisual(pill) is null)
                return false;
            var local = pill.PointFromScreen(screen);
            return local.X >= 0 && local.X <= pill.ActualWidth && local.Y >= 0 && local.Y <= pill.ActualHeight;
        }

        private bool HitTestsInteractive(Point screen)
        {
            if (_closing || IsClosed || !IsVisible) return false;
            if (ShowHeaderBar && _headerBar.IsHitTestVisible && _headerBar.Opacity >= .05)
            {
                if (PillContainsScreenPoint(_stashPill, screen) ||
                    PillContainsScreenPoint(_expandPill, screen) ||
                    PillContainsScreenPoint(_clearPill, screen))
                    return true;
            }
            for (int i = 0; i < _cards.Count; i++)
                if (_cards[i].ContainsScreenPoint(screen))
                    return true;
            return false;
        }

        private nint NotificationHitTest(nint hwnd, int message, nint w, nint l, ref bool handled)
        {
            if (message != 0x84) return 0;
            long packed = l.ToInt64();
            var screen = new Point((short)(packed & 0xFFFF), (short)((packed >> 16) & 0xFFFF));
            handled = true;
            return HitTestsInteractive(screen) ? new nint(1) : new nint(-1);
        }

        private void UpdateClickThroughAndHitRegion(bool hasCursor, NativeMethods.Point rawCursor)
        {
            if (_closing || IsClosed || !IsVisible) return;
            var handle = new WindowInteropHelper(this).Handle;
            if (handle == 0 || !NativeMethods.GetWindowRect(handle, out var winRect)) return;
            int winW = Math.Max(0, winRect.Right - winRect.Left);
            int winH = Math.Max(0, winRect.Bottom - winRect.Top);
            if (winW == 0 || winH == 0) return;

            var screen = new Point(rawCursor.X, rawCursor.Y);
            bool overInteractive = hasCursor && HitTestsInteractive(screen);
            ComposedPopupSurface.SetClickThrough(this, !overInteractive);

            double dpi = Math.Max(.5, ResolveMonitorDpi());
            Span<Int32Rect> visibleRects = stackalloc Int32Rect[MaxTotalStackedCards + 8];
            int count = 0;
            // Keep the header pill region intact throughout its fade-out (e.g. during StashAllToEdge / ClearAll)
            // so the circular stash/clear buttons are never sliced flat on top by SetWindowRgn.
            if (_headerBar.Opacity >= .005 && _headerBar.ActualWidth > 0 && _headerBar.ActualHeight > 0 && PresentationSource.FromVisual(_headerBar) is not null)
            {
                var h1 = _headerBar.PointToScreen(new Point(0, 0));
                var h2 = _headerBar.PointToScreen(new Point(_headerBar.ActualWidth, _headerBar.ActualHeight));
                int pad = (int)Math.Ceiling(12 * dpi);
                int x1 = Math.Clamp((int)Math.Floor(h1.X - pad - winRect.Left), 0, winW);
                int y1 = Math.Clamp((int)Math.Floor(h1.Y - pad - winRect.Top), 0, winH);
                int x2 = Math.Clamp((int)Math.Ceiling(h2.X + pad - winRect.Left), x1, winW);
                int y2 = Math.Clamp((int)Math.Ceiling(h2.Y + pad - winRect.Top), y1, winH);
                if (x2 > x1 && y2 > y1) visibleRects[count++] = new Int32Rect(x1, y1, x2 - x1, y2 - y1);
            }
            for (int i = 0; i < _cards.Count && count < visibleRects.Length; i++)
            {
                var r = _cards[i].GetVisibleWindowRect(winRect, dpi);
                if (r.Width > 0 && r.Height > 0) visibleRects[count++] = r;
            }
            for (int i = 0; i < _exitingCards.Count && count < visibleRects.Length; i++)
            {
                var r = _exitingCards[i].GetVisibleWindowRect(winRect, dpi);
                if (r.Width > 0 && r.Height > 0) visibleRects[count++] = r;
            }
            Int32Rect cursorHole = default;
            if (!overInteractive && hasCursor)
            {
                int cx = rawCursor.X - winRect.Left;
                int cy = rawCursor.Y - winRect.Top;
                if (cx >= 0 && cx < winW && cy >= 0 && cy < winH)
                    cursorHole = new Int32Rect(cx - 2, cy - 2, 5, 5);
            }
            ComposedPopupSurface.SetHitRegion(this, count == 0, visibleRects[..count], cursorHole);
        }

        internal bool HasLivePreviewCard
        {
            get
            {
                for (int i = 0; i < _cards.Count; i++)
                    if (_cards[i].IsPersistent) return true;
                return false;
            }
        }

        private void InsertGroupedCard(BannerCard card)
        {
            if (card.IsPersistent)
            {
                _cards.Insert(0, card);
                return;
            }
            // Extract existing cards from the same app group, move this app group to the top (Group 0),
            // and place the new card at the front of its app group.
            var sameGroup = new List<BannerCard>();
            for (int i = _cards.Count - 1; i >= 0; i--)
            {
                if (!_cards[i].IsPersistent && string.Equals(_cards[i].AppGroupKey, card.AppGroupKey, StringComparison.Ordinal))
                {
                    sameGroup.Insert(0, _cards[i]);
                    _cards.RemoveAt(i);
                }
            }
            sameGroup.Insert(0, card);
            while (sameGroup.Count > MaxCardsPerApp)
            {
                var dropped = sameGroup[^1];
                sameGroup.RemoveAt(sameGroup.Count - 1);
                _deckHost.Children.Remove(dropped.Root);
            }
            int insertAt = 0;
            while (insertAt < _cards.Count && _cards[insertAt].IsPersistent) insertAt++;
            for (int i = sameGroup.Count - 1; i >= 0; i--)
                _cards.Insert(insertAt, sameGroup[i]);

            int realCount = 0;
            for (int i = 0; i < _cards.Count; i++) if (!_cards[i].IsPersistent) realCount++;
            while (realCount > MaxTotalStackedCards)
            {
                int removeIdx = -1;
                for (int i = _cards.Count - 1; i >= 0; i--)
                    if (!_cards[i].IsPersistent) { removeIdx = i; break; }
                if (removeIdx < 0) break;
                var oldest = _cards[removeIdx];
                _cards.RemoveAt(removeIdx);
                _deckHost.Children.Remove(oldest.Root);
                realCount--;
            }
        }

        internal void RestoreBatch(StashedEntry[] entries, DockSettings settings, Palette palette, Forms.Screen screen, bool animate)
        {
            if (_closing || IsClosed || entries.Length == 0) return;
            _stashing = false;
            _settings = settings.Copy();
            _palette = palette;
            _screen = screen;

            var added = new List<BannerCard>(entries.Length);
            for (int i = 0; i < entries.Length; i++)
            {
                var e = entries[i];
                var card = new BannerCard(this, Position, _padLeft, _padTop, _padRight, _padBottom, e.Notification, e.AppIcon, e.UnreadCount, _settings, _palette, persistent: false);
                _cards.Add(card);
                _deckHost.Children.Add(card.Root);
                added.Add(card);
            }

            UpdateDeckBoundsForState();
            PositionWindow();

            if (!IsVisible)
                ShowWindowZeroFlash();
            else
                PromoteToTopmost();

            SyncBackdropToCards(forceInkRefresh: true);
            LayoutLayers(newFrontCard: null, animate: animate && _settings.Animations && !_palette.ReducedMotion, enterAll: animate && _settings.Animations && !_palette.ReducedMotion);
            ResetAutoStashTimer();
        }

        internal void PushNotification(DockNotification notification, ImageSource? appIcon, int unreadCount, DockSettings settings, Palette palette, Forms.Screen screen, bool persistent)
        {
            if (_closing || IsClosed) return;
            _stashing = false;
            _settings = settings.Copy();
            _palette = palette;
            _screen = screen;

            bool animate = _settings.Animations && !_palette.ReducedMotion;

            var card = new BannerCard(this, Position, _padLeft, _padTop, _padRight, _padBottom, notification, appIcon, unreadCount, _settings, _palette, persistent);
            InsertGroupedCard(card);
            _deckHost.Children.Add(card.Root);

            UpdateDeckBoundsForState();
            PositionWindow();

            if (!IsVisible)
                ShowWindowZeroFlash();
            else
                PromoteToTopmost();

            SyncBackdropToCards(forceInkRefresh: true);
            LayoutLayers(newFrontCard: card, animate: animate);
            ResetAutoStashTimer();
        }

        internal void UpdateLivePreview(DockNotification notification, DockSettings settings, Palette palette)
        {
            if (_closing || IsClosed) return;
            _settings = settings.Copy();
            _palette = palette;
            var (matSettings, matPalette, _, _, _) = ResolveMaterial(_settings, _palette);
            _glass.UpdateMaterial(matSettings, matPalette);
            ApplyHeaderMaterial();
            for (int i = 0; i < _cards.Count; i++)
            {
                _cards[i].ApplyMaterial(_settings, _palette);
                if (_cards[i].IsPersistent)
                    _cards[i].UpdateCopy(notification, _settings.NotificationShowContent);
            }
            SyncBackdropToCards(forceInkRefresh: true);
        }

        internal void DismissLivePreviewCards()
        {
            if (_closing || IsClosed) return;
            for (int i = _cards.Count - 1; i >= 0; i--)
                if (_cards[i].IsPersistent)
                    DismissCard(_cards[i], userDismissed: false, userActivated: false);
        }

        internal void RefreshMaterial(DockSettings settings, Palette palette)
        {
            if (_closing || IsClosed) return;
            _settings = settings.Copy();
            _palette = palette;
            var (matSettings, matPalette, _, _, _) = ResolveMaterial(_settings, _palette);
            _glass.UpdateMaterial(matSettings, matPalette);
            ApplyHeaderMaterial();
            foreach (var card in _cards) card.ApplyMaterial(_settings, _palette);
            SyncBackdropToCards(forceInkRefresh: true);
        }

        private void LayoutLayers(BannerCard? newFrontCard, bool animate, bool enterAll = false)
        {
            bool stackUpward = IsBottomPosition(Position);
            var groupSizes = GetGroupSizes();
            bool hasExpandableStack = false;
            for (int g = 0; g < groupSizes.Count; g++)
                if (groupSizes[g] > 1) { hasExpandableStack = true; break; }
            if (!hasExpandableStack) _expanded = false;
            bool showHeader = ShowHeaderBar;
            _headerBar.IsHitTestVisible = showHeader;
            _expandPill.Visibility = hasExpandableStack ? Visibility.Visible : Visibility.Collapsed;
            _expandLabel.Text = _expanded ? LocalizedText.Get("更少内容") : LocalizedText.Get("展开");
            double targetAngle = stackUpward ? (_expanded ? 0 : 180) : (_expanded ? 180 : 0);
            if (animate)
            {
                ControlMotion.To(_headerBar, UIElement.OpacityProperty, showHeader ? 1 : 0, speed: 1.2, damping: .92);
                ControlMotion.To(_chevronRotate, RotateTransform.AngleProperty, targetAngle, speed: 1.2, damping: .86);
            }
            else
            {
                ControlMotion.Stop(_headerBar, UIElement.OpacityProperty, showHeader ? 1 : 0);
                ControlMotion.Stop(_chevronRotate, RotateTransform.AngleProperty, targetAngle);
            }

            var layouts = ComputeGroupedCardLayouts(groupSizes, _expanded, stackUpward, _cardH, showHeader, _headerBand, _expandedGap, _layerStepY);
            int idx = 0;
            for (int g = 0; g < groupSizes.Count; g++)
            {
                int count = groupSizes[g];
                for (int inGroup = 0; inGroup < count && idx < _cards.Count; inGroup++, idx++)
                {
                    var card = _cards[idx];
                    // Keep each group's front card on top of its own depth layers and earlier groups on top cleanly.
                    Panel.SetZIndex(card.Root, 150 - g * 10 - inGroup);
                    int badgeDisplay = (!_expanded && inGroup == 0) ? Math.Max(card.UnreadCount, count) : card.UnreadCount;
                    card.UpdateStackBadge(badgeDisplay);
                    var (y, sx, sy, op, interactive) = layouts[idx];
                    card.SetInteractive(interactive);
                    if (enterAll || ReferenceEquals(card, newFrontCard))
                    {
                        card.AnimateEnter(y, sx, sy, op, animate);
                    }
                    else
                    {
                        card.AnimateToLayer(y, sx, sy, op, animate);
                    }
                }
            }
        }

        internal void DismissCard(BannerCard card, bool userDismissed, bool userActivated)
        {
            if (!_cards.Remove(card)) return;
            if (card.IsPersistent && (userDismissed || userActivated))
                _host.LivePreviewClosed?.Invoke();
            if (userActivated) _host._onActivate(card.Notification);
            else if (userDismissed) _host._onDismiss(card.Notification);

            if (_cards.Count <= 1) _expanded = false;
            UpdateDeckBoundsForState();
            bool animate = _settings.Animations && !_palette.ReducedMotion && IsVisible;
            LayoutLayers(newFrontCard: null, animate: animate);
            ResetAutoStashTimer();

            _exitingCards.Add(card);
            card.AnimateExit(animate, () =>
            {
                _exitingCards.Remove(card);
                _deckHost.Children.Remove(card.Root);
                if (_cards.Count == 0 && _exitingCards.Count == 0 && !_closing && !IsClosed)
                {
                    _closing = true;
                    try { Close(); } catch { }
                }
            });
        }

        internal void CloseImmediate()
        {
            if (_closing || IsClosed) return;
            _closing = true;
            _shrinkTimer.Stop();
            _settleTimer.Stop();
            _autoStashTimer.Stop();
            _cards.Clear();
            _exitingCards.Clear();
            try { Close(); } catch { }
        }

        private long _lastSyncedGeneration = -1;

        private void OnCompositionRendering(object? sender, EventArgs e)
        {
            if (_closing || IsClosed || !IsVisible || (_cards.Count == 0 && _exitingCards.Count == 0) || PresentationSource.FromVisual(_deckHost) is null) return;
            var dpi = VisualTreeHelper.GetDpi(_deckHost);
            bool hasCursor = NativeMethods.GetCursorPos(out var rawCursor);
            var screenCursor = new Point(rawCursor.X, rawCursor.Y);
            if (ShowHeaderBar)
            {
                _stashSurface.SyncBackdropAlignment(dpi, .35);
                if (_expandPill.Visibility == Visibility.Visible) _expandSurface.SyncBackdropAlignment(dpi, .35);
                _clearSurface.SyncBackdropAlignment(dpi, .35);
                if (hasCursor)
                    for (int i = 0; i < _pillGlowUpdaters.Count; i++)
                        _pillGlowUpdaters[i](screenCursor);
            }

            // Keep every card's spring transform, scale, opacity, and spotlight at 100% native display refresh rate,
            // while pacing heavy multi-card BlurEffect + refraction re-alignment to at most 2-3 moving cards per VSync frame
            // so WPF D3D9 never stalls when 5-12 cards expand or collapse together.
            int count = _cards.Count;
            int budget = ControlMotion.RefreshRate >= 100 ? 2 : 3;
            int synced = 0;
            int start = count > 0 ? (_backdropSyncCursor % count) : 0;
            for (int step = 0; step < count; step++)
            {
                int idx = (start + step) % count;
                var card = _cards[idx];
                if (hasCursor) card.UpdatePointerSpotlight(screenCursor);
                if (synced < budget && card.NeedsBackdropSync(dpi))
                {
                    card.SyncTransformBackdrop(dpi);
                    synced++;
                    _backdropSyncCursor = (idx + 1) % count;
                }
            }
            for (int i = 0; i < _exitingCards.Count; i++)
                _exitingCards[i].SyncTransformBackdrop(dpi);
            UpdateClickThroughAndHitRegion(hasCursor, rawCursor);
        }

        private void SyncBackdropToCards() => SyncBackdropToCards(forceInkRefresh: false);

        private void SyncBackdropToCards(bool forceInkRefresh)
        {
            if (_closing || IsClosed) return;
            var backdrop = _glass.Surface.Backdrop;
            var bounds = _glass.Surface.BackdropScreenBounds;
            long generation = _glass.FrameGeneration;
            bool pixelsChanged = forceInkRefresh || generation != _lastSyncedGeneration;
            _lastSyncedGeneration = generation;
            bool inMotion = !forceInkRefresh && System.Diagnostics.Stopwatch.GetTimestamp() < _motionUntilTick;
            bool hasOrigin = IsLoaded && PresentationSource.FromVisual(_deckHost) is not null;
            Point deckOrigin = hasOrigin ? _deckHost.PointToScreen(new Point(_padLeft, _padTop)) : default;
            DpiScale dpi = hasOrigin ? VisualTreeHelper.GetDpi(_deckHost) : new DpiScale(1, 1);
            if (ShowHeaderBar)
                SyncHeaderBackdrop(backdrop, bounds, pixelsChanged && !inMotion, hasOrigin, deckOrigin, dpi);
            for (int i = 0; i < _cards.Count; i++)
                _cards[i].ApplyBackdrop(backdrop, bounds, pixelsChanged && !inMotion, hasOrigin, deckOrigin, dpi, _deckHeight, fallbackLight: _palette.Dark);
        }

        private void SyncHeaderBackdrop(ImageSource? backdrop, Rect screenBounds, bool pixelsChanged, bool hasOrigin, Point deckOrigin, DpiScale dpi)
        {
            if (backdrop is not null)
            {
                SyncPillSurface(_stashSurface, backdrop, screenBounds, dpi);
                if (_expandPill.Visibility == Visibility.Visible) SyncPillSurface(_expandSurface, backdrop, screenBounds, dpi);
                SyncPillSurface(_clearSurface, backdrop, screenBounds, dpi);
            }
            if (!pixelsChanged && _headerLightInk.HasValue) return;
            if (backdrop is BitmapSource bmp && !screenBounds.IsEmpty && hasOrigin && (_clearSurface.UseGlass || _clearSurface.UseFrosted))
            {
                Color tintColor = _clearSurface.UseGlass ? _clearSurface.GlassTintColor : Colors.Transparent;
                double darkVeil = _clearSurface.UseGlass && _clearSurface.Fill is SolidColorBrush vf && vf.Color.A > 0
                    ? _clearSurface.EffectiveGlassTint * _clearSurface.GlassOpacity
                    : 0;
                double frostAlpha = 0, frostLum = 0;
                if (_clearSurface.UseFrosted && _clearSurface.Fill is SolidColorBrush ff && ff.Color.A > 0)
                {
                    frostAlpha = ff.Color.A / 255d;
                    frostLum = (.2126 * ff.Color.R + .7152 * ff.Color.G + .0722 * ff.Color.B) / 255d;
                }
                Span<double> samples = stackalloc double[4];
                double headerW = Math.Min(180, _cardW);
                bool leftEdge = Position is NotificationPosition.TopLeft or NotificationPosition.BottomLeft;
                double headerOffsetX = leftEdge ? 0 : (_cardW - headerW) * dpi.DpiScaleX;
                var rect = new Rect(deckOrigin.X + headerOffsetX, deckOrigin.Y, headerW * dpi.DpiScaleX, _headerH * dpi.DpiScaleY);
                SampleHorizontalLuminance(bmp, screenBounds, rect, samples, tintColor, darkVeil, frostAlpha, frostLum);
                double avg = (samples[0] + samples[1] + samples[2] + samples[3]) / 4d;
                bool light = IsLightInkForLuminance(avg, _headerLightInk);
                _headerLightInk = light;
                Color target = light ? Color.FromRgb(252, 253, 255) : Color.FromRgb(18, 22, 30);
                if (_headerInk.Color != target) _headerInk.Color = target;
            }
            else
            {
                bool light = _palette.Dark && (_settings.NotificationMaterial?.WhiteTint ?? .38) < .28;
                _headerLightInk = light;
                Color target = light ? Color.FromRgb(252, 253, 255) : Color.FromRgb(18, 22, 30);
                if (_headerInk.Color != target) _headerInk.Color = target;
            }
        }

        private static void SyncPillSurface(DockSurface surface, ImageSource backdrop, Rect screenBounds, DpiScale dpi)
        {
            bool boundsChanged = surface.BackdropScreenBounds != screenBounds;
            if (boundsChanged) surface.BackdropScreenBounds = screenBounds;
            if (!ReferenceEquals(surface.Backdrop, backdrop)) surface.Backdrop = backdrop;
            else if (boundsChanged) surface.SyncBackdropAlignment(dpi);
        }

        private static double ApplyGlassMaterial(DockSurface surface, DockSettings settings, Palette palette, double cornerRadius, double cornerExponent)
        {
            var (matSettings, matPalette, isCustom, shadowOpacity, whiteTint) = ResolveMaterial(settings, palette);
            DockPopupGlass.ApplyMaterial(surface, matSettings, matPalette);
            if (cornerRadius <= 0)
            {
                surface.FixedCornerRadius = 0;
                surface.Radius = 100;
            }
            else
            {
                surface.FixedCornerRadius = cornerRadius;
            }
            surface.CornerExponent = cornerExponent;
            surface.StrokeWidth = 0;
            if (!isCustom) surface.GlassFrost = Math.Max(surface.GlassFrost, .32);
            if (surface.UseGlass)
            {
                surface.GlassTintColor = whiteTint > .005
                    ? Color.FromArgb((byte)Math.Round(Math.Clamp(whiteTint, 0, .75) * 255), 255, 255, 255)
                    : GlassTint.Resolve(matSettings);
            }
            else if (surface.UseFrosted && whiteTint > .005)
            {
                byte baseA = surface.Fill is SolidColorBrush sb ? sb.Color.A : (byte)110;
                byte a = (byte)Math.Clamp(Math.Round(Math.Max(baseA, whiteTint * 255)), 0, 225);
                var frostedWhite = new SolidColorBrush(Color.FromArgb(a, 248, 250, 255));
                frostedWhite.Freeze();
                surface.Fill = frostedWhite;
            }
            surface.Effect = null;
            surface.InvalidateVisual();
            return shadowOpacity;
        }

        internal sealed class BannerCard
        {
            private static readonly Color TitleLightColor = Color.FromRgb(252, 253, 255);
            private static readonly Color TitleDarkColor = Color.FromRgb(18, 22, 30);
            private static readonly Color BodyLightColor = Color.FromArgb(236, 246, 248, 255);
            private static readonly Color BodyDarkColor = Color.FromArgb(222, 26, 32, 42);
            private static readonly Color TimeLightColor = Color.FromArgb(204, 238, 242, 252);
            private static readonly Color TimeDarkColor = Color.FromArgb(178, 42, 50, 62);
            private static readonly Color CloseFillLight = Color.FromArgb(62, 255, 255, 255);
            private static readonly Color CloseFillDark = Color.FromArgb(34, 0, 0, 0);
            private static BitmapCache CreateShadowCache(double dpiScale)
            {
                var cache = new BitmapCache
                {
                    EnableClearType = false,
                    RenderAtScale = Math.Clamp(dpiScale, 1.0, 2.5),
                    SnapsToDevicePixels = false
                };
                cache.Freeze();
                return cache;
            }

            private readonly StackWindow _parent;
            private readonly NotificationPosition _position;
            private readonly double _cardWidth;
            private readonly double _cardHeight;
            private readonly double _cornerRadius;
            private readonly double _textStartX;
            private readonly bool _isCorner;
            internal DockNotification Notification { get; }
            internal string AppGroupKey { get; }
            internal ImageSource? AppIcon { get; }
            internal int UnreadCount { get; }
            internal Grid Root { get; }
            private readonly Grid _shadowHost;
            private readonly Grid _cardBody;
            private readonly DropShadowEffect _shadowEffect = new()
            {
                Color = Colors.Black,
                BlurRadius = 23,
                ShadowDepth = 6,
                Direction = 270,
                Opacity = .28,
                RenderingBias = RenderingBias.Quality
            };
            private readonly DockSurface _surface;
            private readonly Canvas _hoverGlowCanvas;
            private readonly System.Windows.Shapes.Ellipse _hoverSpot;
            private readonly TranslateTransform _hoverSpotTranslate = new(-360, -200);
            private readonly double _hoverSpotRadiusX;
            private readonly double _hoverSpotRadiusY;
            private readonly TranslateTransform _translate = new();
            private readonly ScaleTransform _scale = new(1, 1);
            private readonly SolidColorBrush _titleInk = new(TitleDarkColor);
            private readonly SolidColorBrush _bodyInk = new(BodyDarkColor);
            private readonly SolidColorBrush _timeInk = new(TimeDarkColor);
            private readonly SolidColorBrush _closeInk = new(TitleDarkColor);
            private readonly SolidColorBrush _closeFill = new(CloseFillDark);
            private bool? _isLightInk;
            private readonly Border _badgeBorder;
            private readonly TextBlock _badgeText;
            private readonly TextBlock _titleBlock;
            private readonly TextBlock _bodyBlock;
            private readonly TextBlock _timeLabel;
            private readonly Border _closeButton;
            private double _targetY;
            private bool _isInteractive = true;
            private bool _exiting;
            private readonly NotificationBannerSize _bannerSize;
            private readonly Int32Rect[] _recentRegionRects = new Int32Rect[4];
            private int _recentRegionCount;
            private int _recentRegionCursor;
            private Int32Rect _exitStartRegionRect;
            internal bool IsPersistent { get; }

            internal BannerCard(StackWindow parent, NotificationPosition position, double padLeft, double padTop, double padRight, double padBottom, DockNotification notification, ImageSource? appIcon, int unreadCount, DockSettings settings, Palette palette, bool persistent)
            {
                _parent = parent;
                _position = position;
                IsPersistent = persistent;
                AppGroupKey = ResolveAppGroupKey(notification);
                AppIcon = appIcon;
                UnreadCount = Math.Max(1, unreadCount);
                _isCorner = position != NotificationPosition.TopCenter;
                NotificationBannerSize bannerSize = settings.NotificationSize;
                _bannerSize = bannerSize;
                (_cardWidth, _cardHeight, _cornerRadius) = GetCardMetrics(position, bannerSize);
                double scale = GetVisualScale(position, bannerSize);
                double fontScale = 0.45 + 0.55 * scale;
                double iconAreaSize = Math.Round((_isCorner ? 46 : 42) * scale);
                double iconSize = Math.Round((_isCorner ? 42 : 38) * scale);
                double iconCorner = Math.Round((_isCorner ? 12 : 11) * scale, 1);
                double padX = Math.Round(14 * scale);
                double padRightX = Math.Round(18 * scale);
                double padY = Math.Round((_isCorner ? 10 : 8) * scale);
                double iconGap = Math.Round(12 * scale);
                _textStartX = padX + iconAreaSize + iconGap;

                Notification = notification;
                bool showContent = settings.NotificationShowContent;
                bool initialLight = palette.Dark && (settings.NotificationMaterial?.WhiteTint ?? .38) < .28;
                ApplyUniformInk(initialLight);

                var initSlide = ComputeSlideOffset(position, bannerSize);
                _translate.X = initSlide.X;
                _translate.Y = initSlide.Y;
                var transformGroup = new TransformGroup();
                transformGroup.Children.Add(_scale);
                transformGroup.Children.Add(_translate);

                const double cardPad = ShadowPad;
                bool bottomStack = IsBottomPosition(position);
                double totalW = _cardWidth + cardPad * 2;
                double totalH = _cardHeight + cardPad * 2;
                Root = new Grid
                {
                    Width = totalW,
                    Height = totalH,
                    Margin = new Thickness(padLeft - cardPad, padTop - cardPad, padRight - cardPad, padBottom - cardPad),
                    ClipToBounds = false,
                    Opacity = 0,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = bottomStack ? VerticalAlignment.Bottom : VerticalAlignment.Top,
                    RenderTransformOrigin = new Point(.5, bottomStack ? (_cardHeight + cardPad) / totalH : cardPad / totalH),
                    RenderTransform = transformGroup
                };

                // Dedicated sibling outer shadow strictly inside positive Root bounds [0..totalW, 0..totalH]:
                // Inset the black caster strictly inside the EvenOdd cutout so 0% solid black can ever leak at curved corners,
                // and cache only shadowCanvas at native monitor DPI while keeping _shadowHost's vector clip razor-sharp.
                var cardOutline = DockSurface.CreateBubbleGeometry(new Size(_cardWidth, _cardHeight), 0, 0, CardCornerExponent, BubbleTailEdge.None, double.NaN, fixedCornerRadius: _cornerRadius);
                var shiftedOutline = cardOutline.Clone();
                shiftedOutline.Transform = new TranslateTransform(cardPad, cardPad);
                shiftedOutline.Freeze();
                const double casterInset = 3.0;
                var casterOutline = DockSurface.CreateBubbleGeometry(
                    new Size(Math.Max(8, _cardWidth - casterInset * 2), Math.Max(8, _cardHeight - casterInset * 2)),
                    0, 0, CardCornerExponent, BubbleTailEdge.None, double.NaN,
                    fixedCornerRadius: Math.Max(4, _cornerRadius - casterInset));
                var shiftedCaster = casterOutline.Clone();
                shiftedCaster.Transform = new TranslateTransform(cardPad + casterInset, cardPad + casterInset);
                shiftedCaster.Freeze();
                var outerShadowClip = new GeometryGroup { FillRule = FillRule.EvenOdd };
                outerShadowClip.Children.Add(new RectangleGeometry(new Rect(0, 0, totalW, totalH)));
                outerShadowClip.Children.Add(shiftedOutline);
                outerShadowClip.Freeze();
                var shadowCanvas = new Grid
                {
                    Width = totalW,
                    Height = totalH,
                    Background = Brushes.Transparent,
                    IsHitTestVisible = false,
                    Effect = _shadowEffect,
                    CacheMode = CreateShadowCache(parent.ResolveMonitorDpi())
                };
                shadowCanvas.Children.Add(new System.Windows.Shapes.Path
                {
                    Data = shiftedCaster,
                    Fill = Brushes.Black,
                    Stretch = Stretch.None,
                    IsHitTestVisible = false
                });
                _shadowHost = new Grid
                {
                    Width = totalW,
                    Height = totalH,
                    ClipToBounds = false,
                    IsHitTestVisible = false,
                    Clip = outerShadowClip
                };
                _shadowHost.Children.Add(shadowCanvas);
                Root.Children.Add(_shadowHost);

                _cardBody = new Grid
                {
                    Width = _cardWidth,
                    Height = _cardHeight,
                    Margin = new Thickness(cardPad),
                    Background = Brushes.Transparent,
                    Cursor = Cursors.Hand
                };
                Root.Children.Add(_cardBody);

                _surface = new DockSurface
                {
                    IsHitTestVisible = false,
                    ConstrainFrostToOutline = true,
                    FixedCornerRadius = _cornerRadius,
                    CornerExponent = CardCornerExponent,
                    FusedOptics = false,
                    SuppressSideHighlight = true,
                    SkipAdaptiveTintSampling = true,
                    ScreenAlignedBackdrop = true,
                    AutoFollowLayout = false
                };
                ApplyMaterial(settings, palette);
                _cardBody.Children.Add(_surface);

                // VSync-tracked wide elliptical diffuse sheen clipped strictly to the card squircle (zero lag, no hard circular edge).
                _hoverSpotRadiusX = Math.Round(148 * Math.Clamp(scale, .82, 1.08));
                _hoverSpotRadiusY = Math.Round(72 * Math.Clamp(scale, .82, 1.08));
                _hoverSpot = new System.Windows.Shapes.Ellipse
                {
                    Width = _hoverSpotRadiusX * 2,
                    Height = _hoverSpotRadiusY * 2,
                    Fill = initialLight ? CardSpotlightDarkBackdropBrush : CardSpotlightLightBackdropBrush,
                    RenderTransform = _hoverSpotTranslate,
                    IsHitTestVisible = false
                };
                var frozenCardOutline = cardOutline.Clone();
                frozenCardOutline.Freeze();
                _hoverGlowCanvas = new Canvas
                {
                    Width = _cardWidth,
                    Height = _cardHeight,
                    Clip = frozenCardOutline,
                    Opacity = 0,
                    IsHitTestVisible = false
                };
                _hoverGlowCanvas.Children.Add(_hoverSpot);
                _cardBody.Children.Add(_hoverGlowCanvas);

                var content = new Grid
                {
                    Margin = new Thickness(padX, padY, padRightX, padY),
                    CacheMode = CreateShadowCache(parent.ResolveMonitorDpi())
                };
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                // Left icon + optional top-right white count pill when unreadCount > 1.
                var iconArea = new Grid
                {
                    Width = iconAreaSize,
                    Height = iconAreaSize,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, iconGap, 0)
                };
                var iconClip = new Border
                {
                    Width = iconSize,
                    Height = iconSize,
                    CornerRadius = new CornerRadius(iconCorner),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    ClipToBounds = true
                };
                var iconImage = new Image
                {
                    Source = appIcon ?? DecodeLogo(notification.AppLogoBytes) ?? CreateDefaultNotificationIcon(),
                    Width = iconSize,
                    Height = iconSize,
                    Stretch = Stretch.Uniform,
                    SnapsToDevicePixels = true
                };
                RenderOptions.SetBitmapScalingMode(iconImage, BitmapScalingMode.HighQuality);
                iconClip.Child = iconImage;
                iconArea.Children.Add(iconClip);

                double badgeH = Math.Round(19 * Math.Clamp(scale, 0.80, 1.06));
                _badgeText = new TextBlock
                {
                    Text = unreadCount > 99 ? "99+" : unreadCount.ToString(),
                    Foreground = DesignSystem.Brush(Color.FromRgb(28, 28, 30)),
                    FontSize = Math.Round(11.5 * Math.Clamp(fontScale, 0.84, 1.06), 1),
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, -.5, 0, 0)
                };
                _badgeBorder = new Border
                {
                    MinWidth = badgeH,
                    Height = badgeH,
                    Padding = new Thickness(Math.Round(5 * Math.Clamp(scale, 0.80, 1.06)), 0, Math.Round(5 * Math.Clamp(scale, 0.80, 1.06)), 0),
                    CornerRadius = new CornerRadius(badgeH / 2.0),
                    Background = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, -1, 0, 0),
                    Effect = new DropShadowEffect { BlurRadius = 5, ShadowDepth = 1, Direction = 270, Color = Colors.Black, Opacity = .24, RenderingBias = RenderingBias.Performance },
                    Visibility = unreadCount > 1 ? Visibility.Visible : Visibility.Collapsed,
                    Child = _badgeText
                };
                iconArea.Children.Add(_badgeBorder);
                content.Children.Add(iconArea);

                // Clean two-row typography matching the iOS 26 Liquid Glass reference.
                var (heading, subtitle) = FormatBannerCopy(notification, showContent, unreadCount);
                var textGrid = new Grid { VerticalAlignment = VerticalAlignment.Center };
                textGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                textGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var headerRow = new Grid();
                headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                _titleBlock = new TextBlock
                {
                    Text = heading,
                    Foreground = _titleInk,
                    FontSize = Math.Round(13.5 * fontScale, 1),
                    FontWeight = FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    TextWrapping = TextWrapping.NoWrap,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, Math.Round(10 * scale), 0)
                };
                headerRow.Children.Add(_titleBlock);

                _timeLabel = new TextBlock
                {
                    Text = LocalizedText.Get("刚刚"),
                    Foreground = _timeInk,
                    FontSize = Math.Round(12.0 * fontScale, 1),
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Right
                };
                Grid.SetColumn(_timeLabel, 1);
                headerRow.Children.Add(_timeLabel);
                textGrid.Children.Add(headerRow);

                double bodyLineH = Math.Round(17.5 * (0.42 + 0.58 * scale), 1);
                _bodyBlock = new TextBlock
                {
                    Text = subtitle,
                    Foreground = _bodyInk,
                    FontSize = Math.Round(12.5 * fontScale, 1),
                    Margin = new Thickness(0, _isCorner ? Math.Round(2.5 * scale, 1) : Math.Round(1.5 * scale, 1), 0, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    TextWrapping = _isCorner ? TextWrapping.Wrap : TextWrapping.NoWrap,
                    LineHeight = _isCorner ? bodyLineH : double.NaN,
                    MaxHeight = _isCorner ? bodyLineH * 2 + 1 : double.PositiveInfinity
                };
                Grid.SetRow(_bodyBlock, 1);
                textGrid.Children.Add(_bodyBlock);

                Grid.SetColumn(textGrid, 1);
                content.Children.Add(textGrid);
                _cardBody.Children.Add(content);

                // Keep circular close button concentric with the top-right squircle arc across all 3 size tiers.
                double closeSize = Math.Round(20 * Math.Clamp(scale, 0.84, 1.06));
                double closeInset = Math.Max(7, Math.Round((_cornerRadius - closeSize / 2.0) * 0.63));
                _closeButton = new Border
                {
                    Width = closeSize,
                    Height = closeSize,
                    CornerRadius = new CornerRadius(closeSize / 2.0),
                    Background = _closeFill,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, closeInset, closeInset, 0),
                    Opacity = 0,
                    IsHitTestVisible = false,
                    Cursor = Cursors.Hand,
                    ToolTip = LocalizedText.Get("关闭通知"),
                    Child = new System.Windows.Shapes.Path
                    {
                        Data = Geometry.Parse("M 0,0 L 7,7 M 7,0 L 0,7"),
                        Stroke = _closeInk,
                        StrokeThickness = 1.6,
                        StrokeStartLineCap = PenLineCap.Round,
                        StrokeEndLineCap = PenLineCap.Round,
                        Width = 7,
                        Height = 7,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        IsHitTestVisible = false
                    }
                };
                _closeButton.MouseLeftButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    _parent.DismissCard(this, userDismissed: true, userActivated: false);
                };
                _cardBody.Children.Add(_closeButton);

                _cardBody.MouseEnter += (_, _) =>
                {
                    if (!_isInteractive || _exiting) return;
                    _timeLabel.Opacity = 0;
                    _closeButton.Opacity = 1;
                    _closeButton.IsHitTestVisible = true;
                };
                _cardBody.MouseLeave += (_, _) =>
                {
                    _timeLabel.Opacity = 1;
                    _closeButton.Opacity = 0;
                    _closeButton.IsHitTestVisible = false;
                };
                _cardBody.MouseLeftButtonUp += (_, e) =>
                {
                    if (e.Handled || !_isInteractive || _exiting) return;
                    e.Handled = true;
                    _parent.DismissCard(this, userDismissed: false, userActivated: true);
                };
            }

            internal void UpdateStackBadge(int count)
            {
                if (count > 1)
                {
                    _badgeText.Text = count > 99 ? "99+" : count.ToString();
                    _badgeBorder.Visibility = Visibility.Visible;
                }
                else
                {
                    _badgeBorder.Visibility = Visibility.Collapsed;
                }
            }

            internal void UpdateCopy(DockNotification notification, bool showContent)
            {
                var (heading, subtitle) = FormatBannerCopy(notification, showContent, 1);
                _titleBlock.Text = heading;
                _bodyBlock.Text = subtitle;
            }

            internal void ApplyMaterial(DockSettings settings, Palette palette)
            {
                double shadowOpacity = ApplyGlassMaterial(_surface, settings, palette, _cornerRadius, CardCornerExponent);
                if (shadowOpacity <= .005)
                {
                    _shadowHost.Visibility = Visibility.Collapsed;
                }
                else
                {
                    _shadowEffect.Opacity = shadowOpacity;
                    _shadowHost.Visibility = Visibility.Visible;
                }
            }

            internal bool NeedsBackdropSync(DpiScale monitorDpi)
            {
                if (Root.Opacity < .02) return false;
                double sx = Math.Max(.1, _scale.ScaleX);
                double sy = Math.Max(.1, _scale.ScaleY);
                return _surface.NeedsBackdropSync(new DpiScale(monitorDpi.DpiScaleX * sx, monitorDpi.DpiScaleY * sy), .35);
            }

            internal void SyncTransformBackdrop(DpiScale monitorDpi, bool forceExact = false)
            {
                if (Root.Opacity < .02) return;
                double sx = Math.Max(.1, _scale.ScaleX);
                double sy = Math.Max(.1, _scale.ScaleY);
                _surface.SyncBackdropAlignment(new DpiScale(monitorDpi.DpiScaleX * sx, monitorDpi.DpiScaleY * sy), forceExact ? 0 : .35);
            }

            internal void ApplyBackdrop(ImageSource? backdrop, Rect screenBounds, bool pixelsChanged, bool hasOrigin, Point deckOrigin, DpiScale dpi, double deckHeight, bool fallbackLight)
            {
                if (backdrop is not null)
                {
                    bool boundsChanged = _surface.BackdropScreenBounds != screenBounds;
                    if (boundsChanged) _surface.BackdropScreenBounds = screenBounds;
                    if (!ReferenceEquals(_surface.Backdrop, backdrop))
                        _surface.Backdrop = backdrop;
                    else if (boundsChanged)
                        SyncTransformBackdrop(dpi);
                    else if (!pixelsChanged && _isLightInk.HasValue)
                        return;
                }
                if (!pixelsChanged && _isLightInk.HasValue) return;
                if (Root.Opacity < .02 && _isLightInk.HasValue) return;

                if (backdrop is BitmapSource bmp && !screenBounds.IsEmpty && hasOrigin && (_surface.UseGlass || _surface.UseFrosted))
                {
                    Color tintColor = _surface.UseGlass ? _surface.GlassTintColor : Colors.Transparent;
                    double darkVeil = _surface.UseGlass && _surface.Fill is SolidColorBrush vf && vf.Color.A > 0
                        ? _surface.EffectiveGlassTint * _surface.GlassOpacity
                        : 0;
                    double frostAlpha = 0, frostLum = 0;
                    if (_surface.UseFrosted && _surface.Fill is SolidColorBrush ff && ff.Color.A > 0)
                    {
                        frostAlpha = ff.Color.A / 255d;
                        frostLum = (.2126 * ff.Color.R + .7152 * ff.Color.G + .0722 * ff.Color.B) / 255d;
                    }

                    double cardTopDip = IsBottomPosition(_position) ? (deckHeight - _cardHeight) + _targetY : _targetY;
                    double cardX = deckOrigin.X;
                    double cardY = deckOrigin.Y + cardTopDip * dpi.DpiScaleY;

                    // Sample the entire text area as one unified luminance so all glyphs stay one consistent crisp color (never half-black/half-white).
                    Span<double> samples = stackalloc double[6];
                    var textRect = new Rect(cardX + _textStartX * dpi.DpiScaleX, cardY + 10 * dpi.DpiScaleY, (_cardWidth - _textStartX - 18) * dpi.DpiScaleX, (_cardHeight - 20) * dpi.DpiScaleY);
                    SampleHorizontalLuminance(bmp, screenBounds, textRect, samples, tintColor, darkVeil, frostAlpha, frostLum);
                    double sum = 0;
                    for (int i = 0; i < samples.Length; i++) sum += samples[i];
                    double avgLum = sum / samples.Length;
                    _surface.ObserveExternalLuminance(avgLum);
                    bool light = IsLightInkForLuminance(avgLum, _isLightInk);
                    ApplyUniformInk(light);
                }
                else
                {
                    ApplyUniformInk(fallbackLight);
                }
            }

            private void ApplyUniformInk(bool light)
            {
                _isLightInk = light;
                Color tc = light ? TitleLightColor : TitleDarkColor;
                Color bc = light ? BodyLightColor : BodyDarkColor;
                Color timeC = light ? TimeLightColor : TimeDarkColor;
                Color closeC = light ? TitleLightColor : TitleDarkColor;
                Color fillC = light ? CloseFillLight : CloseFillDark;
                if (_titleInk.Color != tc) _titleInk.Color = tc;
                if (_bodyInk.Color != bc) _bodyInk.Color = bc;
                if (_timeInk.Color != timeC) _timeInk.Color = timeC;
                if (_closeInk.Color != closeC) _closeInk.Color = closeC;
                if (_closeFill.Color != fillC) _closeFill.Color = fillC;
                if (_hoverSpot is not null)
                    _hoverSpot.Fill = light ? CardSpotlightDarkBackdropBrush : CardSpotlightLightBackdropBrush;
            }

            internal bool ContainsScreenPoint(Point screen)
            {
                if (!_isInteractive || _exiting || Root.Opacity < .05 || PresentationSource.FromVisual(_cardBody) is null)
                    return false;
                var local = _cardBody.PointFromScreen(screen);
                return local.X >= 0 && local.X <= _cardWidth && local.Y >= 0 && local.Y <= _cardHeight;
            }

            internal Int32Rect GetVisibleWindowRect(NativeMethods.WindowRect winRect, double dpi)
            {
                if (Root.Opacity < .02 || PresentationSource.FromVisual(_cardBody) is null) return default;
                int winW = Math.Max(0, winRect.Right - winRect.Left);
                int winH = Math.Max(0, winRect.Bottom - winRect.Top);
                if (winW == 0 || winH == 0) return default;
                var p1 = _cardBody.PointToScreen(new Point(0, 0));
                var p2 = _cardBody.PointToScreen(new Point(_cardWidth, _cardHeight));
                int pad = (int)Math.Ceiling(ShadowPad * dpi);
                int x1 = Math.Clamp((int)Math.Floor(Math.Min(p1.X, p2.X) - pad - winRect.Left), 0, winW);
                int y1 = Math.Clamp((int)Math.Floor(Math.Min(p1.Y, p2.Y) - pad - winRect.Top), 0, winH);
                int x2 = Math.Clamp((int)Math.Ceiling(Math.Max(p1.X, p2.X) + pad - winRect.Left), x1, winW);
                int y2 = Math.Clamp((int)Math.Ceiling(Math.Max(p1.Y, p2.Y) + pad - winRect.Top), y1, winH);
                var current = x2 > x1 && y2 > y1 ? new Int32Rect(x1, y1, x2 - x1, y2 - y1) : default;

                // SetWindowRgn takes effect synchronously in Win32 while WPF/DWM presents 1-2 frames behind.
                // Union the last 4 frames (and for exiting cards, keep the start-of-exit sweep intact)
                // so fast slide/stash animations never slice the trailing edge of a card mid-flight.
                if (current.Width > 0 && current.Height > 0)
                {
                    _recentRegionRects[_recentRegionCursor] = current;
                    _recentRegionCursor = (_recentRegionCursor + 1) % _recentRegionRects.Length;
                    if (_recentRegionCount < _recentRegionRects.Length) _recentRegionCount++;
                }

                int ux1 = winW, uy1 = winH, ux2 = 0, uy2 = 0;
                void Include(Int32Rect r)
                {
                    if (r.Width <= 0 || r.Height <= 0) return;
                    ux1 = Math.Min(ux1, Math.Clamp(r.X, 0, winW));
                    uy1 = Math.Min(uy1, Math.Clamp(r.Y, 0, winH));
                    ux2 = Math.Max(ux2, Math.Clamp(r.X + r.Width, 0, winW));
                    uy2 = Math.Max(uy2, Math.Clamp(r.Y + r.Height, 0, winH));
                }
                for (int i = 0; i < _recentRegionCount; i++) Include(_recentRegionRects[i]);
                if (_exiting) Include(_exitStartRegionRect);
                return ux2 > ux1 && uy2 > uy1 ? new Int32Rect(ux1, uy1, ux2 - ux1, uy2 - uy1) : default;
            }

            internal void UpdatePointerSpotlight(Point screenCursor)
            {
                if (!_isInteractive || _exiting || Root.Opacity < .05 || PresentationSource.FromVisual(_cardBody) is null)
                {
                    if (_hoverGlowCanvas.Opacity > 0) _hoverGlowCanvas.Opacity = 0;
                    return;
                }
                var local = _cardBody.PointFromScreen(screenCursor);
                bool inside = local.X >= 0 && local.X <= _cardWidth && local.Y >= 0 && local.Y <= _cardHeight;
                if (inside)
                {
                    _hoverSpotTranslate.X = local.X - _hoverSpotRadiusX;
                    _hoverSpotTranslate.Y = local.Y - _hoverSpotRadiusY;
                }
                double target = inside ? 1 : 0;
                double next = _hoverGlowCanvas.Opacity + (target - _hoverGlowCanvas.Opacity) * (inside ? .22 : .14);
                if (Math.Abs(target - next) < .008) next = target;
                if (_hoverGlowCanvas.Opacity != next) _hoverGlowCanvas.Opacity = next;
            }

            internal void SetInteractive(bool interactive)
            {
                _isInteractive = interactive;
                Root.IsHitTestVisible = interactive;
                _cardBody.IsHitTestVisible = interactive;
                if (!interactive)
                {
                    _hoverGlowCanvas.Opacity = 0;
                    _timeLabel.Opacity = 1;
                    _closeButton.Opacity = 0;
                    _closeButton.IsHitTestVisible = false;
                }
            }

            internal void AnimateEnter(double targetY, double targetSx, double targetSy, double targetOpacity, bool animate)
            {
                _targetY = targetY;
                var slideOffset = ComputeSlideOffset(_position, _bannerSize);
                double startX = slideOffset.X;
                double startY = targetY + slideOffset.Y;
                if (!animate)
                {
                    ControlMotion.Stop(_translate, TranslateTransform.XProperty, 0);
                    ControlMotion.Stop(_translate, TranslateTransform.YProperty, targetY);
                    ControlMotion.Stop(_scale, ScaleTransform.ScaleXProperty, targetSx);
                    ControlMotion.Stop(_scale, ScaleTransform.ScaleYProperty, targetSy);
                    Root.BeginAnimation(UIElement.OpacityProperty, null);
                    Root.Opacity = targetOpacity;
                    return;
                }
                // Balanced elastic jelly bloom: emerges compact & smaller on both axes, unfolds gracefully
                // with a ~7-8% overshoot ("duang~ duang~") and gentle axis stagger, then settles softly.
                if (Math.Abs(startX) > .01)
                {
                    ControlMotion.Stop(_translate, TranslateTransform.YProperty, targetY);
                    ControlMotion.To(_translate, TranslateTransform.XProperty, 0, from: startX, speed: .63, damping: .62, initialVelocity: Math.Sign(-startX) * .55 * Math.Abs(startX));
                    ControlMotion.To(_scale, ScaleTransform.ScaleXProperty, targetSx, from: .74, speed: .70, damping: .48, initialVelocity: .12);
                    ControlMotion.To(_scale, ScaleTransform.ScaleYProperty, targetSy, from: .68, speed: .66, damping: .50, initialVelocity: .29);
                }
                else
                {
                    ControlMotion.Stop(_translate, TranslateTransform.XProperty, 0);
                    ControlMotion.To(_translate, TranslateTransform.YProperty, targetY, from: startY, speed: .63, damping: .56, initialVelocity: 195);
                    ControlMotion.To(_scale, ScaleTransform.ScaleXProperty, targetSx, from: .66, speed: .66, damping: .50, initialVelocity: .29);
                    ControlMotion.To(_scale, ScaleTransform.ScaleYProperty, targetSy, from: .74, speed: .70, damping: .48, initialVelocity: .12);
                }
                var fadeEase = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4.5 };
                fadeEase.Freeze();
                var fade = new DoubleAnimation(0, targetOpacity, TimeSpan.FromMilliseconds(155)) { EasingFunction = fadeEase };
                if (ControlMotion.RefreshRate > 1) Timeline.SetDesiredFrameRate(fade, (int)Math.Ceiling(ControlMotion.RefreshRate));
                fade.Completed += (_, _) =>
                {
                    if (_exiting) return;
                    Root.BeginAnimation(UIElement.OpacityProperty, null);
                    Root.Opacity = targetOpacity;
                };
                Root.BeginAnimation(UIElement.OpacityProperty, fade);
            }

            internal void AnimateToLayer(double targetY, double targetSx, double targetSy, double targetOpacity, bool animate)
            {
                _targetY = targetY;
                if (!animate)
                {
                    ControlMotion.Stop(_translate, TranslateTransform.XProperty, 0);
                    ControlMotion.Stop(_translate, TranslateTransform.YProperty, targetY);
                    ControlMotion.Stop(_scale, ScaleTransform.ScaleXProperty, targetSx);
                    ControlMotion.Stop(_scale, ScaleTransform.ScaleYProperty, targetSy);
                    ControlMotion.Stop(Root, UIElement.OpacityProperty, targetOpacity);
                    return;
                }
                const double stackSpeed = .78;
                const double stackDamping = .78;
                ControlMotion.To(_translate, TranslateTransform.XProperty, 0, speed: stackSpeed, damping: stackDamping);
                ControlMotion.To(_translate, TranslateTransform.YProperty, targetY, speed: stackSpeed, damping: stackDamping);
                ControlMotion.To(_scale, ScaleTransform.ScaleXProperty, targetSx, speed: stackSpeed, damping: stackDamping);
                ControlMotion.To(_scale, ScaleTransform.ScaleYProperty, targetSy, speed: stackSpeed, damping: stackDamping);
                ControlMotion.To(Root, UIElement.OpacityProperty, targetOpacity, speed: stackSpeed, damping: .92);
            }

            internal void AnimateExit(bool animate, Action onDone)
            {
                _exiting = true;
                // Snapshot the card's full starting bounds in window coordinates so the entire retract sweep
                // remains unclipped by SetWindowRgn regardless of DWM swapchain latency.
                if (PresentationSource.FromVisual(_cardBody) is not null)
                {
                    var handle = new WindowInteropHelper(_parent).Handle;
                    if (handle != 0 && NativeMethods.GetWindowRect(handle, out var winRect))
                        _exitStartRegionRect = GetVisibleWindowRect(winRect, Math.Max(.5, _parent.ResolveMonitorDpi()));
                }
                Root.IsHitTestVisible = false;
                if (!animate)
                {
                    ControlMotion.Stop(_translate, TranslateTransform.XProperty, _translate.X);
                    ControlMotion.Stop(_translate, TranslateTransform.YProperty, _translate.Y);
                    ControlMotion.Stop(_scale, ScaleTransform.ScaleXProperty, _scale.ScaleX);
                    ControlMotion.Stop(_scale, ScaleTransform.ScaleYProperty, _scale.ScaleY);
                    ControlMotion.Stop(Root, UIElement.OpacityProperty, 0);
                    onDone();
                    return;
                }
                // Retract straight back out past the originating edge without fading out mid-air.
                var exitOffset = ComputeExitOffset(_position, _bannerSize);
                var dur = TimeSpan.FromMilliseconds(370);
                var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
                ease.Freeze();
                ControlMotion.Stop(_translate, TranslateTransform.XProperty, _translate.X);
                ControlMotion.Stop(_translate, TranslateTransform.YProperty, _translate.Y);
                ControlMotion.Stop(_scale, ScaleTransform.ScaleXProperty, _scale.ScaleX);
                ControlMotion.Stop(_scale, ScaleTransform.ScaleYProperty, _scale.ScaleY);
                ControlMotion.Stop(Root, UIElement.OpacityProperty, Root.Opacity);
                var sx = new DoubleAnimation(_scale.ScaleX, .96, dur) { EasingFunction = ease };
                var sy = new DoubleAnimation(_scale.ScaleY, .96, dur) { EasingFunction = ease };
                DoubleAnimation slide;
                DependencyProperty slideProp;
                if (Math.Abs(exitOffset.X) > .01)
                {
                    slide = new DoubleAnimation(_translate.X, exitOffset.X, dur) { EasingFunction = ease };
                    slideProp = TranslateTransform.XProperty;
                }
                else
                {
                    slide = new DoubleAnimation(_translate.Y, exitOffset.Y, dur) { EasingFunction = ease };
                    slideProp = TranslateTransform.YProperty;
                }
                if (ControlMotion.RefreshRate > 1)
                {
                    int fps = (int)Math.Ceiling(ControlMotion.RefreshRate);
                    Timeline.SetDesiredFrameRate(slide, fps);
                    Timeline.SetDesiredFrameRate(sx, fps);
                    Timeline.SetDesiredFrameRate(sy, fps);
                }
                slide.Completed += (_, _) => onDone();
                _translate.BeginAnimation(slideProp, slide);
                _scale.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
                _scale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
            }
        }

        private static ImageSource? DecodeLogo(byte[]? bytes)
        {
            if (bytes is not { Length: > 0 }) return null;
            try
            {
                using var ms = new MemoryStream(bytes);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 84;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch { return null; }
        }

        private static ImageSource CreateDefaultNotificationIcon()
        {
            var group = new DrawingGroup();
            using (var dc = group.Open())
            {
                var bg = new LinearGradientBrush(Color.FromRgb(64, 156, 255), Color.FromRgb(24, 108, 235), 90);
                bg.Freeze();
                dc.DrawRoundedRectangle(bg, null, new Rect(0, 0, 42, 42), 11, 11);
                var bell = Geometry.Parse("M 21,9.5 C 16.2,9.5 13.5,12.8 13.5,17.2 L 13.5,23.2 L 11.2,26.2 L 30.8,26.2 L 28.5,23.2 L 28.5,17.2 C 28.5,12.8 25.8,9.5 21,9.5 Z M 18.4,28.4 A 2.7,2.7 0 0 0 23.6,28.4 Z");
                bell.Freeze();
                dc.DrawGeometry(Brushes.White, null, bell);
            }
            var img = new DrawingImage(group);
            img.Freeze();
            return img;
        }
    }

    /// <summary>
    /// Sleek organic right-edge frosted pull-tab shown when notifications are stashed (after 5 minutes or clicking the stash circle).
    /// Clicking pulls all grouped notifications back out onto the desktop.
    /// </summary>
    private sealed class EdgePullTabWindow : Window
    {
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        private static extern nint SetWindowLongPtr(nint window, int index, nint value);

        private const double TabWidth = 18;
        private const double TabHeight = 104;
        private const double PadLeft = 18;
        private const double PadVert = 16;

        private readonly NotificationBannerHost _host;
        private readonly DockWindow _owner;
        private readonly DockPopupGlass _glass;
        private readonly DockSurface _surface;
        private readonly Grid _tabBody;
        private readonly SolidColorBrush _inkBrush = new(Color.FromRgb(118, 122, 130));
        private readonly TranslateTransform _slide = new(TabWidth + 6, 0);
        private readonly ScaleTransform _hoverScale = new(1, 1);
        private readonly TranslateTransform _chevronNudge = new(0, 0);
        private readonly DispatcherTimer _hitTestTimer;
        private readonly PathGeometry _earOutline;
        private DockSettings _settings;
        private Palette _palette;
        private Forms.Screen _screen;
        private bool? _lightInk;
        private bool _closing;
        internal bool IsClosed { get; private set; }

        internal EdgePullTabWindow(NotificationBannerHost host, DockWindow owner, DockSettings settings, Palette palette, Forms.Screen screen, int count)
        {
            _host = host;
            _owner = owner;
            _settings = settings.Copy();
            _palette = palette;
            _screen = screen;

            Title = LocalizedText.Get("拉出通知");
            FontFamily = DesignSystem.TextFont;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Width = TabWidth + PadLeft;
            Height = TabHeight + PadVert * 2;

            var (frostedSettings, frostedPalette, shadowOpacity, _) = ResolvePullTabMaterial();
            _glass = new DockPopupGlass(this, frostedSettings.Copy(), frostedPalette)
            {
                AdaptiveFramePacing = true,
                IdleRefreshMs = 240,
                SeedFromScreenOnStart = true,
                BackdropScale = .5
            };
            _glass.Surface.Opacity = 0;
            _glass.Surface.IsHitTestVisible = false;
            _glass.BackdropUpdated += SyncBackdrop;
            _glass.FirstFrameReady += SyncBackdrop;

            var earOutline = CreateRightEdgeTabGeometry(TabWidth, TabHeight);
            earOutline.Freeze();
            _earOutline = earOutline;

            var root = new Grid { ClipToBounds = false };
            root.Children.Add(_glass.Surface);

            var bodyTransforms = new TransformGroup();
            bodyTransforms.Children.Add(_hoverScale);
            bodyTransforms.Children.Add(_slide);

            _tabBody = new Grid
            {
                Width = TabWidth,
                Height = TabHeight,
                Margin = new Thickness(PadLeft, PadVert, 0, PadVert),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(1.0, 0.5),
                RenderTransform = bodyTransforms,
                Cursor = Cursors.Hand,
                ToolTip = count > 0 ? LocalizedText.Format($"拉出 {count} 条通知") : LocalizedText.Get("拉出通知")
            };

            // Clean outer-only drop shadow using EvenOdd cutout so the translucent ear interior stays crystal clear (never muddied).
            var shadowPadRect = new RectangleGeometry(new Rect(-PadLeft, -PadVert, TabWidth + PadLeft, TabHeight + PadVert * 2));
            var outerClip = new GeometryGroup { FillRule = FillRule.EvenOdd };
            outerClip.Children.Add(shadowPadRect);
            outerClip.Children.Add(earOutline);
            outerClip.Freeze();
            var shadowCaster = CreateRightEdgeTabGeometry(Math.Max(6, TabWidth - 2.5), Math.Max(40, TabHeight - 5));
            shadowCaster.Transform = new TranslateTransform(2.5, 2.5);
            shadowCaster.Freeze();
            var shadowHost = new Grid
            {
                Width = TabWidth,
                Height = TabHeight,
                ClipToBounds = false,
                IsHitTestVisible = false,
                Clip = outerClip
            };
            shadowHost.Children.Add(new System.Windows.Shapes.Path
            {
                Data = shadowCaster,
                Fill = Brushes.Black,
                IsHitTestVisible = false,
                Effect = new DropShadowEffect
                {
                    BlurRadius = 14,
                    ShadowDepth = 2,
                    Direction = 180,
                    Color = Colors.Black,
                    Opacity = Math.Clamp(shadowOpacity, .16, .34),
                    RenderingBias = RenderingBias.Quality
                }
            });
            _tabBody.Children.Add(shadowHost);

            _surface = new DockSurface
            {
                Width = TabWidth,
                Height = TabHeight,
                IsHitTestVisible = false,
                ConstrainFrostToOutline = true,
                Radius = 0,
                FixedCornerRadius = 0,
                Stroke = null,
                StrokeWidth = 0,
                FusedOptics = false,
                SuppressSideHighlight = true,
                SkipAdaptiveTintSampling = true,
                ScreenAlignedBackdrop = true,
                Clip = earOutline
            };
            ApplySurfaceMaterial();
            _tabBody.Children.Add(_surface);

            var chevron = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 5.5,0 L 0.5,8 L 5.5,16"),
                Stroke = _inkBrush,
                StrokeThickness = 2.1,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Width = 6,
                Height = 16,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2.5, 0, 0, 0),
                RenderTransform = _chevronNudge,
                IsHitTestVisible = false
            };
            _tabBody.Children.Add(chevron);

            // Dedicated non-zero-alpha hit-test silhouette matching the exact ear curve so both WPF and Win32
            // reliably receive hover, click, and left-pull drag gestures while staying 100% glued to the right screen edge.
            var hitTarget = new System.Windows.Shapes.Path
            {
                Data = earOutline,
                Fill = new SolidColorBrush(Color.FromArgb(1, 255, 255, 255)),
                IsHitTestVisible = true,
                Cursor = Cursors.Hand
            };
            _tabBody.Children.Add(hitTarget);

            bool dragging = false;
            double dragStartScreenX = 0;
            bool restoredDuringDrag = false;
            hitTarget.MouseEnter += (_, _) =>
            {
                if (_closing || IsClosed || dragging) return;
                // Anchor right edge strictly flush with screen border (ScaleX from right edge -> 0px gap!) + gentle chevron cue.
                ControlMotion.To(_hoverScale, ScaleTransform.ScaleXProperty, 1.12, speed: 1.4, damping: .82);
                ControlMotion.To(_chevronNudge, TranslateTransform.XProperty, -1.2, speed: 1.4, damping: .82);
            };
            hitTarget.MouseLeave += (_, _) =>
            {
                if (_closing || IsClosed || dragging) return;
                ControlMotion.To(_hoverScale, ScaleTransform.ScaleXProperty, 1.0, speed: 1.2, damping: .88);
                ControlMotion.To(_chevronNudge, TranslateTransform.XProperty, 0, speed: 1.2, damping: .88);
            };
            hitTarget.MouseLeftButtonDown += (_, e) =>
            {
                if (_closing || IsClosed) return;
                e.Handled = true;
                dragging = true;
                restoredDuringDrag = false;
                dragStartScreenX = PointToScreen(e.GetPosition(this)).X;
                hitTarget.CaptureMouse();
            };
            hitTarget.MouseMove += (_, e) =>
            {
                if (!dragging || _closing || IsClosed) return;
                double dx = PointToScreen(e.GetPosition(this)).X - dragStartScreenX;
                double pull = Math.Clamp(-dx, 0, 14);
                ControlMotion.Stop(_hoverScale, ScaleTransform.ScaleXProperty, 1.12 + pull / TabWidth * .65);
                if (dx <= -10)
                {
                    dragging = false;
                    restoredDuringDrag = true;
                    if (hitTarget.IsMouseCaptured) hitTarget.ReleaseMouseCapture();
                    _host.RestoreFromEdge();
                }
            };
            hitTarget.MouseLeftButtonUp += (_, e) =>
            {
                if (_closing || IsClosed) return;
                e.Handled = true;
                bool wasDragging = dragging;
                dragging = false;
                if (hitTarget.IsMouseCaptured) hitTarget.ReleaseMouseCapture();
                if (!restoredDuringDrag && wasDragging)
                    _host.RestoreFromEdge();
            };
            hitTarget.LostMouseCapture += (_, _) =>
            {
                dragging = false;
                if (!_closing && !IsClosed && !hitTarget.IsMouseOver)
                {
                    ControlMotion.To(_hoverScale, ScaleTransform.ScaleXProperty, 1.0, speed: 1.2, damping: .88);
                    ControlMotion.To(_chevronNudge, TranslateTransform.XProperty, 0, speed: 1.2, damping: .88);
                }
            };

            root.Children.Add(_tabBody);
            Content = root;

            _hitTestTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
            _hitTestTimer.Tick += (_, _) => UpdateTabClickThrough();

            SourceInitialized += (_, _) =>
            {
                var handle = new WindowInteropHelper(this).Handle;
                long ex = (long)NativeMethods.GetWindowLongPtr(handle, -20);
                SetWindowLongPtr(handle, -20, new nint(ex | 0x08000000 | 0x80));
                if (HwndSource.FromHwnd(handle) is { } src)
                    src.AddHook(TabHitTest);
            };
            Closed += (_, _) =>
            {
                _hitTestTimer.Stop();
                IsClosed = true;
                _glass.Dispose();
            };

            PositionTab();
        }

        private bool TabContainsScreenPoint(Point screen)
        {
            if (_closing || IsClosed || !IsVisible || PresentationSource.FromVisual(_tabBody) is null) return false;
            var local = _tabBody.PointFromScreen(screen);
            return local.X >= 0 && local.X <= TabWidth && local.Y >= 0 && local.Y <= TabHeight && _earOutline.FillContains(local);
        }

        private nint TabHitTest(nint hwnd, int message, nint w, nint l, ref bool handled)
        {
            if (message != 0x84) return 0;
            long packed = l.ToInt64();
            var screen = new Point((short)(packed & 0xFFFF), (short)((packed >> 16) & 0xFFFF));
            handled = true;
            return TabContainsScreenPoint(screen) ? new nint(1) : new nint(-1);
        }

        private NativeMethods.Point _lastTabCursor = new() { X = int.MinValue, Y = int.MinValue };
        private bool _lastTabHit;

        private void UpdateTabClickThrough()
        {
            if (_closing || IsClosed || !IsVisible) return;
            bool hasCursor = NativeMethods.GetCursorPos(out var rawCursor);
            if (hasCursor && rawCursor.X == _lastTabCursor.X && rawCursor.Y == _lastTabCursor.Y && !_lastTabHit)
            {
                if (_hitTestTimer.Interval.TotalMilliseconds < 80) _hitTestTimer.Interval = TimeSpan.FromMilliseconds(90);
                return;
            }
            if (hasCursor) _lastTabCursor = rawCursor;
            var handle = new WindowInteropHelper(this).Handle;
            if (handle == 0 || !NativeMethods.GetWindowRect(handle, out var winRect)) return;
            int winW = Math.Max(0, winRect.Right - winRect.Left);
            int winH = Math.Max(0, winRect.Bottom - winRect.Top);
            if (winW == 0 || winH == 0) return;
            bool near = hasCursor && rawCursor.X >= winRect.Left - 48 && rawCursor.X <= winRect.Right + 48 &&
                        rawCursor.Y >= winRect.Top - 48 && rawCursor.Y <= winRect.Bottom + 48;
            var wantMs = near ? 16 : 90;
            if (Math.Abs(_hitTestTimer.Interval.TotalMilliseconds - wantMs) > 2)
                _hitTestTimer.Interval = TimeSpan.FromMilliseconds(wantMs);
            bool hit = near && TabContainsScreenPoint(new Point(rawCursor.X, rawCursor.Y));
            _lastTabHit = hit;
            ComposedPopupSurface.SetClickThrough(this, !hit);
            Int32Rect vis = new(0, 0, winW, winH);
            Int32Rect hole = default;
            if (!hit && hasCursor)
            {
                int cx = rawCursor.X - winRect.Left;
                int cy = rawCursor.Y - winRect.Top;
                if (cx >= 0 && cx < winW && cy >= 0 && cy < winH)
                    hole = new Int32Rect(cx - 2, cy - 2, 5, 5);
            }
            ComposedPopupSurface.SetHitRegion(this, false, vis, hole);
        }

        internal void PromoteToTopmost()
        {
            if (_closing || IsClosed || !IsVisible) return;
            var handle = new WindowInteropHelper(this).Handle;
            if (handle != 0)
                NativeMethods.SetWindowPos(handle, new nint(-1), 0, 0, 0, 0, 0x0213);
        }

        internal bool IsBelowAny(nint dockHandle, nint orbHandle)
        {
            if (_closing || IsClosed || !IsVisible) return false;
            var self = new WindowInteropHelper(this).Handle;
            if (self == 0) return false;
            nint above = NativeMethods.GetWindow(self, 3);
            int limit = 24;
            while (above != 0 && limit-- > 0)
            {
                if ((dockHandle != 0 && above == dockHandle) || (orbHandle != 0 && above == orbHandle))
                    return true;
                above = NativeMethods.GetWindow(above, 3);
            }
            return false;
        }

        private static PathGeometry CreateRightEdgeTabGeometry(double w, double h)
        {
            // Slender organic S-curve ear silhouette matching the reference pull-handle:
            // vertical tangents seamlessly merge into the right screen border at top & bottom with a soft rounded left face.
            var fig = new PathFigure { StartPoint = new Point(w, 0), IsClosed = true, IsFilled = true };
            fig.Segments.Add(new BezierSegment(new Point(w, h * .13), new Point(w * .48, h * .16), new Point(w * .14, h * .25), true));
            fig.Segments.Add(new BezierSegment(new Point(0, h * .29), new Point(0, h * .34), new Point(0, h * .40), true));
            fig.Segments.Add(new LineSegment(new Point(0, h * .60), true));
            fig.Segments.Add(new BezierSegment(new Point(0, h * .66), new Point(0, h * .71), new Point(w * .14, h * .75), true));
            fig.Segments.Add(new BezierSegment(new Point(w * .48, h * .84), new Point(w, h * .87), new Point(w, h), true));
            var geo = new PathGeometry();
            geo.Figures.Add(fig);
            return geo;
        }

        private (DockSettings Settings, Palette Palette, double ShadowOpacity, double WhiteTint) ResolvePullTabMaterial()
        {
            var (matSettings, _, _, shadowOpacity, whiteTint) = ResolveMaterial(_settings, _palette);
            var frosted = matSettings.Copy();
            frosted.Theme = DockTheme.Frosted;
            frosted.GlassFrost = Math.Clamp(Math.Max(frosted.GlassFrost, .48), .40, .85);
            return (frosted, new Palette(frosted), shadowOpacity, whiteTint);
        }

        private void ApplySurfaceMaterial()
        {
            var (frostedSettings, frostedPalette, _, whiteTint) = ResolvePullTabMaterial();
            DockPopupGlass.ApplyMaterial(_surface, frostedSettings, frostedPalette);
            _surface.UseGlass = false;
            _surface.UseFrosted = !SystemParameters.HighContrast;
            _surface.Radius = 0;
            _surface.FixedCornerRadius = 0;
            _surface.Stroke = null;
            _surface.StrokeWidth = 0;
            if (_surface.UseFrosted && whiteTint > .005)
            {
                byte baseA = _surface.Fill is SolidColorBrush sb ? sb.Color.A : (byte)110;
                byte a = (byte)Math.Clamp(Math.Round(Math.Max(baseA, whiteTint * 255)), 0, 225);
                var frostedWhite = new SolidColorBrush(Color.FromArgb(a, 248, 250, 255));
                frostedWhite.Freeze();
                _surface.Fill = frostedWhite;
            }
            _surface.Effect = null;
            _surface.InvalidateVisual();
        }

        private double ResolveMonitorDpi()
        {
            var selfHwnd = new WindowInteropHelper(this).Handle;
            if (selfHwnd != 0)
            {
                double d = NativeMethods.GetDpiForWindow(selfHwnd) / 96d;
                if (d >= .5) return d;
            }
            if (_owner.IsLoaded && PresentationSource.FromVisual(_owner) is not null)
            {
                double d = VisualTreeHelper.GetDpi(_owner).DpiScaleX;
                if (d >= .5) return d;
            }
            return 1.0;
        }

        private void PositionTab()
        {
            double dpi = ResolveMonitorDpi();
            var area = _screen.WorkingArea;
            var workDip = new Rect(area.Left / dpi, area.Top / dpi, area.Width / dpi, area.Height / dpi);
            Left = workDip.Right - (TabWidth + PadLeft);
            double desiredTop = workDip.Top + Math.Clamp(workDip.Height * .24, 96, Math.Max(96, workDip.Height - TabHeight - 80));
            Top = desiredTop - PadVert;
        }

        internal void ShowAnimated()
        {
            if (_closing || IsClosed) return;
            PositionTab();
            double dpi = ResolveMonitorDpi();
            var physRect = new System.Drawing.Rectangle(
                (int)Math.Floor(Left * dpi),
                (int)Math.Floor(Top * dpi),
                Math.Max(1, (int)Math.Ceiling(Width * dpi)),
                Math.Max(1, (int)Math.Ceiling(Height * dpi)));
            _slide.X = TabWidth + 6;
            _glass.SeedFromScreenSync(physRect, dpi);
            SyncBackdrop();
            Show();
            PositionTab();
            PromoteToTopmost();
            _glass.Start();
            SyncBackdrop();
            _hitTestTimer.Start();
            UpdateTabClickThrough();
            bool animate = _settings.Animations && !_palette.ReducedMotion;
            if (animate) ControlMotion.To(_slide, TranslateTransform.XProperty, 0, from: TabWidth + 6, speed: .95, damping: .76);
            else ControlMotion.Stop(_slide, TranslateTransform.XProperty, 0);
        }

        internal void UpdateState(int count, DockSettings settings, Palette palette, Forms.Screen screen)
        {
            if (_closing || IsClosed) return;
            _settings = settings.Copy();
            _palette = palette;
            _screen = screen;
            _tabBody.ToolTip = count > 0 ? LocalizedText.Format($"拉出 {count} 条通知") : LocalizedText.Get("拉出通知");
            var (frostedSettings, frostedPalette, _, _) = ResolvePullTabMaterial();
            _glass.UpdateMaterial(frostedSettings, frostedPalette);
            ApplySurfaceMaterial();
            PositionTab();
            SyncBackdrop();
        }

        private void SyncBackdrop()
        {
            if (_closing || IsClosed) return;
            var backdrop = _glass.Surface.Backdrop;
            var bounds = _glass.Surface.BackdropScreenBounds;
            bool hasOrigin = IsLoaded && PresentationSource.FromVisual(_tabBody) is not null;
            DpiScale dpi = hasOrigin ? VisualTreeHelper.GetDpi(_tabBody) : new DpiScale(1, 1);
            if (backdrop is not null)
            {
                bool boundsChanged = _surface.BackdropScreenBounds != bounds;
                if (boundsChanged) _surface.BackdropScreenBounds = bounds;
                if (!ReferenceEquals(_surface.Backdrop, backdrop)) _surface.Backdrop = backdrop;
                else if (boundsChanged) _surface.SyncBackdropAlignment(dpi);
            }
            if (backdrop is BitmapSource bmp && !bounds.IsEmpty && hasOrigin && (_surface.UseGlass || _surface.UseFrosted))
            {
                Color tintColor = _surface.UseGlass ? _surface.GlassTintColor : Colors.Transparent;
                double darkVeil = _surface.UseGlass && _surface.Fill is SolidColorBrush vf && vf.Color.A > 0
                    ? _surface.EffectiveGlassTint * _surface.GlassOpacity
                    : 0;
                double frostAlpha = 0, frostLum = 0;
                if (_surface.UseFrosted && _surface.Fill is SolidColorBrush ff && ff.Color.A > 0)
                {
                    frostAlpha = ff.Color.A / 255d;
                    frostLum = (.2126 * ff.Color.R + .7152 * ff.Color.G + .0722 * ff.Color.B) / 255d;
                }
                Point origin = _tabBody.PointToScreen(new Point(0, 0));
                Span<double> samples = stackalloc double[3];
                SampleHorizontalLuminance(bmp, bounds, new Rect(origin.X, origin.Y + TabHeight * .25 * dpi.DpiScaleY, TabWidth * dpi.DpiScaleX, TabHeight * .5 * dpi.DpiScaleY), samples, tintColor, darkVeil, frostAlpha, frostLum);
                double avg = (samples[0] + samples[1] + samples[2]) / 3d;
                bool light = IsLightInkForLuminance(avg, _lightInk);
                _lightInk = light;
                Color ink = light ? Color.FromRgb(245, 248, 255) : Color.FromRgb(112, 116, 124);
                if (_inkBrush.Color != ink) _inkBrush.Color = ink;
            }
        }

        internal void CloseImmediate()
        {
            if (_closing || IsClosed) return;
            _closing = true;
            try { Close(); } catch { }
        }
    }
}
