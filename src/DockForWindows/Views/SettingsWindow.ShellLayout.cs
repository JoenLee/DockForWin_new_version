using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace DockForWindows.Views;

internal sealed partial class SettingsWindow
{
    private sealed record SettingsSection(Panel Parent,StackPanel Outer,string Title,string Help);
    private readonly List<SettingsSection> _settingsSections=new();
    private readonly Dictionary<string,ScrollViewer> _settingsPages=new(StringComparer.Ordinal);
    private readonly Dictionary<string,string> _controlRoutes=new(StringComparer.Ordinal);
    private readonly Dictionary<string,double> _restoreOffsets=new(StringComparer.Ordinal);
    internal sealed record NavigationState(int Section,SettingsPageHost.NavigationHistory History,Dictionary<string,double> Offsets);
    private static readonly string[] FullKeys=Keys;
    private static readonly string[] FullTitles=LegacyTitles;
    private ScrollViewer _generalPage=null!;
    protected override FrameworkElement BuildGeneralPage()=>_generalPage;
    private void InstallSettingsPages(IReadOnlyList<ScrollViewer> pages,StackPanel preview,FrameworkElement footer,int selected)
    {
        var systemSection=_settingsSections.Single(s=>ReferenceEquals(s.Parent,pages[5].Content));
        ((TextBlock)systemSection.Outer.Children[0]).Text=LocalizedText.Get("系统与集成");
        var dockPage=pages[0];var dockBody=(StackPanel)dockPage.Content;
        dockBody.Margin=new Thickness(DesignSystem.PageInset,10,DesignSystem.PageInset,28);
        SetRailPreview(_live);
        if(_live.Parent is Panel liveParent)liveParent.Children.Remove(_live);
        _live.Margin=new Thickness(0);_live.VerticalAlignment=VerticalAlignment.Stretch;
        var liveCard=new StackPanel{Margin=new Thickness(DesignSystem.RowInset,0,DesignSystem.RowInset,0)};
        liveCard.Children.Add(_live);
        var liveOuter=new StackPanel{Margin=new Thickness(0,0,0,10)};
        liveOuter.Children.Add(GroupSurface(liveCard));
        dockBody.Children.Insert(0,liveOuter);
        var reset=dockBody.Children.OfType<Button>().FirstOrDefault();
        if(reset is not null){dockBody.Children.Remove(reset);(_settingsSections.FirstOrDefault(s=>ReferenceEquals(s.Parent,dockBody)&&s.Title==LocalizedText.Get("底板外观"))??_settingsSections.First(s=>ReferenceEquals(s.Parent,dockBody))).Outer.Children.Add(reset);}

        // Split categories into focused sidebar pages instead of stacking everything into one giant scroll list:
        // appearance (pages[0]): 底板外观 / 液态玻璃 / 阴影
        // motion (pages[2]): 图标 + 波浪与弹跳
        // apps (pages[3]): 音乐播放器 + 节日彩蛋 + 运行与最近使用
        // placement (pages[4]): 停靠位置 + 自动隐藏
        var iconsBody=(StackPanel)pages[1].Content;
        var motionPage=pages[2];var motionBody=(StackPanel)motionPage.Content;
        motionBody.Margin=new Thickness(DesignSystem.PageInset,10,DesignSystem.PageInset,28);
        int insertAt=0;
        foreach(var group in _settingsSections.Where(s=>ReferenceEquals(s.Parent,iconsBody)).ToList()){
            iconsBody.Children.Remove(group.Outer);
            motionBody.Children.Insert(insertAt++,group.Outer);
        }

        var appsPage=pages[3];var appsBody=(StackPanel)appsPage.Content;
        appsBody.Margin=new Thickness(DesignSystem.PageInset,10,DesignSystem.PageInset,28);
        int appsInsert=0;
        foreach(var title in new[]{LocalizedText.Get("音乐播放器"),LocalizedText.Get("节日彩蛋")}){
            var sec=_settingsSections.FirstOrDefault(s=>ReferenceEquals(s.Parent,dockBody)&&s.Title==title);
            if(sec is not null){dockBody.Children.Remove(sec.Outer);appsBody.Children.Insert(appsInsert++,sec.Outer);}
        }

        var placementPage=pages[4];var placementBody=(StackPanel)placementPage.Content;
        placementBody.Margin=new Thickness(DesignSystem.PageInset,10,DesignSystem.PageInset,28);

        for(int i=0;i<pages.Count;i++){
            var source=(StackPanel)pages[i].Content;
            SetSettingsSearch(i,string.Join(" ",_settingsSections.Where(s=>ReferenceEquals(s.Parent,source)).Select(g=>g.Title+" "+g.Help)));
            if(i is 5 or 6){
                _settingsPages.Add(FullKeys[i],pages[i]);
                RegisterSettingsPage(FullKeys[i],11,LocalizedText.Get("通用设置"),false,()=>_generalPage);
            }else if(i==0){
                RegisterFullPage(FullKeys[0],0,LocalizedText.Get("外观与材质"),false,dockPage);
            }else if(i is 1 or 2){
                _settingsPages.Add(FullKeys[i],motionPage);
                RegisterSettingsPage(FullKeys[i],2,LocalizedText.Get("图标与动效"),false,()=>motionPage);
                if(i==2)foreach(var control in WalkSettings(motionPage)){string id=AutomationProperties.GetAutomationId(control);if(id.Length>0)_controlRoutes[id]="motion";}
            }else if(i==3){
                RegisterFullPage(FullKeys[3],3,LocalizedText.Get("应用与功能"),false,appsPage);
            }else{
                RegisterFullPage(FullKeys[4],4,LocalizedText.Get("位置与隐藏"),false,placementPage);
            }
        }
        _generalPage=(ScrollViewer)base.BuildGeneralPage();_settingsPages.Add("general",_generalPage);
        _settingsPages["system"]=_generalPage;_settingsPages["interface"]=_generalPage;
        foreach(var control in WalkSettings(_generalPage)){string id=AutomationProperties.GetAutomationId(control);if(id.Length>0)_controlRoutes[id]="general";}
        _controlRoutes["interface-accent"]="general";
        var previewPage=new ScrollViewer{Content=preview,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        for(int section=0;section<FullKeys.Length;section++)RegisterFullPage("settings-preview-"+section,section,LocalizedText.Get("预览"),true,previewPage);
        PageHost.Navigated+=RestoreCurrentScroll;Loaded+=(_,_)=>RestoreCurrentScroll();
        CompleteSettingsShell(footer,selected);
    }
    private void RegisterFullPage(string key,int section,string title,bool detail,ScrollViewer page)
    {
        _settingsPages.Add(key,page);RegisterSettingsPage(key,section,title,detail,()=>page);
        foreach(var control in WalkSettings(page)){string id=AutomationProperties.GetAutomationId(control);if(id.Length>0)_controlRoutes[id]=key;}
    }
    internal IReadOnlyCollection<string> SettingsControlIds=>_controlRoutes.Keys;
    internal bool ShowSetting(string id)
    {
        if(!_controlRoutes.TryGetValue(id,out var route))return false;
        if(route.StartsWith("settings-preview-",StringComparison.Ordinal))route="settings-preview-"+(PageHost.CurrentSection<FullKeys.Length?PageHost.CurrentSection:0);
        NavigateSettingsPage(route);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>{
            if(PageHost.CurrentKey!=route||!_settingsPages.TryGetValue(route,out var page))return;
            var target=WalkSettings(page).OfType<FrameworkElement>().FirstOrDefault(c=>AutomationProperties.GetAutomationId(c)==id);
            if(target is null&&_colors.TryGetValue(id,out var color))target=color;
            target?.BringIntoView();
        });return true;
    }
    internal NavigationState CaptureNavigationState()=>new(PageHost.CurrentSection,PageHost.CaptureHistory(),_settingsPages.ToDictionary(p=>p.Key,p=>p.Value.VerticalOffset,StringComparer.Ordinal));
    internal void RestoreNavigationState(NavigationState? state)
    {
        if(state is null)return;
        foreach(var pair in state.Offsets)_restoreOffsets[pair.Key]=pair.Value;
        PageHost.RestoreHistory(state.History);RestoreCurrentScroll();
    }
    private void RestoreCurrentScroll()
    {
        string key=PageHost.CurrentKey;
        if(!_restoreOffsets.TryGetValue(key,out double offset)||!_settingsPages.TryGetValue(key,out var page))return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>{if(IsLoaded&&PageHost.CurrentKey==key){page.ScrollToVerticalOffset(offset);_restoreOffsets.Remove(key);}});
    }
    private static IEnumerable<DependencyObject> WalkSettings(DependencyObject root)
    {
        var seen=new HashSet<DependencyObject>();var stack=new Stack<DependencyObject>();stack.Push(root);
        while(stack.Count>0){var item=stack.Pop();if(!seen.Add(item))continue;yield return item;foreach(var child in LogicalTreeHelper.GetChildren(item))if(child is DependencyObject logical)stack.Push(logical);if(item is Visual)for(int i=0;i<VisualTreeHelper.GetChildrenCount(item);i++)stack.Push(VisualTreeHelper.GetChild(item,i));}
    }
    private Button SettingsButton(string title,RoutedEventHandler action,bool primary=false)
    {var button=new Button{Content=title,Margin=new Thickness(8,0,0,0),MinWidth=72};button.Click+=action;if(primary)button.Style=(Style)FindResource("SettingsPrimaryButton");return button;}
}
