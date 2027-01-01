using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using DockForWindows.Models;
using DockForWindows.Views;

namespace DockForWindows.Services;

internal static class TrayMenu
{
    internal static ContextMenu Create(Action openSettings,Action exit,Func<DockSettings>? settings=null)
    {
        var menu=new ContextMenu{StaysOpen=false};
        var openItem=new MenuItem{Header=LocalizedText.Get("打开设置")};openItem.Click+=(_,_)=>openSettings();menu.Items.Add(openItem);
        menu.Items.Add(new Separator());
        var exitItem=new MenuItem{Header=LocalizedText.Get("退出 DockForWin")};exitItem.Click+=(_,_)=>exit();menu.Items.Add(exitItem);
        NativeMenuStyles.Apply(menu,settings?.Invoke()??new());
        menu.Opened+=(_,_)=>{openItem.Header=LocalizedText.Get("打开设置");exitItem.Header=LocalizedText.Get("退出 DockForWin");NativeMenuStyles.Apply(menu,settings?.Invoke()??new());};
        return menu;
    }
    internal static void Show(ContextMenu menu){menu.IsOpen=false;var owner=Application.Current?.MainWindow;menu.PlacementTarget=owner;if(owner is not null)NativeMethods.SetForegroundWindow(new WindowInteropHelper(owner).Handle);menu.Placement=PlacementMode.MousePoint;menu.IsOpen=true;}
}
