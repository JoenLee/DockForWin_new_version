using System;
using System.Windows.Media;
using DockForWindows.Models;

namespace DockForWindows.Services;

public sealed record ThemeVisuals(bool Dark, Color Background, Color Border, Color Indicator,
    double CornerRadius, double BorderThickness, bool ShadowEnabled, double ShadowOpacity, double ShadowBlur);

public static class ThemeService
{
    public static ThemeVisuals Resolve(DockSettings settings, bool systemDark, bool transparencyEnabled)
    {
        var appearance = settings.Appearance.Copy(); appearance.Normalize();
        bool glass = settings.Theme == DockTheme.Glass;
        bool frosted = settings.Theme == DockTheme.Frosted;
        bool noBase = !AppearancePolicy.HasPlate(settings);
        if (frosted)
        {
            bool frostedDark = settings.InterfaceTheme switch { InterfaceTheme.Dark => true, InterfaceTheme.Light => false, _ => systemDark };
            Color frostedBg = frostedDark ? Color.FromArgb(110, 20, 20, 24) : Color.FromArgb(78, 255, 255, 255);
            Color frostedBorder = Color.FromArgb(0, 255, 255, 255);
            Color frostedIndicator = Parse(frostedDark ? "#F2F4F8" : "#243047");
            return new(frostedDark, frostedBg, frostedBorder, frostedIndicator,
                appearance.CornerRadius, 0,
                appearance.ShadowEnabled, appearance.ShadowOpacity, appearance.ShadowBlur);
        }
        Color background = Parse(appearance.BackgroundColor);
        bool dark = .2126 * background.R + .7152 * background.G + .0722 * background.B < 140;
        double opacity = appearance.Opacity * .035 * settings.GlassOpacity;
        background.A = noBase ? (byte)0 : transparencyEnabled ? Math.Max((byte)1, Alpha(opacity)) : (byte)255;
        var border = Parse(appearance.BorderColor);
        border.A = noBase ? (byte)0 : Alpha(appearance.BorderOpacity);
        return new(dark, background, border, Parse(appearance.IndicatorColor),
            appearance.CornerRadius, appearance.BorderThickness,
            !noBase && appearance.ShadowEnabled, appearance.ShadowOpacity, appearance.ShadowBlur);
    }
    private static byte Alpha(double opacity) => (byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255);
    private static Color Parse(string color) => (Color)ColorConverter.ConvertFromString(color);
}
