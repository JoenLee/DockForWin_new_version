namespace DockForWindows.Views;

internal sealed partial class SettingsWindow
{
    private void OpenSettingsPreview()=>NavigateSettingsPage("settings-preview-"+(PageHost.CurrentSection<FullKeys.Length?PageHost.CurrentSection:0));
}
