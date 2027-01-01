using System;

namespace DockForWindows.Models;

public enum NotificationMaterialMode { FollowDock, LiquidGlass, Frosted }

public sealed class NotificationMaterialOptions
{
    public NotificationMaterialMode MaterialMode { get; set; } = NotificationMaterialMode.FollowDock;
    public double Intensity { get; set; } = .75;
    public double Distortion { get; set; } = .85;
    public double Frost { get; set; } = .55;
    public double Opacity { get; set; } = 1;
    public double Highlight { get; set; } = .70;
    public double HighlightWidth { get; set; } = 4.0;
    public double Tint { get; set; } = .03;
    public double WhiteTint { get; set; } = .38;
    public double ShadowOpacity { get; set; } = .28;

    public NotificationMaterialOptions Copy() => (NotificationMaterialOptions)MemberwiseClone();

    public void Normalize()
    {
        if (!Enum.IsDefined(MaterialMode)) MaterialMode = NotificationMaterialMode.FollowDock;
        Intensity = Unit(Intensity, .75);
        Distortion = Unit(Distortion, .85);
        Frost = Unit(Frost, .55);
        Opacity = Unit(Opacity, 1);
        Highlight = Unit(Highlight, .70);
        HighlightWidth = Range(HighlightWidth, .5, 8, 4.0);
        Tint = Math.Min(.25, Unit(Tint, .03));
        WhiteTint = Range(WhiteTint, 0, .75, .38);
        ShadowOpacity = Range(ShadowOpacity, 0, .65, .28);
    }

    public DockSettings ResolveSettings(DockSettings source)
    {
        var resolved = source.Copy();
        resolved.GlassWhiteTint = WhiteTint;
        if (MaterialMode == NotificationMaterialMode.FollowDock)
        {
            if (WhiteTint > .01)
                resolved.GlassTint = Math.Min(resolved.GlassTint, .06) * (1 - WhiteTint);
            return resolved;
        }
        if (MaterialMode == NotificationMaterialMode.Frosted)
        {
            resolved.Theme = DockTheme.Frosted;
            resolved.GlassFrost = Frost;
            resolved.Appearance.ShadowEnabled = ShadowOpacity > .005;
            resolved.Appearance.ShadowOpacity = ShadowOpacity;
        }
        else
        {
            resolved.Theme = DockTheme.Glass;
            resolved.GlassIntensity = Intensity;
            resolved.GlassDistortion = Distortion;
            resolved.GlassFrost = Frost;
            resolved.GlassOpacity = Opacity;
            resolved.GlassHighlight = Highlight;
            resolved.GlassHighlightWidth = HighlightWidth;
            resolved.GlassSideDarkness = .25;
            resolved.GlassTint = Tint;
            resolved.Appearance.ShadowEnabled = ShadowOpacity > .005;
            resolved.Appearance.ShadowOpacity = ShadowOpacity;
        }
        return resolved;
    }

    private static double Unit(double value, double fallback) => Range(value, 0, 1, fallback);
    private static double Range(double value, double min, double max, double fallback)
        => double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}
