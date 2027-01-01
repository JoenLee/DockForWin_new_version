namespace DockForWindows.Models;

public static class AppearancePolicy
{
    public static bool HasPlate(DockSettings settings) => settings.Theme == DockTheme.Frosted
        || settings.GlassOpacity > .00001;
    public static bool ReflectionsAllowed(DockSettings settings) => false;
    public static bool ShowReflections(DockSettings settings) => false;
}
