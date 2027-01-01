using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DockForWindows.Models;
using DockForWindows.Services;
using Forms = System.Windows.Forms;

namespace DockForWindows.Views;

internal sealed partial class SettingsWindow : SettingsShellWindow
{
    private readonly DockWindow _dock;
    private readonly DockSettings _draft;
    private readonly Palette _ui;
    private readonly Dictionary<string,Slider> _ranges=new();
    private readonly Dictionary<string,TextBox> _colors=new();
    private readonly Dictionary<UIElement,Func<bool>> _availability=new();
    private readonly DockSurface _sampleDock=new();
    private readonly StackPanel _sampleIcons=new(){Orientation=Orientation.Horizontal};
    private readonly TextBlock _previewLabel=new(),_validation=new();
    private readonly Grid _scene=new(){Height=176};
    private BitmapImage? _wallpaper;
    private BitmapImage? EnsureWallpaper()
    {
        if (_wallpaper is not null) return _wallpaper;
        var uri = SettingsShellWindow.ResolvePreviewWallpaperUri();
        if (uri is null) return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = uri;
            bmp.DecodePixelWidth = 640;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            return _wallpaper = bmp;
        }
        catch { return null; }
    }
    private readonly CheckBox _live,_shadow,_notifyLivePreview;
    private readonly ComboBox _theme,_notifyMaterialMode;
    private readonly Button _save;
    private readonly DispatcherTimer _previewTimer;
    private long _lastPreviewTick;
    private bool _ready,_updating,_glassOnlyPreview,_sampleDirty=true;
    private bool Glass => _draft.Theme==DockTheme.Glass;
    private bool Frosted => _draft.Theme==DockTheme.Frosted;
    private bool Plate => AppearancePolicy.HasPlate(_draft);
    private bool NotifyGlass => _draft.NotificationMaterial.MaterialMode==NotificationMaterialMode.LiquidGlass;
    private bool NotifyFrosted => _draft.NotificationMaterial.MaterialMode==NotificationMaterialMode.Frosted;
    private bool NotifyCustom => _draft.NotificationMaterial.MaterialMode!=NotificationMaterialMode.FollowDock;

    public SettingsWindow(DockWindow dock,Palette palette,DockSettings? draft=null,int page=8) : base(draft??dock.Model.Settings,(_,_)=>{},page,true)
    {
        _dock=dock;_draft=SharedDraft;_draft.InterfaceStyle=InterfaceStyle.Mono;_ui=palette;
        if(draft is null)try{_draft.StartWithWindows=StartupRegistration.ReadCommand() is not null;}catch{ }
        ApplySettingsPalette(palette);Icon=IosStyles.AppIcon();
        Title=LocalizedText.Get("程序坞设置 · DockForWindows");FontFamily=DesignSystem.TextFont;UseLayoutRounding=true;SnapsToDevicePixels=true;
        // Wide and low, with room for the grouped left navigation sidebar.
        Width=Math.Min(960+ShellShadowMargin*2,SystemParameters.WorkArea.Width-16);Height=Math.Min(640+ShellShadowMargin*2,SystemParameters.WorkArea.Height-16);
        MinWidth=Math.Min(820+ShellShadowMargin*2,Width);MinHeight=Math.Min(520+ShellShadowMargin*2,Height);WindowStartupLocation=WindowStartupLocation.CenterScreen;
        // Background, dark title colours and the Mica sidebar are handled by SettingsShellWindow.ApplyBackdrop.
        var pages=new List<ScrollViewer>();
        StackPanel Page(){var body=new StackPanel{Margin=new Thickness(0,0,0,12)};pages.Add(new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});return body;}
        var appearance=Page();var icons=Page();var motion=Page();var apps=Page();var behavior=Page();var system=Page();var interfacePage=Page();

        var dockMedia=Section(appearance,LocalizedText.Get("音乐播放器"),"", "music");
        Toggle(dockMedia,LocalizedText.Get("程序坞播放器显示歌词"),"dock-music-lyrics",_draft.ShowDockMusicLyrics,v=>{_draft.ShowDockMusicLyrics=v;_glassOnlyPreview=true;});
        var holidaySection=Section(appearance,LocalizedText.Get("节日彩蛋"),LocalizedText.Get("节日期间在设置窗口与启动台自动展示节日限定装饰与限定主题色。"));
        Toggle(holidaySection,LocalizedText.Get("显示节日彩蛋"),"holiday-easter-eggs",_draft.ShowHolidayEasterEggs,v=>{_draft.ShowHolidayEasterEggs=v;_glassOnlyPreview=true;});
        var material=Section(appearance,LocalizedText.Get("底板外观"),LocalizedText.Get("程序坞支持液态玻璃和磨砂两种材质。液态玻璃保留完整折射与高光，磨砂使用实时高斯模糊。"));
        _theme=Choice(material,LocalizedText.Get("底板主题"),"theme-mode",new[]{LocalizedText.Get("液态玻璃"),LocalizedText.Get("磨砂")},_draft.Theme==DockTheme.Frosted?1:0);
        _theme.SelectionChanged+=(_,_)=>{if(!_ready||_updating)return;_draft.Theme=_theme.SelectedIndex==1?DockTheme.Frosted:DockTheme.Glass;_glassOnlyPreview=true;SyncDockInspector();QueuePreview();};
        Range(material,LocalizedText.Get("圆润程度"),"corner-radius",0,100,_draft.Appearance.CornerRadius,"0'%'",v=>{_draft.Appearance.CornerRadius=v;_glassOnlyPreview=true;},.1,false);
        var glass=Section(appearance,LocalizedText.Get("液态玻璃"),LocalizedText.Get("程序坞和启动台共用透明度、折射与磨砂参数。磨砂只叠加高斯模糊，不会放大背景或减少折射。"));
        void GlassRange(string label,string id,double min,double max,double value,string format,Action<double> setter,double step=1,bool body=true){Range(glass,label,id,min,max,value,format,v=>{setter(v);_glassOnlyPreview=true;},step,false);Require(_ranges[id],()=>Glass&&(!body||Plate));}
        GlassRange(LocalizedText.Get("折射强度"),"glass-intensity",0,100,_draft.GlassIntensity*100,"0'%'",v=>_draft.GlassIntensity=v/100);
        GlassRange(LocalizedText.Get("边缘扭曲度"),"glass-distortion",0,100,_draft.GlassDistortion*100,"0'%'",v=>_draft.GlassDistortion=v/100);
        GlassRange(LocalizedText.Get("高斯磨砂"),"glass-frost",0,100,_draft.GlassFrost*100,"0'%'",v=>_draft.GlassFrost=v/100,.1);_ranges["glass-frost"].IsSnapToTickEnabled=false;Require(_ranges["glass-frost"],()=>Frosted||(Glass&&Plate));
        GlassRange(LocalizedText.Get("白雾提亮"),"glass-white-tint",0,75,_draft.GlassWhiteTint*100,"0'%'",v=>_draft.GlassWhiteTint=v/100,1);Require(_ranges["glass-white-tint"],()=>Frosted||(Glass&&Plate));
        GlassRange(LocalizedText.Get("玻璃透明度"),"glass-transparency",0,100,(1-_draft.GlassOpacity)*100,"0'%'",v=>_draft.GlassOpacity=1-v/100,1,false);
        GlassRange(LocalizedText.Get("上下高光"),"glass-highlight",0,100,_draft.GlassHighlight*100,"0'%'",v=>_draft.GlassHighlight=v/100);
        GlassRange(LocalizedText.Get("左右暗边"),"glass-side-darkness",0,100,_draft.GlassSideDarkness*100,"0'%'",v=>_draft.GlassSideDarkness=v/100);
        GlassRange(LocalizedText.Get("暗色衬底上限"),"glass-tint",0,25,_draft.GlassTint*100,"0.0'%'",v=>_draft.GlassTint=v/100,.1);
        var finish=Section(appearance,LocalizedText.Get("阴影"),LocalizedText.Get("为程序坞底板添加柔和的悬浮阴影。"));
        _shadow=Toggle(finish,LocalizedText.Get("底板悬浮阴影"),"shadow-enabled",_draft.Appearance.ShadowEnabled,v=>{_draft.Appearance.ShadowEnabled=v;_glassOnlyPreview=true;});
        Range(finish,LocalizedText.Get("阴影强度"),"shadow-opacity",0,65,_draft.Appearance.ShadowOpacity*100,"0'%'",v=>{_draft.Appearance.ShadowOpacity=v/100;_glassOnlyPreview=true;},1,false);
        Range(finish,LocalizedText.Get("阴影柔和度"),"shadow-blur",0,40,_draft.Appearance.ShadowBlur,"0' px'",v=>{_draft.Appearance.ShadowBlur=v;_glassOnlyPreview=true;},1,false);
        Require(_ranges["shadow-opacity"],()=>_draft.Appearance.ShadowEnabled);Require(_ranges["shadow-blur"],()=>_draft.Appearance.ShadowEnabled);
        var reset=SettingsButton(LocalizedText.Get("恢复默认主题"),(_,_)=>{var def=SettingsService.LoadReleaseDefaults();_draft.Theme=def.Theme;_draft.Appearance=def.Appearance.Copy();_draft.GlassIntensity=def.GlassIntensity;_draft.GlassDistortion=def.GlassDistortion;_draft.GlassHighlight=def.GlassHighlight;_draft.GlassHighlightWidth=def.GlassHighlightWidth;_draft.GlassSideDarkness=def.GlassSideDarkness;_draft.GlassTint=def.GlassTint;_draft.GlassWhiteTint=def.GlassWhiteTint;_draft.GlassOpacity=def.GlassOpacity;_draft.GlassFrost=def.GlassFrost;RefreshAppearanceControls();QueuePreview();});AutomationProperties.SetAutomationId(reset,"reset-theme");reset.HorizontalAlignment=HorizontalAlignment.Left;reset.Margin=new Thickness(0,0,0,8);appearance.Children.Add(reset);

        var sizing=Section(icons,LocalizedText.Get("图标"),LocalizedText.Get("形状不规则的图标会放进统一的圆角外框，白底或黑底跟随系统；纯白图标改为黑色并配白底，回收站保持原样。"));
        Range(sizing,LocalizedText.Get("图标尺寸"),"icon-size",32,72,_draft.IconSize,"0' px'",v=>_draft.IconSize=v,1,false);Range(sizing,LocalizedText.Get("图标间距"),"icon-spacing",0,18,_draft.Spacing,"0' px'",v=>_draft.Spacing=v,1,false);
        var animation=Section(motion,LocalizedText.Get("波浪与弹跳"),LocalizedText.Get("鼠标经过时向外放大，底板保持贴边；点击应用时弹跳。关闭动画或系统减少动画时，上面的参数停用。"));
        Toggle(animation,LocalizedText.Get("启用动画"),"animations",_draft.Animations,v=>_draft.Animations=v);
        Range(animation,LocalizedText.Get("波浪放大倍率"),"magnification",1,1.8,_draft.Magnification,"0.00'×'",v=>_draft.Magnification=v,.05,false);Range(animation,LocalizedText.Get("波浪上浮高度"),"hover-lift",0,64,_draft.HoverLift,"0' px'",v=>_draft.HoverLift=v,1,false);Range(animation,LocalizedText.Get("弹跳高度"),"bounce-height",8,64,_draft.BounceHeight,"0' px'",v=>_draft.BounceHeight=v,1,false);Range(animation,LocalizedText.Get("弹跳时长"),"bounce-duration",350,1800,_draft.BounceDuration,"0' ms'",v=>_draft.BounceDuration=v,50,false);
        foreach(var id in new[]{"magnification","hover-lift","bounce-height","bounce-duration"})Require(_ranges[id],()=>_draft.Animations&&!_ui.ReducedMotion);
        var recent=Section(apps,LocalizedText.Get("运行与最近使用"),LocalizedText.Get("固定应用之后显示其他运行或最近使用的项目，以分隔线分开。回收站始终保留在末端。"));
        Toggle(recent,LocalizedText.Get("显示未固定的运行中应用"),"running-apps",_draft.ShowRunningApps,v=>_draft.ShowRunningApps=v);Toggle(recent,LocalizedText.Get("显示最近应用"),"recent-apps",_draft.ShowRecentApps,v=>_draft.ShowRecentApps=v);Range(recent,LocalizedText.Get("最近应用数量"),"recent-limit",0,8,_draft.RecentLimit,"0",v=>_draft.RecentLimit=(int)v,1,false);Require(_ranges["recent-limit"],()=>_draft.ShowRecentApps);
        var notify=Section(apps,LocalizedText.Get("系统通知"),LocalizedText.Get("支持屏幕四角滑入的液态玻璃通知卡片。关闭「弹窗显示具体通知内容」后，所有应用的弹窗仅提示收到新通知，不显示具体文字。"));
        Toggle(notify,LocalizedText.Get("接入 Windows 通知中心"),"notifications-enabled",_draft.NotificationsEnabled,v=>_draft.NotificationsEnabled=v);
        Toggle(notify,LocalizedText.Get("勿扰模式（暂停弹窗并隐藏红点）"),"notifications-dnd",_draft.NotificationDoNotDisturb,v=>_draft.NotificationDoNotDisturb=v);
        NotificationPosition[] cornerPositions={NotificationPosition.TopLeft,NotificationPosition.TopRight,NotificationPosition.BottomLeft,NotificationPosition.BottomRight};
        int posIdx=Array.IndexOf(cornerPositions,_draft.NotificationPosition);
        if(posIdx<0){posIdx=1;_draft.NotificationPosition=NotificationPosition.TopRight;}
        var notifyPos=Choice(notify,LocalizedText.Get("弹窗位置"),"notifications-position",new[]{LocalizedText.Get("左上"),LocalizedText.Get("右上"),LocalizedText.Get("左下"),LocalizedText.Get("右下")},posIdx);
        notifyPos.SelectionChanged+=(_,_)=>{if(!_ready||_updating||notifyPos.SelectedIndex<0||notifyPos.SelectedIndex>=cornerPositions.Length)return;_draft.NotificationPosition=cornerPositions[notifyPos.SelectedIndex];QueuePreview();};
        var notifySize=Choice(notify,LocalizedText.Get("弹窗大小"),"notifications-size",new[]{LocalizedText.Get("小"),LocalizedText.Get("中"),LocalizedText.Get("大")},(int)_draft.NotificationSize);
        notifySize.SelectionChanged+=(_,_)=>{if(!_ready||_updating||notifySize.SelectedIndex<0)return;_draft.NotificationSize=(NotificationBannerSize)notifySize.SelectedIndex;QueuePreview();};
        var notifyBadges=Toggle(notify,LocalizedText.Get("图标显示未读红点与数字角标"),"notifications-badges",_draft.NotificationShowBadges,v=>_draft.NotificationShowBadges=v);
        var notifyContent=Toggle(notify,LocalizedText.Get("弹窗显示具体通知内容"),"notifications-show-content",_draft.NotificationShowContent,v=>_draft.NotificationShowContent=v);
        var notifySuppressNative=Toggle(notify,LocalizedText.Get("屏蔽系统原生通知弹窗（捕获后立即收起）"),"notifications-suppress-native",_draft.NotificationSuppressNative,v=>_draft.NotificationSuppressNative=v);
        Require(notifyPos,()=>_draft.NotificationsEnabled&&!_draft.NotificationDoNotDisturb);
        Require(notifySize,()=>_draft.NotificationsEnabled&&!_draft.NotificationDoNotDisturb);
        Require(notifyBadges,()=>_draft.NotificationsEnabled&&!_draft.NotificationDoNotDisturb);
        Require(notifyContent,()=>_draft.NotificationsEnabled&&!_draft.NotificationDoNotDisturb);
        Require(notifySuppressNative,()=>_draft.NotificationsEnabled&&!_draft.NotificationDoNotDisturb);
        var notifyStatus=new TextBlock{Text=_dock.NotificationStatusDetail,FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,6)};
        notifyStatus.SetResourceReference(TextBlock.ForegroundProperty,"SettingsMuted");
        var notifyActions=new WrapPanel{Margin=new Thickness(0,2,0,10)};
        var testNotifyBtn=SettingsButton(LocalizedText.Get("测试通知弹窗"),(_,_)=>_dock.ShowTestNotification(_draft));
        AutomationProperties.SetAutomationId(testNotifyBtn,"test-notification-banner");
        testNotifyBtn.Margin=new Thickness(0,0,8,6);
        notifyActions.Children.Add(testNotifyBtn);
        var permNotifyBtn=SettingsButton(LocalizedText.Get("申请权限 / 通知设置"),async(_,_)=>{await _dock.RequestNotificationPermissionAsync();notifyStatus.Text=_dock.NotificationStatusDetail;});
        AutomationProperties.SetAutomationId(permNotifyBtn,"request-notification-access");
        permNotifyBtn.Margin=new Thickness(0,0,8,6);
        notifyActions.Children.Add(permNotifyBtn);
        if(!WindowsNotificationService.HasPackageIdentity)
        {
            var regNotifyBtn=SettingsButton(LocalizedText.Get("注册通知包身份"),async(_,_)=>{var res=await _dock.RegisterNotificationIdentityAsync();notifyStatus.Text=res.Message;if(!res.Ok)WindowsNotificationService.OpenDeveloperSettings();});
            AutomationProperties.SetAutomationId(regNotifyBtn,"register-notification-identity");
            regNotifyBtn.Margin=new Thickness(0,0,8,6);
            notifyActions.Children.Add(regNotifyBtn);
        }
        var notifyFooter=new StackPanel();notifyFooter.Children.Add(notifyStatus);notifyFooter.Children.Add(notifyActions);
        AddSettingsRow(notify,notifyFooter);

        var notifyMat=Section(apps,LocalizedText.Get("通知材质"),LocalizedText.Get("为消息通知单独调节液态玻璃或磨砂参数，调节时可在桌面上实时预览卡片效果。"));
        _notifyLivePreview=new CheckBox{Content=LocalizedText.Get("实时预览通知卡片"),IsChecked=false,Margin=new Thickness(0)};
        AutomationProperties.SetAutomationId(_notifyLivePreview,"notifications-live-preview");
        AutomationProperties.SetName(_notifyLivePreview,LocalizedText.Get("实时预览通知卡片"));
        _notifyLivePreview.Checked+=(_,_)=>{if(_ready&&!_updating)_dock.SetNotificationLivePreview(true,_draft);};
        _notifyLivePreview.Unchecked+=(_,_)=>{if(_ready&&!_updating)_dock.SetNotificationLivePreview(false);};
        AddSettingsRow(notifyMat,_notifyLivePreview);
        void EnsureNotifyLivePreview(){if(_ready&&!_updating&&_notifyLivePreview.IsChecked!=true){_updating=true;_notifyLivePreview.IsChecked=true;_updating=false;}}
        _notifyMaterialMode=Choice(notifyMat,LocalizedText.Get("材质模式"),"notifications-material-mode",new[]{LocalizedText.Get("跟随程序坞"),LocalizedText.Get("液态玻璃"),LocalizedText.Get("磨砂")},(int)_draft.NotificationMaterial.MaterialMode);
        _notifyMaterialMode.SelectionChanged+=(_,_)=>{if(!_ready||_updating||_notifyMaterialMode.SelectedIndex<0)return;_draft.NotificationMaterial.MaterialMode=(NotificationMaterialMode)_notifyMaterialMode.SelectedIndex;EnsureNotifyLivePreview();_glassOnlyPreview=true;QueuePreview();};
        void NotifyGlassRange(string label,string id,double min,double max,double value,string format,Action<double> setter,double step=1,Func<bool>? enabled=null)
        {
            Range(notifyMat,label,id,min,max,value,format,v=>{setter(v);EnsureNotifyLivePreview();_glassOnlyPreview=true;},step,false);
            Require(_ranges[id],enabled??(()=>_draft.NotificationsEnabled&&!_draft.NotificationDoNotDisturb&&NotifyGlass));
        }
        NotifyGlassRange(LocalizedText.Get("折射强度"),"notify-glass-intensity",0,100,_draft.NotificationMaterial.Intensity*100,"0'%'",v=>_draft.NotificationMaterial.Intensity=v/100);
        NotifyGlassRange(LocalizedText.Get("边缘扭曲度"),"notify-glass-distortion",0,100,_draft.NotificationMaterial.Distortion*100,"0'%'",v=>_draft.NotificationMaterial.Distortion=v/100);
        NotifyGlassRange(LocalizedText.Get("高斯磨砂"),"notify-glass-frost",0,100,_draft.NotificationMaterial.Frost*100,"0'%'",v=>_draft.NotificationMaterial.Frost=v/100,.1,()=>_draft.NotificationsEnabled&&!_draft.NotificationDoNotDisturb&&NotifyCustom);
        _ranges["notify-glass-frost"].IsSnapToTickEnabled=false;
        NotifyGlassRange(LocalizedText.Get("白雾提亮"),"notify-glass-white-tint",0,75,_draft.NotificationMaterial.WhiteTint*100,"0'%'",v=>_draft.NotificationMaterial.WhiteTint=v/100,1,()=>_draft.NotificationsEnabled&&!_draft.NotificationDoNotDisturb);
        NotifyGlassRange(LocalizedText.Get("玻璃透明度"),"notify-glass-transparency",0,100,(1-_draft.NotificationMaterial.Opacity)*100,"0'%'",v=>_draft.NotificationMaterial.Opacity=1-v/100);
        NotifyGlassRange(LocalizedText.Get("上下高光"),"notify-glass-highlight",0,100,_draft.NotificationMaterial.Highlight*100,"0'%'",v=>_draft.NotificationMaterial.Highlight=v/100);
        NotifyGlassRange(LocalizedText.Get("暗色衬底上限"),"notify-glass-tint",0,25,_draft.NotificationMaterial.Tint*100,"0.0'%'",v=>_draft.NotificationMaterial.Tint=v/100,.1);
        NotifyGlassRange(LocalizedText.Get("阴影强度"),"notify-shadow-opacity",0,65,_draft.NotificationMaterial.ShadowOpacity*100,"0'%'",v=>_draft.NotificationMaterial.ShadowOpacity=v/100,1,()=>_draft.NotificationsEnabled&&!_draft.NotificationDoNotDisturb&&NotifyCustom);
        Require(_notifyLivePreview,()=>_draft.NotificationsEnabled&&!_draft.NotificationDoNotDisturb);
        Require(_notifyMaterialMode,()=>_draft.NotificationsEnabled&&!_draft.NotificationDoNotDisturb);
        var resetNotifyMat=SettingsButton(LocalizedText.Get("恢复通知默认材质"),(_,_)=>{_draft.NotificationMaterial=SettingsService.LoadReleaseDefaults().NotificationMaterial.Copy();RefreshNotificationMaterialControls();_glassOnlyPreview=true;QueuePreview();});
        AutomationProperties.SetAutomationId(resetNotifyMat,"reset-notification-material");
        resetNotifyMat.HorizontalAlignment=HorizontalAlignment.Left;resetNotifyMat.Margin=new Thickness(0,8,0,8);
        AddSettingsRow(notifyMat,resetNotifyMat);
        var placement=Section(behavior,LocalizedText.Get("停靠位置"),LocalizedText.Get("空间不足时整体缩小，增减应用后重新居中。"));
        var edge=Choice(placement,LocalizedText.Get("屏幕位置"),"dock-edge",new[]{LocalizedText.Get("屏幕底部"),LocalizedText.Get("屏幕左侧"),LocalizedText.Get("屏幕右侧"),LocalizedText.Get("屏幕顶部")},(int)_draft.Edge);edge.SelectionChanged+=(_,_)=>{if(_ready){_draft.Edge=(DockEdge)edge.SelectedIndex;QueuePreview();}};
        var screens=Forms.Screen.AllScreens;int selectedMonitor=Array.FindIndex(screens,s=>s.DeviceName==_draft.MonitorDevice);if(selectedMonitor<0)selectedMonitor=Array.FindIndex(screens,s=>s.Primary);
        var monitor=Choice(placement,LocalizedText.Get("显示器"),"dock-monitor",screens.Select((s,i)=>LocalizedText.Format($"显示器 {i+1}{(s.Primary?LocalizedText.Get(" · 主屏幕"):"")} · {s.Bounds.Width} × {s.Bounds.Height}")).ToArray(),selectedMonitor);monitor.SelectionChanged+=(_,_)=>{if(_ready&&monitor.SelectedIndex>=0){_draft.MonitorDevice=screens[monitor.SelectedIndex].DeviceName;QueuePreview();}};
        Range(placement,LocalizedText.Get("距离屏幕边缘"),"edge-distance",0,160,_draft.EdgeDistance,"0' px'",v=>_draft.EdgeDistance=v,1,false);
        var hiding=Section(behavior,LocalizedText.Get("自动隐藏"),LocalizedText.Get("桌面上默认一直显示；普通窗口、桌面和全屏三种情况分别设置。"), "sleep");
        Toggle(hiding,LocalizedText.Get("普通窗口下自动隐藏"),"auto-hide",_draft.AutoHide,v=>_draft.AutoHide=v);Toggle(hiding,LocalizedText.Get("桌面上也自动隐藏"),"desktop-auto-hide",_draft.HideOnDesktop,v=>_draft.HideOnDesktop=v);Toggle(hiding,LocalizedText.Get("最大化或全屏时退下"),"fullscreen-hide",_draft.HideWhenFullscreen,v=>_draft.HideWhenFullscreen=v);
        var interfaceCard=Section(interfacePage,LocalizedText.Get("窗口外观"),LocalizedText.Get("设置窗口可以跟随系统，也可以固定为浅色或深色。程序坞的材质在“程序坞”标签里单独设置。"));
        var interfaceTheme=Choice(interfaceCard,LocalizedText.Get("界面外观"),"interface-theme",new[]{LocalizedText.Get("跟随系统"),LocalizedText.Get("浅色"),LocalizedText.Get("深色")},(int)_draft.InterfaceTheme);interfaceTheme.SelectionChanged+=(_,_)=>{if(!_ready||interfaceTheme.SelectedIndex<0)return;_draft.InterfaceTheme=(InterfaceTheme)interfaceTheme.SelectedIndex;RefreshInterfacePalette();QueuePreview();};
        Toggle(interfaceCard, LocalizedText.Get("奶蛙主题"), "milk-frog-theme", _draft.UseMilkFrogTheme, enabled =>
        {
            _draft.UseMilkFrogTheme = enabled;
            _glassOnlyPreview = false;
            RefreshInterfacePalette();
        });
        var startup=Section(system,LocalizedText.Get("登录"),LocalizedText.Get("保存设置后生效，只影响当前账户；取消本次设置不会修改开机启动项。开启自动收纳后，启动或开机自启时会自动将桌面文件收进抽屉，退出应用时自动吐出回桌面。"));
        Toggle(startup,LocalizedText.Get("开机自启"),"start-with-windows",_draft.StartWithWindows,v=>_draft.StartWithWindows=v);
        Toggle(startup,LocalizedText.Get("隐藏任务栏应用图标"),"hide-taskbar-apps",_draft.HideTaskbarApplications,v=>_draft.HideTaskbarApplications=v);
        Toggle(startup,LocalizedText.Get("启动时自动将桌面文件收进抽屉"),"auto-collect-drawer",_draft.AutoCollectDesktopOnStartup,v=>_draft.AutoCollectDesktopOnStartup=v);


        var previewColumn=new StackPanel{Margin=new Thickness(0,0,0,18)};
        AutomationProperties.SetAutomationId(_scene,"wallpaper-preview");
        _sampleDock.HorizontalAlignment=HorizontalAlignment.Center;_sampleDock.VerticalAlignment=VerticalAlignment.Bottom;_scene.Children.Add(_sampleDock);
        _sampleIcons.HorizontalAlignment=HorizontalAlignment.Center;_sampleIcons.VerticalAlignment=VerticalAlignment.Bottom;_sampleIcons.Margin=new Thickness(0,0,0,26);_scene.Children.Add(_sampleIcons);
        // The mask and wallpaper share exact bounds. Shadow is a separate sibling
        // so it remains outside the mask, without a white stroke or inset seam.
        var previewHost=new Grid();
        var previewShadowCache=new BitmapCache{EnableClearType=false,RenderAtScale=1,SnapsToDevicePixels=false};previewShadowCache.Freeze();
        var previewShadow=new System.Windows.Shapes.Path{Fill=Brushes.Black,Opacity=.18,Stretch=Stretch.None,IsHitTestVisible=false,CacheMode=previewShadowCache,Effect=new DropShadowEffect{Color=Colors.Black,BlurRadius=16,ShadowDepth=6,Direction=270,Opacity=.55,RenderingBias=RenderingBias.Performance}};
        var previewFrame=new SquircleBorder{CornerRadius=new CornerRadius(18),Background=Brushes.Transparent,Child=_scene,BorderThickness=new Thickness(0)};
        AutomationProperties.SetAutomationId(previewFrame,"rounded-preview-frame");AutomationProperties.SetAutomationId(previewShadow,"preview-floating-shadow");
        previewFrame.SizeChanged+=(_,_)=>{var mask=SquircleBorder.Outline(previewFrame.RenderSize,18);previewFrame.Clip=mask;previewShadow.Data=mask;};
        previewHost.Children.Add(previewShadow);previewHost.Children.Add(previewFrame);previewColumn.Children.Add(previewHost);
        var previewBar=new Grid{Margin=new Thickness(4,10,4,0)};
        previewBar.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        previewBar.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        _previewLabel.SetResourceReference(TextBlock.ForegroundProperty,"SettingsMuted");_previewLabel.FontSize=12;_previewLabel.VerticalAlignment=VerticalAlignment.Center;
        previewBar.Children.Add(_previewLabel);
        _live=new CheckBox{Content=LocalizedText.Get("桌面实时预览"),IsChecked=true,Margin=new Thickness(12,0,0,0),VerticalAlignment=VerticalAlignment.Center};
        AutomationProperties.SetAutomationId(_live,"live-preview");AutomationProperties.SetName(_live,LocalizedText.Get("桌面实时预览"));
        _live.Checked+=(_,_)=>{if(_ready&&!_updating)QueuePreview();};
        _live.Unchecked+=(_,_)=>{if(_ready&&!_updating)QueuePreview();};
        Grid.SetColumn(_live,1);previewBar.Children.Add(_live);
        previewColumn.Children.Add(previewBar);
        // Action bar: status on the left, Cancel / Preview / Save on the right, separated from the page by a hairline.
        var footer=new Grid{Margin=new Thickness(0,15,0,0)};footer.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});footer.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        _validation.Foreground=DesignSystem.Brush(Design.Red);_validation.FontSize=12;_validation.TextWrapping=TextWrapping.Wrap;_validation.VerticalAlignment=VerticalAlignment.Center;_validation.Margin=new Thickness(0,0,16,0);footer.Children.Add(_validation);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};Grid.SetColumn(actions,1);footer.Children.Add(actions);
        var cancel=SettingsButton(LocalizedText.Get("取消"),(_,_)=>CancelSettings());cancel.Style=(Style)FindResource("SettingsTextActionButton");cancel.MinWidth=0;cancel.MinHeight=26;cancel.Height=26;cancel.FontSize=12;cancel.Padding=new Thickness(8,0,8,0);AutomationProperties.SetAutomationId(cancel,"cancel-settings");actions.Children.Add(cancel);
        var previewButton=SettingsButton(LocalizedText.Get("预览"),(_,_)=>OpenSettingsPreview());AutomationProperties.SetAutomationId(previewButton,"open-settings-preview");actions.Children.Add(previewButton);
        _save=SettingsButton(LocalizedText.Get("保存设置"),(_,_)=>SaveSettings());_save.Style=(Style)FindResource("SettingsFlatPrimaryButton");_save.MinWidth=0;_save.MinHeight=26;_save.Height=26;_save.FontSize=12;_save.Padding=new Thickness(10,0,10,0);AutomationProperties.SetAutomationId(_save,"save-settings");actions.Children.Add(_save);actions.Children.Remove(cancel);actions.Children.Remove(_save);SetToolbarActions(cancel,_save);
        _previewTimer=new DispatcherTimer(TimeSpan.FromMilliseconds(16),DispatcherPriority.Render,(_, _)=>FlushPreview(),Dispatcher);
        _previewTimer.Stop();
        // Preview changes stay in the draft until Save; Cancel can therefore restore the last committed settings.
        actions.Visibility=Visibility.Collapsed;
        InstallSettingsPages(pages,previewColumn,footer,page);
        OnUsageNoticeAcknowledged=dontShow=>{if(dontShow){_draft.DismissedUsageNotice=true;_dock.SetUsageNoticeDismissed(true);}};
        _ready=true;RefreshAvailability();RefreshSample();
        PreviewMouseDown+=(_,_)=>{if(!_save.IsMouseOver)ResetSaveFeedback();};PreviewKeyDown+=(_,_)=>ResetSaveFeedback();
        _scene.SizeChanged+=(_,_)=>RefreshPreviewBackdrop();LocationChanged+=(_,_)=>{if(_ready)Dispatcher.BeginInvoke(RefreshPreviewBackdrop);};
        void OnLivePreviewClosed(){if(!_ready)return;Dispatcher.BeginInvoke(()=>{_updating=true;_notifyLivePreview.IsChecked=false;_updating=false;});}
        void OnActiveHolidayChanged(){if(!_ready)return;Dispatcher.BeginInvoke(SyncHolidayUi);}
        _dock.NotificationLivePreviewClosed+=OnLivePreviewClosed;
        _dock.ActiveHolidayChanged+=OnActiveHolidayChanged;
        _dock.Model.ItemsRebuilt+=UpdateSampleIcons;Closed+=(_,_)=>{_ready=false;_previewTimer.Stop();_dock.NotificationLivePreviewClosed-=OnLivePreviewClosed;_dock.ActiveHolidayChanged-=OnActiveHolidayChanged;_dock.SetNotificationLivePreview(false);_dock.Model.ItemsRebuilt-=UpdateSampleIcons;_dock.CancelPreview();_sampleDock.Backdrop=null;_scene.Background=null;_wallpaper=null;_stageBrush.ImageSource=null;_stageDock.Backdrop=null;WallpaperFrost.ClearCache();SettingsShellWindow.ReleaseStaticResources();MemoryTrimService.ScheduleTrim(Dispatcher,1500);};
        SyncHolidayUi();
        Loaded+=(_,_)=>RefreshSample();
        IsVisibleChanged+=(_,_)=>{
            if(!IsVisible){
                _sampleDock.Backdrop=null;_scene.Background=null;_wallpaper=null;_stageBrush.ImageSource=null;_stageDock.Backdrop=null;_sampleDirty=true;
                WallpaperFrost.ClearCache();SettingsShellWindow.ReleaseStaticResources();
                MemoryTrimService.ScheduleTrim(Dispatcher,500);
            }else if(_ready){
                RefreshSample();RefreshStage();
            }
        };
        _scene.Loaded+=(_,_)=>{if(_sampleDirty)RefreshSample();};_scene.IsVisibleChanged+=(_,_)=>{if(_scene.IsVisible&&_sampleDirty)RefreshSample();};
    }
    private void CancelSettings(){_previewTimer.Stop();_dock.SetNotificationLivePreview(false);_dock.CancelPreview();_dock.ReopenSettings(_dock.Model.Settings.Copy(),CurrentSettingsSection);}
    private void SaveSettings(){FlushPreview();if(!ValidateColors())return;_draft.Normalize();if(_dock.CommitSettings(_draft)){_validation.Text="";ShowSaveSuccess();}}
    // Inset group: title above, porcelain/graphite surface, footnote below.
    private StackPanel Section(Panel parent,string title,string help,string? frogPose=null)
    {
        var outer=new StackPanel{Margin=new Thickness(0,0,0,10)};var content=new StackPanel{Margin=new Thickness(DesignSystem.RowInset,0,DesignSystem.RowInset,0)};
        outer.Children.Add(frogPose is null ? GroupTitle(title) : FrogPanelHeading(title, frogPose));outer.Children.Add(GroupSurface(content));
        if(!string.IsNullOrWhiteSpace(help))Help(outer,help,new Thickness(DesignSystem.RowInset,8,8,0));parent.Children.Add(outer);_settingsSections.Add(new(parent,outer,title,help));return content;
    }
    private void AddSettingsRow(Panel parent,UIElement row)
    {if(parent.Children.Count>0)parent.Children.Add(RowSeparator());parent.Children.Add(row);}
    private void Help(Panel panel,string text,Thickness margin){var note=Muted(text,margin);note.FontSize=12;note.LineHeight=18;panel.Children.Add(note);}
    private void Require(UIElement control,Func<bool> predicate){_availability[control]=predicate;}
    // A control that is not available dims together with its label, so the whole row reads as unavailable.
    private readonly Dictionary<UIElement,TextBlock> _rowLabels=new();
    private void RefreshAvailability(){foreach(var entry in _availability){entry.Key.IsEnabled=entry.Value();if(entry.Key is Control)entry.Key.ClearValue(UIElement.OpacityProperty);else entry.Key.Opacity=entry.Key.IsEnabled?1:.45;if(_rowLabels.TryGetValue(entry.Key,out var label))label.Opacity=entry.Key.IsEnabled?1:.45;}}
    private ComboBox Choice(Panel panel,string title,string id,string[] options,int selected)
    {
        var combo=new ComboBox{ItemsSource=options,SelectedIndex=Math.Max(0,selected),MinWidth=180,HorizontalAlignment=HorizontalAlignment.Right};AutomationProperties.SetAutomationId(combo,id);AutomationProperties.SetName(combo,title);
        var host=new Grid();host.Children.Add(combo);
        if(id is "theme-mode" or "dock-edge" or "interface-theme" or "notifications-material-mode"){
            // Few, short choices read better as a segmented control; the combo stays as the bound source.
            combo.Visibility=Visibility.Collapsed;var display=id=="theme-mode"?new[]{LocalizedText.Get("液态玻璃"),LocalizedText.Get("磨砂")}:id=="dock-edge"?new[]{LocalizedText.Get("底部"),LocalizedText.Get("左侧"),LocalizedText.Get("右侧"),LocalizedText.Get("顶部")}:id=="notifications-material-mode"?new[]{LocalizedText.Get("跟随程序坞"),LocalizedText.Get("液态玻璃"),LocalizedText.Get("磨砂")}:new[]{LocalizedText.Get("跟随系统"),LocalizedText.Get("浅色"),LocalizedText.Get("深色")};var segment=Segmented(display,combo.SelectedIndex);AutomationProperties.SetAutomationId(segment,id+"-segment");AutomationProperties.SetName(segment,title);
            segment.SetBinding(Selector.SelectedIndexProperty,new System.Windows.Data.Binding("SelectedIndex"){Source=combo,Mode=System.Windows.Data.BindingMode.TwoWay});host.Children.Add(segment);
        }
        AddSettingsRow(panel,LabeledRow(title,host));return combo;
    }
    private Slider Range(Panel panel,string title,string id,double min,double max,double value,string format,Action<double> setter,double step=1,bool custom=true)
    {
        var (field,slider,caption)=SliderField(min,max,value);slider.TickFrequency=step;slider.IsSnapToTickEnabled=true;AutomationProperties.SetAutomationId(slider,id);AutomationProperties.SetName(slider,title);
        void Update()=>caption.Text=slider.Value.ToString(format);
        slider.ValueChanged+=(_,_)=>{Update();if(!_ready||_updating)return;_glassOnlyPreview=false;setter(slider.Value);QueuePreview();};Update();var row=LabeledRow(title,field);AddSettingsRow(panel,row);_ranges[id]=slider;if(row.Children[0] is TextBlock label)_rowLabels[slider]=label;return slider;
    }
    private CheckBox Toggle(Panel panel,string title,string id,bool value,Action<bool> setter)
    {var c=new CheckBox{Content=title,IsChecked=value,Margin=new Thickness(0)};AutomationProperties.SetAutomationId(c,id);AutomationProperties.SetName(c,title);void Changed(){if(!_ready||_updating)return;setter(c.IsChecked==true);QueuePreview();}c.Checked+=(_,_)=>Changed();c.Unchecked+=(_,_)=>Changed();AddSettingsRow(panel,c);return c;}
    private bool ValidateColors(){bool valid=_colors.Values.All(c=>ThemeAppearance.TryColor(c.Text,out _));foreach(var (_,edit) in _colors){bool ok=ThemeAppearance.TryColor(edit.Text,out _);if(ok)edit.SetResourceReference(Control.BorderBrushProperty,"SettingsControlStroke");else edit.BorderBrush=DesignSystem.Brush(Design.Red);}_validation.Text=valid?"":LocalizedText.Get("颜色格式应为 #RRGGBB。");_save.IsEnabled=valid;return valid;}
    private void RefreshAppearanceControls()
    {
        _updating=true;_theme.SelectedIndex=_draft.Theme==DockTheme.Frosted?1:0;
        var values=new Dictionary<string,double>{{"corner-radius",_draft.Appearance.CornerRadius},{"shadow-opacity",_draft.Appearance.ShadowOpacity*100},{"shadow-blur",_draft.Appearance.ShadowBlur},{"glass-intensity",_draft.GlassIntensity*100},{"glass-distortion",_draft.GlassDistortion*100},{"glass-frost",_draft.GlassFrost*100},{"glass-white-tint",_draft.GlassWhiteTint*100},{"glass-transparency",(1-_draft.GlassOpacity)*100},{"glass-highlight",_draft.GlassHighlight*100},{"glass-side-darkness",_draft.GlassSideDarkness*100},{"glass-tint",_draft.GlassTint*100}};
        foreach(var p in values)_ranges[p.Key].Value=p.Value;_shadow.IsChecked=_draft.Appearance.ShadowEnabled;_updating=false;RefreshAvailability();ValidateColors();SyncDockInspector();
    }
    private void RefreshNotificationMaterialControls()
    {
        _updating=true;
        _notifyMaterialMode.SelectedIndex=(int)_draft.NotificationMaterial.MaterialMode;
        var values=new Dictionary<string,double>{{"notify-glass-intensity",_draft.NotificationMaterial.Intensity*100},{"notify-glass-distortion",_draft.NotificationMaterial.Distortion*100},{"notify-glass-frost",_draft.NotificationMaterial.Frost*100},{"notify-glass-white-tint",_draft.NotificationMaterial.WhiteTint*100},{"notify-glass-transparency",(1-_draft.NotificationMaterial.Opacity)*100},{"notify-glass-highlight",_draft.NotificationMaterial.Highlight*100},{"notify-glass-tint",_draft.NotificationMaterial.Tint*100},{"notify-shadow-opacity",_draft.NotificationMaterial.ShadowOpacity*100}};
        foreach(var p in values)if(_ranges.TryGetValue(p.Key,out var s))s.Value=p.Value;
        _updating=false;RefreshAvailability();
    }
    private void QueuePreview()
    {
        if(!_ready||_updating)return;
        ResetSaveFeedback();RefreshAvailability();
        long now=Environment.TickCount64;
        if(now-_lastPreviewTick>=16)FlushPreview();
        else if(!_previewTimer.IsEnabled)_previewTimer.Start();
    }
    private void FlushPreview(){_previewTimer.Stop();_lastPreviewTick=Environment.TickCount64;if(!ValidateColors())return;RefreshAvailability();RefreshSample();RefreshStage();if(_live.IsChecked==true){if(_glassOnlyPreview)_dock.PreviewGlass(_draft);else _dock.PreviewSettings(_draft);}else _dock.CancelPreview();if(_notifyLivePreview.IsChecked==true&&_draft.NotificationsEnabled&&!_draft.NotificationDoNotDisturb)_dock.SetNotificationLivePreview(true,_draft);else _dock.SetNotificationLivePreview(false);_glassOnlyPreview=false;}
    private void UpdateSampleIcons(){if(_ready){RefreshSample();RefreshStage();}}
    private void SyncHolidayUi()
    {
        var active=_draft.UseMilkFrogTheme ? null : _dock.ActiveHoliday;
        ApplyHolidayTheme(active,new Palette(_draft));
        if(_ready)RefreshAvailability();
    }
    private void RefreshInterfacePalette(){var p=new Palette(_draft);ApplySettingsPalette(p);SyncHolidayUi();foreach(var refresh in _overviewRefresh)refresh();RefreshSample();RefreshStage();}
    public void RefreshInterfaceAppearance(){if(_draft.InterfaceTheme==InterfaceTheme.System)RefreshInterfacePalette();}
    private void RefreshPreviewBackdrop()
    {
        if(!_ready||!_scene.IsLoaded||_scene.ActualWidth<=0||_scene.ActualHeight<=0)return;
        var dpi=VisualTreeHelper.GetDpi(_scene);int w=Math.Max(1,(int)Math.Ceiling(_scene.ActualWidth*dpi.DpiScaleX)),h=Math.Max(1,(int)Math.Ceiling(_scene.ActualHeight*dpi.DpiScaleY));
        var point=_scene.PointToScreen(new Point());
        // The picture depends only on the scene's size: re-render it when that changes, not on every preview flush.
        if(_sampleDock.Backdrop is BitmapSource current&&current.PixelWidth==w&&current.PixelHeight==h){_sampleDock.BackdropScreenBounds=new Rect(point.X,point.Y,w,h);return;}
        var wall=EnsureWallpaper();
        if(wall is null)return;
        if(_scene.Background is not ImageBrush){var bg=new ImageBrush(wall){Stretch=Stretch.UniformToFill};bg.Freeze();_scene.Background=bg;}
        var visual=new DrawingVisual();using(var dc=visual.RenderOpen())dc.DrawRectangle(new ImageBrush(wall){Stretch=Stretch.UniformToFill},null,new Rect(0,0,_scene.ActualWidth,_scene.ActualHeight));
        var bitmap=new RenderTargetBitmap(w,h,96*dpi.DpiScaleX,96*dpi.DpiScaleY,PixelFormats.Pbgra32);bitmap.Render(visual);bitmap.Freeze();_sampleDock.BackdropScreenBounds=new Rect(point.X,point.Y,w,h);_sampleDock.Backdrop=bitmap;
    }
    private void RefreshSample()
    {
        if(!_scene.IsVisible||!_scene.IsLoaded){_sampleDirty=true;return;}_sampleDirty=false;
        if(_scene.Background is not ImageBrush&&EnsureWallpaper() is {} sampleWall){var bg=new ImageBrush(sampleWall){Stretch=Stretch.UniformToFill};bg.Freeze();_scene.Background=bg;}
        var p=new Palette(_draft);_sampleDock.Fill=p.Surface;_sampleDock.Stroke=p.Line;_sampleDock.StrokeWidth=Glass?0:p.BorderThickness;_sampleDock.Radius=p.CornerRadius;_sampleDock.CornerExponent=DockSurface.SmoothCornerExponent(p.CornerRadius);_sampleDock.GlassIntensity=p.GlassIntensity;
        _sampleDock.UseGlass=Glass;_sampleDock.UseFrosted=Frosted;_sampleDock.GlassOpacity=_draft.GlassOpacity;_sampleDock.GlassFrost=_draft.GlassFrost;_sampleDock.GlassDistortion=_draft.GlassDistortion;_sampleDock.GlassHighlight=_draft.GlassHighlight;_sampleDock.GlassHighlightWidth=_draft.GlassHighlightWidth;_sampleDock.GlassSideDarkness=_draft.GlassSideDarkness;_sampleDock.GlassTint=_draft.GlassTint;
        if(!p.ShadowEnabled)_sampleDock.Effect=null;
        else{if(_sampleDock.Effect is not DropShadowEffect shadow)_sampleDock.Effect=shadow=new DropShadowEffect{ShadowDepth=4};if(shadow.BlurRadius!=p.ShadowBlur)shadow.BlurRadius=p.ShadowBlur;if(shadow.Opacity!=p.ShadowOpacity)shadow.Opacity=p.ShadowOpacity;}
        _sampleIcons.Children.Clear();var sample=_draft.Copy();sample.IconSize=Math.Clamp(_draft.IconSize*.78,28,44);var items=_dock.Model.DisplayItems.Where(i=>i.IsPinned).Take(5).ToArray();
        foreach(var item in items){var tile=new DockTile(item,p,sample){IsHitTestVisible=false,Focusable=false,Margin=new Thickness(_draft.Spacing*.4,0,_draft.Spacing*.4,0)};_sampleIcons.Children.Add(tile);}
        double plateH=sample.IconSize+20;
        _sampleDock.Width=Math.Max(140,items.Length*(sample.IconSize+12+_draft.Spacing*.8)+20);_sampleDock.Height=plateH;_sampleDock.Margin=new Thickness(0,0,0,18);
        _sampleIcons.Margin=new Thickness(0,0,0,22);
        _previewLabel.Text=Glass?LocalizedText.Format($"液态玻璃 · 折射 {_draft.GlassIntensity*100:0}% · 磨砂 {_draft.GlassFrost*100:0}%"):LocalizedText.Get("磨砂 · 实时高斯模糊");
        _sampleDock.InvalidateVisual();Dispatcher.BeginInvoke(RefreshPreviewBackdrop,DispatcherPriority.Render);
    }
}


