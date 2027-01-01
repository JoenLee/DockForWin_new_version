using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using DockForWindows.Models;

namespace DockForWindows.Views;

internal partial class SettingsShellWindow
{
    protected readonly System.Collections.Generic.List<Action> _overviewRefresh=new();
    private static BitmapImage? _heroWallpaper;
    internal static Uri? ResolvePreviewWallpaperUri()
    {
        string? local=DockForWindows.Services.AppPaths.FindContentFile("Assets","PreviewWallpaper.png");
        return local is not null?new Uri(local,UriKind.Absolute):null;
    }
    internal static void ReleaseStaticResources(){_heroWallpaper=null;ColorEmojiRenderer.ClearCache();}
    private void RegisterOverviewPages()
    {
        _pages.Register("dashboard",8,LocalizedText.Get("概览"),false,BuildDashboard);
        _pages.Register("performance",10,LocalizedText.Get("性能"),false,BuildPerformance);
        _pages.Register("general",11,LocalizedText.Get("通用设置"),false,BuildGeneralPage);
        _pages.Register("developer",13,LocalizedText.Get("开发者"),false,BuildDeveloper);
        _pages.Register("donate",13,LocalizedText.Get("请开发者喝咖啡"),true,BuildDonate);
        _pages.Register("about",12,LocalizedText.Get("关于"),false,BuildAbout);
        _pages.Navigated+=()=>{foreach(var refresh in _overviewRefresh)refresh();};
    }
    protected virtual FrameworkElement BuildGeneralPage()
    {
        var (page,body)=Page(LocalizedText.Get("通用设置"),"");body.Margin=new Thickness(DesignSystem.PageInset,10,DesignSystem.PageInset,28);BuildGeneralPreferences(body);
        return page;
    }
    private static string ThemeName(DockTheme theme)=>theme==DockTheme.Frosted?LocalizedText.Get("磨砂"):LocalizedText.Get("液态玻璃");
    private FrameworkElement BuildDashboard()
    {
        var (page,body)=Page(LocalizedText.Get("概览"),LocalizedText.Get("程序坞的当前状态"),8);
        body.Children.Add(DashboardHero());
        var cards=new Grid{Margin=new Thickness(0,0,0,14)};cards.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});cards.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        for(int i=0;i<2;i++)cards.RowDefinitions.Add(new(){Height=GridLength.Auto});
        void Card(int index,int tileColor,string glyph,string title,Func<string> value,string route){
            var layout=new Grid();layout.ColumnDefinitions.Add(new(){Width=GridLength.Auto});layout.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});layout.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            var tile=DesignSystem.IconTile(tileColor,glyph,32);tile.Margin=new Thickness(0,0,12,0);tile.VerticalAlignment=VerticalAlignment.Center;layout.Children.Add(tile);
            var text=new StackPanel{VerticalAlignment=VerticalAlignment.Center};text.Children.Add(Muted(title,new Thickness(0)));
            var number=new TextBlock{FontFamily=DesignSystem.DisplayFont,FontSize=16.5,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,1,0,0),TextTrimming=TextTrimming.CharacterEllipsis};text.Children.Add(number);Grid.SetColumn(text,1);layout.Children.Add(text);
            var chevron=new System.Windows.Shapes.Path{Data=Geometry.Parse("M1,1 L5.5,5.5 L1,10"),StrokeThickness=1.7,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,Width=7,Height=11,VerticalAlignment=VerticalAlignment.Center};chevron.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,"SettingsTertiary");Grid.SetColumn(chevron,2);layout.Children.Add(chevron);
            var card=new Button{Content=layout,Template=CardTemplate(),HorizontalContentAlignment=HorizontalAlignment.Stretch,Margin=new Thickness(index%2==0?0:6,0,index%2==0?6:0,12)};AutomationProperties.SetAutomationId(card,"dashboard-"+index);AutomationProperties.SetName(card,title);card.Click+=(_,_)=>_pages.Navigate(route);
            Grid.SetColumn(card,index%2);Grid.SetRow(card,index/2);cards.Children.Add(card);
            void Refresh()=>number.Text=value();_overviewRefresh.Add(Refresh);Refresh();
        }
        Card(0,6,"Settings",LocalizedText.Get("开机自启"),()=>_draft.StartWithWindows?LocalizedText.Get("已开启"):LocalizedText.Get("未开启"),"system");
        Card(1,0,"Desktop",LocalizedText.Get("程序坞外观"),()=>ThemeName(_draft.Theme),"appearance");
        Card(2,4,"Sparkles",LocalizedText.Get("动画"),()=>_draft.Animations?LocalizedText.Get("已开启"):LocalizedText.Get("已关闭"),"motion");body.Children.Add(cards);
        var shortcuts=Group(body,LocalizedText.Get("常用操作"));OverviewLink(shortcuts,LocalizedText.Get("管理应用与文件"),LocalizedText.Get("添加应用、文件夹与最近使用"),"apps");OverviewLink(shortcuts,LocalizedText.Get("窗口与系统偏好"),LocalizedText.Get("外观、位置与开机启动"),"general");
        return page;
    }
    // A window onto the desktop: the preview wallpaper in a continuous-corner frame, a title on a soft veil,
    // and (in the full settings window) the user's own dock floating on it in its current material.
    private FrameworkElement DashboardHero()
    {
        if(_heroWallpaper is null&&ResolvePreviewWallpaperUri() is {} wallUri){try{var image=new BitmapImage();image.BeginInit();image.UriSource=wallUri;image.DecodePixelWidth=760;image.CacheOption=BitmapCacheOption.OnLoad;image.EndInit();image.Freeze();_heroWallpaper=image;}catch{}}
        var scene=new Grid{Height=212,ClipToBounds=true};AutomationProperties.SetAutomationId(scene,"dashboard-hero");
        if(_heroWallpaper is not null)scene.Background=new ImageBrush(_heroWallpaper){Stretch=Stretch.UniformToFill,AlignmentY=AlignmentY.Top};
        else scene.SetResourceReference(Panel.BackgroundProperty,"SettingsQuiet");
        var veil=new LinearGradientBrush(new GradientStopCollection{new(Color.FromArgb(120,10,12,20),0),new(Color.FromArgb(0,10,12,20),.62)},0);veil.Freeze();scene.Children.Add(new Border{Background=veil,IsHitTestVisible=false});
        var text=new StackPanel{Margin=new Thickness(26,22,26,0),VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Left,IsHitTestVisible=false,Effect=new DropShadowEffect{BlurRadius=10,ShadowDepth=0,Opacity=.28}};
        text.Children.Add(new TextBlock{Text=LocalizedText.Get("你的桌面"),FontFamily=DesignSystem.DisplayFont,FontSize=24,FontWeight=FontWeights.Bold,Foreground=Brushes.White});
        var status=new TextBlock{FontSize=13,Margin=new Thickness(0,4,0,0),Foreground=DesignSystem.Brush(Color.FromArgb(225,255,255,255))};text.Children.Add(status);scene.Children.Add(text);
        void Refresh()=>status.Text=ThemeName(_draft.Theme);_overviewRefresh.Add(Refresh);Refresh();
        DecorateDashboardHero(scene);
        const double radius=30;
        var frame=new SquircleBorder{CornerRadius=new CornerRadius(radius),Child=scene};
        var shadow=new System.Windows.Shapes.Path{Fill=Brushes.Black,Opacity=.2,IsHitTestVisible=false,Effect=new DropShadowEffect{BlurRadius=26,ShadowDepth=8,Direction=270,Opacity=.6}};
        frame.SizeChanged+=(_,_)=>shadow.Data=SquircleBorder.Outline(frame.RenderSize,radius);
        var host=new Grid{Margin=new Thickness(0,0,0,24)};host.Children.Add(shadow);host.Children.Add(frame);return host;
    }
    // The full settings window adds the live dock sample; the bare shell keeps just the wallpaper.
    protected virtual void DecorateDashboardHero(Grid scene){}
    // 通用 › 偏好: the bare shell links to the pages; the full settings window puts the controls themselves here.
    protected virtual void BuildGeneralPreferences(Panel group){OverviewLink(group,LocalizedText.Get("系统与启动"),LocalizedText.Get("登录后自动启动"),"system");OverviewLink(group,LocalizedText.Get("窗口外观"),LocalizedText.Get("跟随系统、浅色或深色"),"interface");}
    // Status card: a raised tile that lifts a little further under the pointer.
    private static ControlTemplate CardTemplate()
    {
        var root=new FrameworkElementFactory(typeof(Grid));
        var surface=new FrameworkElementFactory(typeof(Border)){Name="Surface"};surface.SetValue(Border.CornerRadiusProperty,new CornerRadius(14));surface.SetResourceReference(Border.BackgroundProperty,"SettingsCard");surface.SetResourceReference(Border.BorderBrushProperty,"SettingsGroupEdge");surface.SetValue(Border.BorderThicknessProperty,new Thickness(1));root.AppendChild(surface);
        var state=new FrameworkElementFactory(typeof(Border)){Name="State"};state.SetValue(Border.CornerRadiusProperty,new CornerRadius(14));state.SetValue(Border.BackgroundProperty,Brushes.Transparent);state.SetValue(UIElement.IsHitTestVisibleProperty,false);root.AppendChild(state);
        var presenter=new FrameworkElementFactory(typeof(ContentPresenter));presenter.SetValue(FrameworkElement.MarginProperty,new Thickness(16,14,14,14));root.AppendChild(presenter);
        var template=new ControlTemplate(typeof(Button)){VisualTree=root};
        var over=new Trigger{Property=UIElement.IsMouseOverProperty,Value=true};over.Setters.Add(new Setter(Border.BackgroundProperty,new DynamicResourceExtension("SettingsHover"),"State"));over.Setters.Add(new Setter(UIElement.EffectProperty,new DropShadowEffect{BlurRadius=18,ShadowDepth=4,Direction=270,Opacity=.16},"Surface"));template.Triggers.Add(over);
        var pressed=new Trigger{Property=System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty,Value=true};pressed.Setters.Add(new Setter(Border.BackgroundProperty,new DynamicResourceExtension("SettingsPressed"),"State"));template.Triggers.Add(pressed);
        return template;
    }
    private FrameworkElement BuildPerformance()
    {
        var (page,body)=Page(LocalizedText.Get("性能"),LocalizedText.Get("当前进程的内存快照，打开或刷新时读取一次"),10);var group=Group(body,LocalizedText.Get("当前进程"));
        var working=new TextBlock{FontSize=13.5};var privateBytes=new TextBlock{FontSize=13.5};var sampled=new TextBlock{FontSize=13.5};
        foreach(var value in new[]{working,privateBytes,sampled}){value.SetResourceReference(TextBlock.ForegroundProperty,"SettingsMuted");System.Windows.Documents.Typography.SetNumeralAlignment(value,FontNumeralAlignment.Tabular);}
        AddRow(group,LabeledRow(LocalizedText.Get("工作集内存"),working));AddRow(group,LabeledRow(LocalizedText.Get("私有内存"),privateBytes));AddRow(group,LabeledRow(LocalizedText.Get("采样时间"),sampled));
        void Refresh(){using var process=Process.GetCurrentProcess();working.Text=$"{process.WorkingSet64/1048576d:0.0} MB";privateBytes.Text=$"{process.PrivateMemorySize64/1048576d:0.0} MB";sampled.Text=DateTime.Now.ToString("HH:mm:ss");}
        _overviewRefresh.Add(Refresh);Refresh();var refresh=Button(LocalizedText.Get("刷新快照"),Refresh,"performance-refresh");refresh.HorizontalAlignment=HorizontalAlignment.Left;refresh.Margin=new Thickness(0,-12,0,26);body.Children.Add(refresh);
        return page;
    }
    private FrameworkElement BuildDeveloper()
    {
        var (page,body)=Page(LocalizedText.Get("开发者"),"");
        body.Margin=new Thickness(DesignSystem.PageInset,10,DesignSystem.PageInset,28);

        var title1=GroupTitle("");ColorEmojiRenderer.Apply(title1,LocalizedText.Get("💬 开发者的话"));
        body.Children.Add(title1);
        var letter=new StackPanel{Margin=new Thickness(18,14,18,16)};
        letter.Children.Add(ColorEmojiRenderer.CreateText(LocalizedText.Get("嗨，很高兴在你的桌面上遇见你！👋✨"),17,FontWeights.Bold,DesignSystem.DisplayFont));
        var para1=ColorEmojiRenderer.CreateText(LocalizedText.Get("欢迎来到 DockForWin 的小天地！🎉 我们特别喜欢把桌面折腾得顺眼又顺手——从透亮的液态玻璃 🧊、丝滑的波浪动效 🌊，到跟着节奏发光的音乐歌词 🎵、随手打开的启动台 🚀 和桌面抽屉 📂，每一个小细节都是我们一点点打磨出来的。"),13.5,margin:new Thickness(0,10,0,0));
        para1.LineHeight=22;
        para1.SetResourceReference(TextBlock.ForegroundProperty,"SettingsMuted");
        letter.Children.Add(para1);
        var para2=ColorEmojiRenderer.CreateText(LocalizedText.Get("希望它能每天安安静静地陪你工作 💻、听歌 🎧、折腾新鲜事 💡，让每次点亮屏幕都多一点好心情 ☀️！完全没有广告，你的设置也都乖乖留在本地 🔒。要是用着遇到小毛病，或者冒出什么好玩的新点子，欢迎随时来聊，一起把它越做越棒！🙌"),13.5,margin:new Thickness(0,10,0,0));
        para2.LineHeight=22;
        para2.SetResourceReference(TextBlock.ForegroundProperty,"SettingsMuted");
        letter.Children.Add(para2);
        var letterCard=GroupSurface(letter);letterCard.Margin=new Thickness(0,0,0,22);
        body.Children.Add(letterCard);

        var followTitle=GroupTitle("");ColorEmojiRenderer.Apply(followTitle,LocalizedText.Get("🌟 欢迎关注作者"));
        body.Children.Add(followTitle);
        var follow=new StackPanel{Margin=new Thickness(18,14,18,16)};
        var followIntro=Muted("",new Thickness(0,0,0,10));ColorEmojiRenderer.Apply(followIntro,LocalizedText.Get("欢迎来找作者玩呀！日常更新、新功能预告和桌面折腾灵感都会同步发在这里，两个平台同名哦 🦆✨"));
        follow.Children.Add(followIntro);
        static Grid SocialRow(string platform,string handle)
        {
            var row=new Grid{MinHeight=38};
            row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            var left=ColorEmojiRenderer.CreateText(platform,13.5,FontWeights.SemiBold,wrap:false);
            left.VerticalAlignment=VerticalAlignment.Center;
            row.Children.Add(left);
            var right=new TextBlock{Text=handle,FontSize=13.5,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center};
            right.SetResourceReference(TextBlock.ForegroundProperty,"SettingsAccentInk");
            Grid.SetColumn(right,1);
            row.Children.Add(right);
            return row;
        }
        follow.Children.Add(SocialRow(LocalizedText.Get("🎵 抖音"),"@鸭进京赶烤"));
        follow.Children.Add(RowSeparator());
        follow.Children.Add(SocialRow(LocalizedText.Get("📕 小红书"),"@鸭进京赶烤"));
        var copyLabel=ColorEmojiRenderer.CreateText(LocalizedText.Get("📋 复制同名账号 @鸭进京赶烤"),12.5,FontWeights.SemiBold,wrap:false);
        copyLabel.VerticalAlignment=VerticalAlignment.Center;
        var copyBtn=new Button{Content=copyLabel,Height=32,Margin=new Thickness(0,12,0,0),Padding=new Thickness(12,0,12,0),HorizontalAlignment=HorizontalAlignment.Left,Cursor=System.Windows.Input.Cursors.Hand};
        AutomationProperties.SetAutomationId(copyBtn,"developer-copy-social");
        System.Windows.Threading.DispatcherTimer? copyReset=null;
        copyBtn.Click+=(_,_)=>{
            try{Clipboard.SetText("鸭进京赶烤");}catch{}
            ColorEmojiRenderer.Apply(copyLabel,LocalizedText.Get("✅ 已复制 @鸭进京赶烤"));
            copyReset?.Stop();
            copyReset=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(1.8)};
            copyReset.Tick+=(_,_)=>{copyReset.Stop();ColorEmojiRenderer.Apply(copyLabel,LocalizedText.Get("📋 复制同名账号 @鸭进京赶烤"));};
            copyReset.Start();
        };
        follow.Children.Add(copyBtn);
        var followCard=GroupSurface(follow);followCard.Margin=new Thickness(0,0,0,22);
        body.Children.Add(followCard);

        var title2=GroupTitle("");ColorEmojiRenderer.Apply(title2,LocalizedText.Get("☕ 请杯咖啡"));
        body.Children.Add(title2);
        var coffee=new StackPanel{Margin=new Thickness(18,14,18,16)};
        var tag=ColorEmojiRenderer.CreateText(LocalizedText.Get("✨ 用爱发电 · 持续更新中 🔥"),12.5,FontWeights.SemiBold);
        tag.SetResourceReference(TextBlock.ForegroundProperty,"SettingsAccentInk");
        coffee.Children.Add(tag);
        coffee.Children.Add(ColorEmojiRenderer.CreateText(LocalizedText.Get("请开发者喝杯咖啡吧 ☕💛"),18,FontWeights.Bold,DesignSystem.DisplayFont,new Thickness(0,4,0,0)));
        var coffeeIntro=Muted("",new Thickness(0,6,0,16));ColorEmojiRenderer.Apply(coffeeIntro,LocalizedText.Get("如果 DockForWin 刚好戳中了你的审美、陪你度过了不少舒服的桌面时光 🌈，欢迎顺手投喂一杯咖啡 ☕，给我们续满继续打磨细节的灵感和动力！🚀"));
        coffee.Children.Add(coffeeIntro);
        var donateLabel=ColorEmojiRenderer.CreateText(LocalizedText.Get("☕ 请开发者喝咖啡"),13.5,FontWeights.SemiBold,wrap:false);
        donateLabel.VerticalAlignment=VerticalAlignment.Center;
        var donateBtn=new Button{Content=donateLabel,Height=38,HorizontalAlignment=HorizontalAlignment.Stretch,Cursor=System.Windows.Input.Cursors.Hand};
        donateBtn.SetResourceReference(FrameworkElement.StyleProperty,"SettingsPrimaryButton");
        AutomationProperties.SetAutomationId(donateBtn,"developer-buy-coffee");
        donateBtn.Click+=(_,_)=>_pages.Navigate("donate");
        coffee.Children.Add(donateBtn);
        var coffeeFoot=Muted("",new Thickness(0,10,0,0));ColorEmojiRenderer.Apply(coffeeFoot,LocalizedText.Get("💛 全凭心意，不请也能畅享全部功能，谢谢你的每一份喜欢！🙏✨"));
        coffee.Children.Add(coffeeFoot);
        var coffeeCard=GroupSurface(coffee);coffeeCard.Margin=new Thickness(0,0,0,18);
        body.Children.Add(coffeeCard);
        return page;
    }
    private FrameworkElement BuildDonate()
    {
        var (page,body)=Page(LocalizedText.Get("请开发者喝咖啡"),"");
        body.Margin=new Thickness(DesignSystem.PageInset,10,DesignSystem.PageInset,28);

        var qrTitle=GroupTitle("");ColorEmojiRenderer.Apply(qrTitle,LocalizedText.Get("📱 收款码"));
        body.Children.Add(qrTitle);
        var wechat=TryLoadDonateImage("DonateWeChat");
        var alipay=TryLoadDonateImage("DonateAlipay");
        var single=wechat is null&&alipay is null?TryLoadDonateImage("DonateQR"):null;

        var content=new StackPanel{Margin=new Thickness(18,16,18,18)};
        var donateIntro=Muted("",new Thickness(0,0,0,16));ColorEmojiRenderer.Apply(donateIntro,LocalizedText.Get("扫一下就能给开发者续上一杯热咖啡啦 ☕✨，特别感谢你的喜欢和鼓励！💖"));
        content.Children.Add(donateIntro);

        if(single is not null)
        {
            content.Children.Add(BuildQrTile(LocalizedText.Get("扫码赞赏"),single,null));
        }
        else
        {
            var grid=new Grid{HorizontalAlignment=HorizontalAlignment.Center};
            grid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            grid.ColumnDefinitions.Add(new(){Width=new GridLength(20)});
            grid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            var wxTile=BuildQrTile(LocalizedText.Get("微信赞赏"),wechat,"Assets\\DonateWeChat.jpg");
            var aliTile=BuildQrTile(LocalizedText.Get("支付宝"),alipay,"Assets\\DonateAlipay.jpg");
            Grid.SetColumn(wxTile,0);Grid.SetColumn(aliTile,2);
            grid.Children.Add(wxTile);grid.Children.Add(aliTile);
            content.Children.Add(grid);
        }

        var donateFoot=Muted("",new Thickness(0,16,0,0)).With(t=>t.HorizontalAlignment=HorizontalAlignment.Center);
        ColorEmojiRenderer.Apply(donateFoot,LocalizedText.Get("💛 全凭心意，不请也能畅享全部功能，祝你每天用电脑都心情舒畅！🌟"));
        content.Children.Add(donateFoot);
        var card=GroupSurface(content);card.Margin=new Thickness(0,0,0,18);
        body.Children.Add(card);
        return page;
    }
    private static Border BuildQrTile(string label,BitmapSource? image,string? hintPath)
    {
        var stack=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center};
        var frame=new Border{Width=196,Height=196,CornerRadius=new CornerRadius(14),Padding=new Thickness(12),BorderThickness=new Thickness(1),Background=image is not null?Brushes.White:Brushes.Transparent};
        frame.SetResourceReference(Border.BorderBrushProperty,"SettingsControlStroke");
        if(image is not null)
        {
            var img=new Image{Source=image,Stretch=Stretch.Uniform};
            RenderOptions.SetBitmapScalingMode(img,BitmapScalingMode.HighQuality);
            frame.Child=img;
        }
        else
        {
            var placeholder=new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
            var title=new TextBlock{Text=LocalizedText.Get("待放入收款码"),FontSize=13,FontWeight=FontWeights.SemiBold,HorizontalAlignment=HorizontalAlignment.Center};
            title.SetResourceReference(TextBlock.ForegroundProperty,"SettingsMuted");
            placeholder.Children.Add(title);
            if(!string.IsNullOrEmpty(hintPath))
            {
                var sub=new TextBlock{Text=hintPath,FontSize=11,HorizontalAlignment=HorizontalAlignment.Center,TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,0)};
                sub.SetResourceReference(TextBlock.ForegroundProperty,"SettingsTertiary");
                placeholder.Children.Add(sub);
            }
            frame.Child=placeholder;
        }
        stack.Children.Add(frame);
        stack.Children.Add(new TextBlock{Text=label,FontSize=13,FontWeight=FontWeights.SemiBold,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,10,0,0)});
        return new Border{Child=stack,Padding=new Thickness(6)};
    }
    private static BitmapSource? TryLoadDonateImage(string baseName)
    {
        string[] names = baseName.Contains('.') ? new[] { baseName } : new[] { baseName + ".png", baseName + ".jpg" };
        foreach (string fileName in names)
        {
            try
            {
                string? local=DockForWindows.Services.AppPaths.FindContentFile("Assets",fileName);
                if(local is not null)
                {
                    var bmp=new BitmapImage();bmp.BeginInit();bmp.CacheOption=BitmapCacheOption.OnLoad;bmp.UriSource=new Uri(local,UriKind.Absolute);bmp.EndInit();bmp.Freeze();return bmp;
                }
            }
            catch { }
            try
            {
                var uri=new Uri("pack://application:,,,/DockForWindows;component/Assets/"+fileName,UriKind.Absolute);
                var streamInfo=Application.GetResourceStream(uri);
                if(streamInfo is not null)
                {
                    using var stream=streamInfo.Stream;
                    var bmp=new BitmapImage();bmp.BeginInit();bmp.CacheOption=BitmapCacheOption.OnLoad;bmp.StreamSource=stream;bmp.EndInit();bmp.Freeze();return bmp;
                }
            }
            catch { }
        }
        return null;
    }
    private FrameworkElement BuildAbout()
    {
        var body=PageBody();var page=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};AutomationProperties.SetName(page,LocalizedText.Get("关于"));
        var identity=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,26,0,30)};
        identity.Children.Add(new Image{Source=IosStyles.AppIcon(),Width=88,Height=88,Effect=new DropShadowEffect{BlurRadius=24,ShadowDepth=6,Direction=270,Opacity=.16}});
        identity.Children.Add(new TextBlock{Text="DockForWin",FontFamily=DesignSystem.DisplayFont,FontSize=24,FontWeight=FontWeights.ExtraBold,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,16,0,4)});
        identity.Children.Add(Muted(LocalizedText.Get("版本 ")+typeof(SettingsShellWindow).Assembly.GetName().Version?.ToString(3)+LocalizedText.Get(" · 开发预览"),new Thickness(0)).With(t=>t.HorizontalAlignment=HorizontalAlignment.Center));body.Children.Add(identity);
        var group=Group(body,LocalizedText.Get("应用信息"));
        foreach(var (label,value) in new[]{(LocalizedText.Get("技术栈"),"C# · WPF · .NET 10"),(LocalizedText.Get("字体"),LocalizedText.Get("Nunito · 思源黑体（Noto Sans SC）"))}){var text=new TextBlock{Text=value,FontSize=13.5};text.SetResourceReference(TextBlock.ForegroundProperty,"SettingsMuted");AddRow(group,LabeledRow(label,text));}
        var openNotice=Button(LocalizedText.Get("查看使用告示"),()=>ShowUsageNotice(force:true),"about-open-usage-notice");
        openNotice.HorizontalAlignment=HorizontalAlignment.Left;openNotice.Margin=new Thickness(0,0,0,18);
        body.Children.Add(openNotice);
        return page;
    }
    protected void OverviewLink(Panel group,string title,string subtitle,string route)=>Link(group,title,subtitle,"overview-"+route,()=>_pages.Navigate(route));
    private static Geometry NavigationGeometry(Drawing drawing)
    {
        var geometry=new GeometryGroup();
        void Add(Drawing source){if(source is DrawingGroup group)foreach(var child in group.Children)Add(child);else if(source is GeometryDrawing shape&&shape.Brush is SolidColorBrush brush&&brush.Color.A>0)geometry.Children.Add(shape.Geometry);}
        Add(drawing);geometry.Freeze();return geometry;
    }
}

internal static class ElementExtensions
{
    public static T With<T>(this T element,Action<T> configure) where T:DependencyObject{configure(element);return element;}
}
