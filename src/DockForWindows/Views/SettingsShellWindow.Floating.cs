using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace DockForWindows.Views;

internal partial class SettingsShellWindow
{
    // Outer and inner radii are independent so the window stays close to the Windows corner style.
    private const double ShellRadius=12,SidebarInset=8,SidebarRadius=9;
    internal const double ShellShadowMargin=16;
    private Grid? _windowFrame;
    private Grid? _shellShadowHost;
    private readonly DropShadowEffect _shellShadowEffect=new(){BlurRadius=24,ShadowDepth=5,Direction=270,Color=Colors.Black,Opacity=.26,RenderingBias=RenderingBias.Performance};
    private readonly Border _shellShadow=new(){CornerRadius=new CornerRadius(ShellRadius),IsHitTestVisible=false};
    private readonly Border _shellBorder=new(){CornerRadius=new CornerRadius(ShellRadius),BorderThickness=new Thickness(1),IsHitTestVisible=false,SnapsToDevicePixels=true};
    private readonly Border _sidebarOutline=new(){CornerRadius=new CornerRadius(SidebarRadius),BorderThickness=new Thickness(0),IsHitTestVisible=false};
    private readonly Border _sidebarShadow=new(){CornerRadius=new CornerRadius(SidebarRadius),IsHitTestVisible=false,
        Effect=new DropShadowEffect{BlurRadius=12,ShadowDepth=4,Direction=270,Opacity=.13}};

    private Grid WrapWithShellShadow(Grid shell)
    {
        _shellShadow.Effect=_shellShadowEffect;
        var shadowHost=new Grid{IsHitTestVisible=false,CacheMode=new BitmapCache{SnapsToDevicePixels=true}};
        shadowHost.Children.Add(_shellShadow);
        _shellShadowHost=shadowHost;
        var frame=new Grid{Background=Brushes.Transparent,Margin=new Thickness(ShellShadowMargin)};
        frame.Children.Add(shadowHost);
        frame.Children.Add(shell);
        Panel.SetZIndex(_shellBorder,100);
        frame.Children.Add(_shellBorder);
        var root=new Grid{Background=Brushes.Transparent};
        root.Children.Add(frame);
        _windowFrame=frame;
        return root;
    }

    private void UpdateShellOutline(Grid shell)
    {
        if(shell.ActualWidth<=0||shell.ActualHeight<=0)return;
        bool maximized=WindowState==WindowState.Maximized;
        double radius=maximized?0:ShellRadius;
        if(_windowFrame is not null)
        {
            var margin=maximized?new Thickness(0):new Thickness(ShellShadowMargin);
            if(_windowFrame.Margin!=margin)_windowFrame.Margin=margin;
        }
        if(_shellShadowHost is not null)
            _shellShadowHost.Visibility=maximized||SystemParameters.HighContrast?Visibility.Collapsed:Visibility.Visible;
        _shellBorder.Visibility=maximized?Visibility.Collapsed:Visibility.Visible;
        // A rounded clip, not an opacity mask: a mask on the root re-renders the whole window into a layer on every
        // frame (and on every animation tick, even when nothing visible changed); the clip gives the same edge.
        var outline=new RectangleGeometry(new Rect(shell.RenderSize),radius,radius);
        outline.Freeze();shell.OpacityMask=null;shell.Clip=outline;
    }

    private void AddFloatingSidebarMaterial(Grid sidebar)
    {
        // The shadow reaches under the page; cached in its own layer it is not re-blurred while the page scrolls.
        var shadowLayer=new Grid{IsHitTestVisible=false,CacheMode=new BitmapCache{SnapsToDevicePixels=true}};shadowLayer.Children.Add(_sidebarShadow);
        sidebar.Children.Add(shadowLayer);sidebar.Children.Add(_sidebarOutline);
    }
    private void RefreshFloatingSidebar()
    {
        _sidebarOutline.Background=SystemParameters.HighContrast?SystemColors.WindowBrush:(Brush)Resources["SettingsSidebar"];
        _sidebarShadow.Background=_sidebarOutline.Background;
        _shellShadow.Background=SystemParameters.HighContrast?SystemColors.WindowBrush:(Brush)Resources["SettingsCanvas"];
        _shellShadowEffect.Opacity=Design.Dark?.55:.26;
        _shellBorder.BorderBrush=SystemParameters.HighContrast
            ? SystemColors.WindowFrameBrush
            : DesignSystem.Brush(Design.Dark?DesignSystem.Hex("#26FFFFFF"):DesignSystem.Hex("#20000000"));
        if(_shellShadowHost is not null)
            _shellShadowHost.Visibility=WindowState==WindowState.Maximized||SystemParameters.HighContrast?Visibility.Collapsed:Visibility.Visible;
        Resources["SettingsFloatingSidebarInk"]=Resources["SettingsInk"];
        Resources["SettingsFloatingSidebarSelection"]=Resources["SettingsSelection"];
        _sidebarShadow.Visibility=SystemParameters.HighContrast?Visibility.Collapsed:Visibility.Visible;
    }
}
