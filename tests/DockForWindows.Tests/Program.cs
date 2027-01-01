using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using DockForWindows.Models;
using DockForWindows.Services;
using DockForWindows.ViewModels;
using DockForWindows.Views;

internal static class Program
{
    private static int _passed, _failed;
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindow(string? className, string name);
    private static void Check(string name, Action test)
    {
        try { test(); _passed++; Console.WriteLine("PASS " + name); }
        catch (Exception ex) { _failed++; Console.WriteLine("FAIL " + name + ": " + ex.Message); }
    }
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static void Pump(int milliseconds)
    {
        var until = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (DateTime.UtcNow < until)
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() => frame.Continue = false));
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            Thread.Sleep(10);
        }
    }
    [STAThread]
    public static int Main(string[] args)
    {
        if(args.Length==1&&args[0]=="--verify-release-defaults")return ReleaseDefaultsChecks.Run();
        if(args.Length==2&&args[0]=="--export-holiday-pngs"){
            Directory.CreateDirectory(args[1]);
            var accent=System.Windows.Media.Color.FromRgb(232,74,95);
            var secondary=System.Windows.Media.Color.FromRgb(46,158,107);
            File.WriteAllBytes(Path.Combine(args[1],"christmas-hat.png"),HolidayArtwork.RenderPng(HolidayArtwork.BuildSantaHat(accent,secondary),128));
            File.WriteAllBytes(Path.Combine(args[1],"christmas-tree.png"),HolidayArtwork.RenderPng(HolidayArtwork.BuildChristmasTree(accent,secondary),128));
            return 0;
        }
        if(args.Length==1&&args[0]=="--verify-uiverse-switch-motion")return UiverseSwitchMotionChecks.Run();
        if(args.Length==2&&args[0]=="--verify-compact-settings")return CompactSettingsChecks.Run(args[1]);
        if(args.Length==2&&args[0]=="--verify-music-center")return DockMusicChecks.Center(args[1]);
        if(args.Length==2&&args[0]=="--inspect-media")return DockMusicChecks.Inspect(args[1]);
        if(args.Length==2&&args[0]=="--verify-dock-music")return DockMusicChecks.Run(args[1]);
        if(args.Length==1&&args[0]=="--verify-list-scroll")return SettingsSmoothChecks.VerifyScrollAxes();
        if(args.Length==2&&args[0]=="--verify-settings-smooth")return SettingsSmoothChecks.Run(args[1],true);
        if(args.Length==2&&args[0]=="--measure-runtime-smooth")return SettingsSmoothChecks.Run(args[1],false,true);
        if(args.Length==2&&args[0]=="--measure-settings-smooth")return SettingsSmoothChecks.Run(args[1],false);
        if(args.Length==2&&args[0]=="--verify-menu-hierarchy")return MenuHierarchyChecks.Run(args[1]);
        if(args.Length==2&&args[0]=="--verify-launchpad-toggle")return LaunchpadToggleChecks.Run(args[1]);
        if(args.Length==2&&args[0]=="--measure-popup-latency")return PopupLatencyChecks.Run(args[1]);
        if(args.Length==2&&args[0]=="--verify-drawer-resize-continuity")return DrawerResizeContinuityChecks.Run(args[1]);
        if(args.Length==2&&args[0]=="--verify-frontend-stability")return FrontendStabilityChecks.Run(args[1]);
        if(args.Length==2&&args[0]=="--measure-frontends")return FrontendMemoryChecks.Run(args[1]);
        if(args.Length==1&&args[0]=="--verify-drawer-catalog")return DrawerCatalogChecks.Run();
        if(args.Length==2&&args[0]=="--verify-drawer-selection")return DrawerSelectionChecks.Run(args[1]);
        if(args.Length==2&&args[0]=="--verify-side-drawer-layout")return SideDrawerLayoutChecks.Run(args[1]);
        if(args.Length==1&&args[0]=="--verify-desktop-drop")return DesktopDropChecks.Run();
        if(args.Length==2&&args[0]=="--verify-drawer-thumbnails")return DrawerThumbnailChecks.Run(args[1]);
        if(args.Length==2&&args[0]=="--verify-dock-orb-preview")return DockOrbPreviewChecks.Run(args[1]);
        if(args.Length==1&&args[0]=="--verify-dock-hover-continuity")return DockHoverContinuityChecks.Run();
        if(args.Length==1&&args[0]=="--verify-launchpad-icon-frame")return LaunchpadIconFrameChecks.Run();
        if(args.Length==1&&args[0]=="--verify-launchpad-catalog")return LaunchpadCatalogChecks.Run();
        if(args.Length==1&&args[0]=="--verify-list-scroll-motion")return ListScrollMotionChecks.Run();
        if(args.Length==1&&args[0]=="--verify-launchpad-page-motion")return LaunchpadPageMotionChecks.Run();
        if(args.Length==1&&args[0]=="--verify-window-preview-layout")return WindowPreviewLayoutChecks.Run();
        if(args.Length==3&&args[0]=="--preview-settings-polish")return SettingsPolishChecks.Preview(args[1],args[2]=="en-US");
        if(args.Length==2&&args[0]=="--verify-settings-stability")return SettingsStabilityChecks.Run(args[1]);
        if(args.Length==2&&args[0]=="--verify-settings-stability-en")return SettingsStabilityChecks.Run(args[1],true);
        if(args.Length==2&&args[0]=="--verify-settings-polish")return SettingsPolishChecks.Run(args[1],false);
        if(args.Length==2&&args[0]=="--verify-settings-polish-en")return SettingsPolishChecks.Run(args[1],true);
        if(args.Length==2&&args[0]=="--verify-themed-menus")return ThemedMenuChecks.Run(args[1]);
        if(args.Length==2&&args[0]=="--verify-sidebar-preview")return SidebarPreviewChecks.Run(args[1]);
        if(args.Length==2&&args[0]=="--verify-window-control-alignment")return WindowControlAlignmentChecks.Run(args[1]);
        if(args.Length==2&&args[0]=="--verify-dock-interactions")return DockInteractionChecks.Run(args[1]);
        if(args.Length==2&&args[0]=="--generate-control-icon-metrics")return GenerateIconMetrics.Run(args[1]);
        if(args.Length==2&&args[0]=="--verify-settings-color-row")return SettingsFocusChecks.Run(args[1],false,true);
        if(args.Length==2&&args[0]=="--verify-switch-shape")return SwitchShapeChecks.Run(args[1]);
        if(args.Length==2&&args[0]=="--verify-settings-refinement")return SettingsRefinementChecks.Run(args[1]);
        if(args.Length==2&&args[0]=="--verify-settings-icons")return SettingsFocusChecks.Run(args[1],true);
        if(args.Length==2&&args[0]=="--verify-settings-focus")return SettingsFocusChecks.Run(args[1]);
        if(args.Length==2&&args[0]=="--verify-settings-rebuild")return FullSettingsChecks.Rebuild(args[1]);
        if(args.Length==2&&args[0]=="--verify-dashboard")return FullSettingsChecks.Run(args[1],false,true);
        if(args.Length==2&&args[0]=="--verify-full-settings")return FullSettingsChecks.Run(args[1]);
        if(args.Length==2&&args[0]=="--preview-full-settings")return FullSettingsChecks.Run(args[1],true);
        if(args.Length==2&&args[0]=="--verify-settings-shell")return SettingsShellChecks.Run(args[1]);
        if(args.Length==2&&args[0]=="--preview-settings-shell")return SettingsShellChecks.Run(args[1],true);
        if(args.Length==1&&args[0]=="--verify-capture-stamp")return CaptureStampChecks.Run();
        if(args.Length==2&&args[0]=="--verify-spring-curves")return SpringCurveChecks.Run(args[1]);
        if(args.Length==3&&args[0]=="--verify-shader-equivalence")return ShaderEquivalenceChecks.Run(args[1],args[2]);
        if(args.Length==1&&args[0]=="--probe-media")return MediaProbeChecks.Run();
        if(args.Length==2&&args[0]=="--verify-frame-pacing")return FramePacingChecks.Run(args[1]);
        if(args.Length==1&&args[0]=="--capture-lifetime")return CaptureLifetimeChecks.Run();
        if(args.Length==1&&args[0]=="--verify-reorder-animation")return ReorderAnimationChecks.Run();
        if (Array.Exists(args, a => a == "--fixture")) return RunFixture();
        if (args.Length == 2 && args[0] == "--verify-glass-layout") return GuiChecks.Run(args[1]);
        if (args.Length == 2 && args[0] == "--verify-glassdesk-optics") return GlassDeskOpticsChecks.Run(args[1]);
        if (args.Length == 2 && args[0] == "--verify-adaptive-contrast") return AdaptiveContrastChecks.Run(args[1]);
        if (args.Length == 2 && args[0] == "--verify-redesign") return RedesignChecks.Run(args[1]);
        if (args.Length == 2 && args[0] == "--verify-four-themes") return FourThemeChecks.Run(args[1]);
        if (args.Length == 2 && args[0] == "--drop-fixture") return RunDropFixture(args[1]);
        if (args.Length == 2 && args[0] == "--launch-probe") { File.WriteAllText(args[1], "launch-ok"); return 0; }
        if (args.Length == 3 && args[0] == "--capture-window")
        {
            using var capture = new WindowFrameCapture();
            for (int attempt = 0; attempt < 30; attempt++)
            {
                using var bitmap = capture.Read(nint.Parse(args[1]), new System.Drawing.Rectangle(-32768, -32768, 65536, 65536), out var bounds);
                if (bitmap is not null)
                {
                    Console.WriteLine($"bounds={bounds} center={bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2)} copies={capture.Copies} error={capture.LastError}");
                    bitmap.Save(args[2], System.Drawing.Imaging.ImageFormat.Png); return 0;
                }
                Thread.Sleep(50);
            }
            Console.WriteLine("CAPTURE FAILED " + capture.LastError); return 1;
        }
        if (args.Length == 6 && args[0] == "--glass-capture")
        {
            using var backdrop = new GlassBackdropService();
            var bounds = new System.Drawing.Rectangle(int.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]), int.Parse(args[4]));
            var frame = backdrop.Render(FindWindow(null, "DockForWindows"), bounds, 82, 1, 154.0 / 96);
            Console.WriteLine(backdrop.LastSourceWindows);
            if (frame is null) return 1;
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder(); encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(frame));
            using var file = File.Create(args[5]); encoder.Save(file); return 0;
        }
        if (args.Length == 2 && args[0] == "--audit-icons")
        {
            using var auditIcons = new IconService();
            var pins = new SettingsService(args[1]).Load().Pins;
            int fallback = 0, dependent = 0;
            foreach (var pin in pins)
            {
                var image = auditIcons.GetAsync(pin, true).GetAwaiter().GetResult();
                bool missing = IconService.IsFallback(image);
                bool desktopLink = pin.Target.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && pin.Target.Contains("\\Desktop\\", StringComparison.OrdinalIgnoreCase);
                if (missing) fallback++; if (desktopLink) dependent++;
                Console.WriteLine($"{pin.Name}: icon={(missing ? "FALLBACK" : "OK")}, desktopDependency={desktopLink}");
            }
            Console.WriteLine($"AUDIT {pins.Count} pins; {fallback} fallback icons; {dependent} desktop dependencies");
            return fallback + dependent == 0 ? 0 : 1;
        }
        var root = Path.Combine(Environment.GetEnvironmentVariable("DOCK_TEST_ARTIFACTS") ?? Path.GetTempPath(), "run-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Check("旧界面配色统一黑白且不更改 Dock 材质",()=>{
            var s=new DockSettings{Theme=DockTheme.Glass};var original=ThemeService.Resolve(s,false,true);var accents=new HashSet<string>();
            foreach(InterfaceStyle style in Enum.GetValues<InterfaceStyle>()){s.InterfaceStyle=style;accents.Add(InterfaceStyles.Resolve(style,false).Accent);Assert(ThemeService.Resolve(s,false,true)==original,"界面配色改变了 Dock 材质");}
            Assert(accents.Count==1,"旧界面配色未统一为黑白");
        });
        Check("普通浅色深色系统主题均可实际调节圆角边框与阴影",()=>{
            foreach(var theme in new[]{DockTheme.Light,DockTheme.Dark,DockTheme.System}){
                var s=new DockSettings{Theme=theme};s.Appearance.CornerRadius=76.5;s.Appearance.BorderThickness=2.3;s.Appearance.BorderColor="#345678";s.Appearance.ShadowOpacity=.43;s.Appearance.ShadowBlur=31;s.Appearance.ShadowEnabled=false;
                var p=ThemeService.Resolve(s,false,true);Assert(p.CornerRadius==76.5&&p.BorderThickness==2.3&&!p.ShadowEnabled,"普通主题设置被忽略");
                s.Appearance.ShadowEnabled=true;p=ThemeService.Resolve(s,false,true);Assert(p.ShadowEnabled&&p.ShadowOpacity==.43&&p.ShadowBlur==31,"普通主题阴影未生效");
            }
        });
        Check("旧界面风格保存和读取时统一迁移为黑白",()=>{
            var s=new DockSettings{InterfaceStyle=InterfaceStyle.Warm};var store=new SettingsService(Path.Combine(root,"interface-styles"));store.Save(s);Assert(store.Load().InterfaceStyle==InterfaceStyle.Mono,"旧界面风格未迁移为黑白");
            s.InterfaceStyle=(InterfaceStyle)999;s.Normalize();Assert(s.InterfaceStyle==InterfaceStyle.Mono,"非法界面风格未修正");
        });
        Check("倒影已移除且所有主题不显示倒影",()=>{
            foreach(DockTheme theme in Enum.GetValues<DockTheme>()){
                var s=new DockSettings{Theme=theme,Reflections=true,GlassOpacity=0};s.Appearance.Opacity=0;
                Assert(!AppearancePolicy.ReflectionsAllowed(s)&&!AppearancePolicy.ShowReflections(s),"不应允许或显示倒影");
            }
        });
        Check("桌面默认固定且桌面隐藏与开机自启独立持久化",()=>{
            var s=new DockSettings();Assert(!s.HideOnDesktop&&!s.StartWithWindows,"新选项默认误开启");
            s.HideOnDesktop=true;s.StartWithWindows=true;s.AutoHide=false;var store=new SettingsService(Path.Combine(root,"new-behavior"));store.Save(s);var loaded=store.Load();
            Assert(loaded.HideOnDesktop&&loaded.StartWithWindows&&!loaded.AutoHide,"新选项未保存或互相耦合");
        });
        Check("开机自启正确引用程序和独立配置路径",()=>{
            var command=StartupRegistration.BuildCommand(@"D:\Program Files\dotnet.exe",@"D:\Dock folder\DockForWindows.dll",@"D:\Profile folder");
            Assert(command=="\"D:\\Program Files\\dotnet.exe\" \"D:\\Dock folder\\DockForWindows.dll\" --data-directory \"D:\\Profile folder\"","开发版启动命令错误");
            command=StartupRegistration.BuildCommand(@"D:\Dock app\DockForWindows.exe","",@"D:\User data");Assert(!command.Contains(".dll")&&command.Contains("--data-directory"),"独立版启动命令错误");
        });
        Check("启动注册可写入、读取和关闭且隔离于真实开机启动项",()=>{
            string key=@"Software\DockForWindows\Tests\"+Guid.NewGuid().ToString("N");
            try{StartupRegistration.WriteCommand("\"D:\\Fixture\\Dock.exe\"",key);Assert(StartupRegistration.ReadCommand(key)=="\"D:\\Fixture\\Dock.exe\"","启动注册未写入");StartupRegistration.WriteCommand(null,key);Assert(StartupRegistration.ReadCommand(key) is null,"关闭后注册仍存在");}
            finally{
                // Remove the fixture key and the parents it created when they are empty, leaving no trace.
                Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(key,false);
                foreach(var parent in new[]{@"Software\DockForWindows\Tests",@"Software\DockForWindows"}){using var probe=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(parent);if(probe is not null&&probe.SubKeyCount==0&&probe.ValueCount==0){probe.Close();Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(parent,false);}}
            }
        });
        Check("不规则白色图标保留对比并缓存",()=>{
            var source=RedesignChecks.Glyph(System.Windows.Media.Brushes.White);
            var icon=(System.Windows.Media.Imaging.BitmapSource)IconPresentation.Normalize(source,ItemKind.Application,true,true)!;
            Assert(icon.PixelWidth==256&&icon.PixelHeight==256,"图标尺寸未归一");
            var pixels=new byte[256*256*4];icon.CopyPixels(pixels,1024,0);int center=(128*256+128)*4,blank=(128*256+30)*4;
            Assert(pixels[center+3]>0&&pixels[blank+3]>0,"白色图标缺少可见色板");
            Assert(ReferenceEquals(source,IconPresentation.Normalize(source,ItemKind.RecycleBin,true,true)),"回收站被改动");
            Assert(ReferenceEquals(icon,IconPresentation.Normalize(source,ItemKind.Application,true,true)),"图标规范化未缓存");
        });
        Check("保留底板模式仍支持深浅色",()=>{
            var source=RedesignChecks.Glyph(System.Windows.Media.Brushes.Red);var a=(System.Windows.Media.Imaging.BitmapSource)IconPresentation.Normalize(source,ItemKind.Application,false,true)!;var b=(System.Windows.Media.Imaging.BitmapSource)IconPresentation.Normalize(source,ItemKind.Application,true,true)!;
            var pixel=new byte[4];a.CopyPixels(new System.Windows.Int32Rect(30,128,1,1),pixel,4,0);Assert(pixel[0]>230,"浅色外框不是白底");b.CopyPixels(new System.Windows.Int32Rect(30,128,1,1),pixel,4,0);Assert(pixel[0]<40,"深色外框不是黑底");
        });
        Check("衬色在用户上限内随背景明暗单调调节，零强度保持关闭", () =>
        {
            double prior = -1;
            for (int i = 0; i <= 100; i++)
            {
                double value = AdaptiveGlassAppearance.TintOpacity(.25, i / 100d);
                Assert(value >= prior && value >= .18 - 1e-8 && value <= .25, "自动衬色越界或方向反了"); prior = value;
                Assert(AdaptiveGlassAppearance.TintOpacity(0, i / 100d) == 0, "零强度仍有自动底色");
            }
            Assert(AdaptiveGlassAppearance.TintOpacity(double.NaN, 1) == 0, "异常强度不安全");
        });
        Check("明暗跟随平滑且不同刷新率下变化一致", () =>
        {
            var a = new AdaptiveGlassAppearance(); var b = new AdaptiveGlassAppearance();
            a.Advance(0, 0); b.Advance(0, 0);
            a.Advance(1, 1d / 60); Assert(a.Luminance > 0 && a.Luminance < .1, "明暗变化直接跳变");
            for (int i = 1; i < 60; i++) a.Advance(1, 1d / 60);
            for (int i = 0; i < 30; i++) b.Advance(1, 1d / 30);
            Assert(Math.Abs(a.Luminance - b.Luminance) < 1e-8, "时间平滑依赖帧率");
        });
        Check("运行点深底变亮浅底变暗且中间亮度不抖动", () =>
        {
            Assert(AdaptiveGlassAppearance.LightIndicator(.1, null), "深底没有亮点");
            Assert(!AdaptiveGlassAppearance.LightIndicator(.9, null), "浅底没有暗点");
            Assert(AdaptiveGlassAppearance.LightIndicator(.52, true) && !AdaptiveGlassAppearance.LightIndicator(.48, false), "中间灰附近反复切换");
        });
        Check("背景采样只取指定区域并正确处理透明像素", () =>
        {
            var pixels = Enumerable.Repeat((byte)255, 40 * 20 * 4).ToArray();
            for (int y = 0; y < 20; y++) for (int x = 0; x < 20; x++) { int p = (y * 40 + x) * 4; pixels[p] = pixels[p + 1] = pixels[p + 2] = 0; }
            var image = System.Windows.Media.Imaging.BitmapSource.Create(40, 20, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, 160);
            Assert(AdaptiveGlassAppearance.SampleLuminance(image, new System.Windows.Int32Rect(0, 0, 20, 20)) == 0, "暗色区域受到外部亮区污染");
            Assert(AdaptiveGlassAppearance.SampleLuminance(image, new System.Windows.Int32Rect(20, 0, 20, 20)) > .999, "亮色区域采样错误");
            Array.Clear(pixels);
            image = System.Windows.Media.Imaging.BitmapSource.Create(40, 20, 96, 96, System.Windows.Media.PixelFormats.Pbgra32, null, pixels, 160);
            Assert(AdaptiveGlassAppearance.SampleLuminance(image, new System.Windows.Int32Rect(0, 0, 40, 20)) == .5, "全透明被当成黑色背景");
        });
        Check("安装版导入设置并复制独立快捷方式", () =>
        {
            string source = Path.Combine(root, "migration-source"), destination = Path.Combine(root, "migration-target");
            Directory.CreateDirectory(Path.Combine(source, "shortcuts"));
            string oldLink = Path.Combine(source, "shortcuts", "owned.lnk"); File.WriteAllText(oldLink, "shortcut-fixture");
            var oldStore = new SettingsService(source);
            oldStore.Save(new DockSettings { Theme = DockTheme.Glass, GlassFrost = .37, GlassDistortion = .82, Pins = new() { new PinnedItem { Name = "中文应用", Target = oldLink, ManagedShortcut = oldLink, Arguments = "--sample 中文" } } });
            string original = File.ReadAllText(oldStore.SettingsPath);
            var current = new SettingsService(destination); Assert(current.TryImportFrom(source), "没有导入");
            var migrated = current.Load(); File.Delete(oldLink);
            Assert(migrated.GlassFrost == .37 && migrated.GlassDistortion == .82 && migrated.Pins[0].Name == "中文应用" && migrated.Pins[0].Arguments == "--sample 中文" && migrated.Pins[0].Target == migrated.Pins[0].ManagedShortcut && File.Exists(migrated.Pins[0].ManagedShortcut), "设置、参数或独立快捷方式丢失");
            Assert(File.ReadAllText(oldStore.SettingsPath) == original, "导入修改了原配置");
        });
        Check("安装升级保留已有用户配置", () =>
        {
            var current = new SettingsService(Path.Combine(root, "existing-profile")); current.Save(new DockSettings { Theme = DockTheme.Dark });
            string before = File.ReadAllText(current.SettingsPath);
            Assert(!current.TryImportFrom(Path.Combine(root, "migration-source")) && File.ReadAllText(current.SettingsPath) == before, "已有配置被覆盖");
        });
        Check("安装导入损坏配置不会破坏源文件", () =>
        {
            string source = Path.Combine(root, "bad-migration"); Directory.CreateDirectory(source); File.WriteAllText(Path.Combine(source, "settings.json"), "{invalid-json");
            var current = new SettingsService(Path.Combine(root, "bad-migration-target"));
            Assert(!current.TryImportFrom(source) && !File.Exists(current.SettingsPath) && File.ReadAllText(Path.Combine(source, "settings.json")) == "{invalid-json", "损坏配置被错误提交");
        });
        Check("玻璃中央区域在不同强度下都保持原比例", () =>
        {
            foreach (double amount in new[] { .1, .5, 1.0 })
                foreach (double x in new[] { 40.0, 80, 100, 130, 160 })
                {
                    var p = GlassRefraction.Offset(x, 30, 200, 60, 85, amount);
                    Assert(p.X == 0 && p.Y == 0 && p.Rim == 0, "玻璃中央仍有缩放或位移");
                }
        });
        Check("轻磨砂和透明度独立保存且不削弱折射参数", () =>
        {
            var configuration = new DockSettings { Theme = DockTheme.Glass, GlassIntensity = .8, GlassDistortion = .6, GlassFrost = .7, GlassOpacity = .4, GlassGrain = .3 };
            var storage = new SettingsService(Path.Combine(root, "glass-material")); storage.Save(configuration);
            var read = storage.Load(); var copy = new DockSettings(); copy.ApplyPreferences(read);
            Assert(copy.GlassIntensity == .8 && copy.GlassDistortion == .6 && copy.GlassFrost == .7 && copy.GlassOpacity == .4 && copy.GlassGrain == .3, "玻璃参数互相覆盖");
            read.GlassOpacity = 0; var invisible = ThemeService.Resolve(read, false, true);
            Assert(invisible.Background.A == 0 && invisible.Border.A == 0 && !invisible.ShadowEnabled, "完全透明时未去除底板");
        });
        Check("设置窗口深浅色独立于底板主题持久化", () =>
        {
            var configuration = new DockSettings { Theme = DockTheme.Glass, InterfaceTheme = InterfaceTheme.Dark };
            var storage = new SettingsService(Path.Combine(root, "interface")); storage.Save(configuration);
            var read = storage.Load(); var copy = new DockSettings(); copy.ApplyPreferences(read);
            Assert(copy.InterfaceTheme == InterfaceTheme.Dark && copy.Theme == DockTheme.Glass, "界面颜色与底板主题耦合");
        });
        Check("玻璃折射强度零时保持原背景采样", () =>
        {
            var p = GlassRefraction.Offset(20, 3, 200, 60, 85, 0);
            Assert(p.X == 0 && p.Y == 0, "零强度仍在扭曲背景");
        });
        Check("玻璃折射在上下边缘方向相反且强度连续增加", () =>
        {
            var upper = GlassRefraction.Offset(100, 6, 200, 60, 85, .4);
            var lower = GlassRefraction.Offset(100, 54, 200, 60, 85, .4);
            var stronger = GlassRefraction.Offset(100, 6, 200, 60, 85, .9);
            Assert(upper.Y < 0 && lower.Y > 0 && Math.Abs(upper.Y + lower.Y) < .001 && Math.Abs(stronger.Y) > Math.Abs(upper.Y), "折射方向或强度错误");
        });
        Check("玻璃真实像素折射保留中心并改变边缘", () =>
        {
            const int w = 200, h = 60, pad = 24, sw = w + pad * 2, sh = h + pad * 2;
            var pixels = new byte[sw * sh * 4];
            for (int y = 0; y < sh; y++) for (int x = 0; x < sw; x++) { int i = (y * sw + x) * 4; pixels[i] = (byte)(x % 256); pixels[i + 1] = (byte)(y * 2); pixels[i + 3] = 255; }
            var plain = GlassRefraction.Render(pixels, sw, sh, pad, w, h, 85, 0, 1);
            var glass = GlassRefraction.Render(pixels, sw, sh, pad, w, h, 85, 1, 1);
            var a = new byte[w * h * 4]; var b = new byte[a.Length]; plain.CopyPixels(a, w * 4, 0); glass.CopyPixels(b, w * 4, 0);
            int center = (30 * w + 100) * 4, edge = (6 * w + 100) * 4;
            Assert(Math.Abs(a[center] - b[center]) <= 1 && Math.Abs(a[center + 1] - b[center + 1]) <= 1 && Math.Abs(a[edge + 1] - b[edge + 1]) > 3 && glass.IsFrozen, $"中心/边缘采样：{a[center]},{b[center]}; {a[center + 1]},{b[center + 1]}; {a[edge + 1]},{b[edge + 1]}");
            using var imageFile = File.Create(Path.Combine(root, "glass-pixels.png"));
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder(); png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(glass)); png.Save(imageFile);
        });
        var store = new SettingsService(root);
        var settings = store.Load();
        Check("首次运行提供真实应用与回收站", () => Assert(settings.Pins.Count >= 3 && settings.Pins.Any(p => p.Kind == ItemKind.RecycleBin), "默认项目缺失"));
        Check("配置往返保存中文、顺序、位置", () =>
        {
            settings.Edge = DockEdge.Right; settings.IconSize = 62; settings.AutoHide = true;
            settings.Pins[0].Name = "中文 测试"; store.Save(settings);
            var loaded = store.Load();
            Assert(loaded.Edge == DockEdge.Right && loaded.IconSize == 62 && loaded.AutoHide && loaded.Pins[0].Name == "中文 测试", "往返数据丢失");
        });
        Check("第二次保存原子替换且保留上一版", () =>
        {
            settings.IconSize = 64; store.Save(settings);
            Assert(store.Load().IconSize == 64 && File.Exists(store.SettingsPath + ".bak"), "原子更新失败");
        });
        Check("损坏配置恢复并保留原文", () =>
        {
            File.WriteAllText(store.SettingsPath, "{invalid-json");
            var recovered = store.Load();
            Assert(recovered.Pins.Count > 0 && store.RecoveryNotice != null && Directory.GetFiles(root, "*.invalid-*").Any(f => File.ReadAllText(f) == "{invalid-json"), "未保留损坏配置");
        });
        Check("未知配置版本安全降级", () =>
        {
            File.WriteAllText(store.SettingsPath, "{\"SchemaVersion\":999}");
            Assert(store.Load().Pins.Count > 0, "未恢复默认值");
        });
        Check("配置边界与 NaN 修复", () =>
        {
            var dirty = new DockSettings { IconSize = double.NaN, Spacing = -20, Magnification = 9, Edge = (DockEdge)99, Theme = (DockTheme)99 };
            dirty.Pins.Add(new() { Target = "a", Id = "duplicate" }); dirty.Pins.Add(new() { Target = "b", Id = "duplicate" });
            dirty.Normalize();
            Assert(dirty.IconSize == 48 && dirty.Spacing == 0 && dirty.Magnification == 1.8 && dirty.Edge == DockEdge.Bottom && dirty.Theme == DockTheme.Frosted && dirty.Pins.Select(p => p.Id).Distinct().Count() == 2, "异常配置未归一化");
        });
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string executable = Path.Combine(windows, "explorer.exe");
        Check("路径标识忽略大小写及冗余路径段", () => Assert(LaunchService.Identity(executable) == LaunchService.Identity(Path.Combine(windows, "System32", "..", "EXPLORER.EXE")), "同一应用身份不一致"));
        Check("文件夹可固定", () => Assert(LaunchService.CreatePin(root).Kind == ItemKind.Folder, "文件夹类型错误"));
        Check("普通文档按文件项目固定", () =>
        {
            var path = Path.Combine(root, "note.txt"); File.WriteAllText(path, "test");
            Assert(LaunchService.CreatePin(path).Kind == ItemKind.Document, "普通文档未分类为文件");
        });
        Check("丢失目标给出错误", () =>
        {
            try { LaunchService.CreatePin(Path.Combine(root, "missing.exe")); throw new Exception("未报告目标丢失"); }
            catch (FileNotFoundException) { }
        });
        Check("快捷方式保存真实目标与来源路径", () =>
        {
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            object shortcut = ((dynamic)shell).CreateShortcut(Path.Combine(root, "中文 快捷方式.lnk"));
            try
            {
                ((dynamic)shortcut).TargetPath = executable; ((dynamic)shortcut).Arguments = "/n"; ((dynamic)shortcut).Save();
                var pin = LaunchService.CreatePin(Path.Combine(root, "中文 快捷方式.lnk"));
                Assert(pin.SourceShortcut.EndsWith(".lnk") && LaunchService.Identity(pin.Target) == LaunchService.Identity(executable) && pin.Arguments == "/n", "快捷方式目标或参数丢失");
            }
            finally { Marshal.FinalReleaseComObject(shortcut); Marshal.FinalReleaseComObject(shell); }
        });
        Check("通过 Shell 实际启动快捷方式并保留中文参数", () =>
        {
            string marker = Path.Combine(root, "中文 参数 marker.txt");
            string link = Path.Combine(root, "launch-probe.lnk");
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            object shortcut = ((dynamic)shell).CreateShortcut(link);
            try
            {
                ((dynamic)shortcut).TargetPath = Environment.ProcessPath!;
                ((dynamic)shortcut).Arguments = "\"" + typeof(Program).Assembly.Location + "\" --launch-probe \"" + marker + "\"";
                ((dynamic)shortcut).WindowStyle = 7;
                ((dynamic)shortcut).Save();
            }
            finally { Marshal.FinalReleaseComObject(shortcut); Marshal.FinalReleaseComObject(shell); }
            new LaunchService().Launch(LaunchService.CreatePin(link));
            for (int i = 0; i < 50 && !File.Exists(marker); i++) Thread.Sleep(100);
            Assert(File.Exists(marker) && File.ReadAllText(marker) == "launch-ok", "快捷方式参数或 Shell 启动失败");
        });
        using var icons = new IconService();
        Check("删除原快捷方式后仍能独立启动并保留参数", () =>
        {
            string marker = Path.Combine(root, "独立启动 标记.txt"), link = Path.Combine(root, "桌面待删除.lnk");
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            object shortcut = ((dynamic)shell).CreateShortcut(link);
            try
            {
                ((dynamic)shortcut).TargetPath = Environment.ProcessPath!;
                ((dynamic)shortcut).Arguments = "\"" + typeof(Program).Assembly.Location + "\" --launch-probe \"" + marker + "\"";
                ((dynamic)shortcut).WorkingDirectory = root; ((dynamic)shortcut).WindowStyle = 7; ((dynamic)shortcut).Save();
            }
            finally { Marshal.FinalReleaseComObject(shortcut); Marshal.FinalReleaseComObject(shell); }
            var pin = LaunchService.CreatePin(link, Path.Combine(root, "private-shortcuts"));
            File.Delete(link);
            Assert(File.Exists(pin.ManagedShortcut) && pin.WorkingDirectory == root && pin.Arguments.Contains("--launch-probe"), "没有保存独立副本或启动信息");
            new LaunchService().Launch(pin);
            for (int i = 0; i < 50 && !File.Exists(marker); i++) Thread.Sleep(100);
            Assert(File.Exists(marker), "仍然依赖已删除的原快捷方式");
        });
        Check("旧固定项的桌面快捷方式丢失时按程序路径修复", () =>
        {
            var pin = new PinnedItem { Target = Path.Combine(root, "missing-shortcut.lnk"), ExecutablePath = executable, Name = "保留名称" };
            var repaired = LaunchService.MakeIndependent(pin, Path.Combine(root, "private-shortcuts"));
            Assert(repaired.Id == pin.Id && repaired.Name == pin.Name && repaired.Target == executable && repaired.SourceShortcut == pin.Target, "旧固定项修复改变了身份或没有找到程序");
        });
        Check("已保存应用 ID 可独立于桌面快捷方式恢复", () =>
        {
            var pin = new PinnedItem { Target = Path.Combine(root, "store-app.lnk"), AppUserModelId = "Test.Package!App" };
            Assert(LaunchService.MakeIndependent(pin, root).Target == "shell:AppsFolder\\Test.Package!App", "应用ID未保存为独立入口");
        });
        Check("原快捷方式缺失时从真实程序提取图标", () =>
        {
            var pin = new PinnedItem { Target = Path.Combine(root, "missing-icon.lnk"), ExecutablePath = executable };
            var icon = icons.GetAsync(pin).GetAwaiter().GetResult();
            Assert(icon.IsFrozen && !IconService.IsFallback(icon), "没有回退到真实程序图标");
        });
        Check("失败占位图不缓存并可在资源出现后恢复", () =>
        {
            var pin = new PinnedItem { Target = Path.Combine(root, "late-icon.ico"), Kind = ItemKind.Document };
            Assert(IconService.IsFallback(icons.GetAsync(pin).GetAwaiter().GetResult()), "缺失图标没有明确占位");
            using (var stream = File.Create(pin.Target)) System.Drawing.SystemIcons.Information.Save(stream);
            Assert(!IconService.IsFallback(icons.GetAsync(pin).GetAwaiter().GetResult()), "失败占位被永久缓存");
        });
        Check("液态玻璃强度持久化且全透明仍无底板", () =>
        {
            var settingsGlass = new DockSettings { Theme = DockTheme.Glass, GlassIntensity = .8 };
            var copy = settingsGlass.Copy(); var target = new DockSettings(); target.ApplyPreferences(copy);
            Assert(target.Theme == DockTheme.Glass && target.GlassIntensity == .8, "玻璃强度未应用");
            var weak = settingsGlass.Copy(); weak.GlassIntensity = 0;
            Assert(ThemeService.Resolve(settingsGlass, false, true).Background.A == ThemeService.Resolve(weak, false, true).Background.A, "折射强度不应改变底板颜色透明度或高光");
            Assert(GlassRefraction.Offset(100, 4, 200, 60, 85, .8).Y != GlassRefraction.Offset(100, 4, 200, 60, 85, 0).Y, "强度没有影响真实背景偏折");
            settingsGlass.GlassOpacity = 0; var visuals = ThemeService.Resolve(settingsGlass, false, true);
            Assert(visuals.Background.A == 0 && !visuals.ShadowEnabled, "全透明时玻璃仍绘制底板");
        });
        Check("实时交换提交固定顺序且不移动回收站", () =>
        {
            var config = new DockSettings { Pins = new() { LaunchService.CreatePin(executable), LaunchService.CreatePin(root) } };
            var orderStore = new SettingsService(Path.Combine(root, "swap-order"));
            var vm = new DockViewModel(config, orderStore, icons);
            var order = vm.DisplayItems.Where(i => i.Pin.Kind != ItemKind.RecycleBin).Select(i => i.Pin.Id).Reverse().ToArray();
            Assert(vm.ApplyPinnedOrder(order), "交换提交失败");
            Assert(vm.DisplayItems.First().Pin.Id == order[0] && vm.DisplayItems.Last().Pin.Kind == ItemKind.RecycleBin, "交换顺序或回收站位置错误");
            Assert(orderStore.Load().Pins.Where(p => p.Kind != ItemKind.RecycleBin).Select(p => p.Id).SequenceEqual(order), "交换结果未持久化");
            Assert(!vm.ApplyPinnedOrder(new[] { "missing" }), "接受了不完整的拖动预览顺序");
        });
        Check("玻璃全透明同时移除底座边框和阴影", () =>
        {
            var config = new DockSettings { Theme = DockTheme.Glass, GlassOpacity = 0, Appearance = new() { BorderOpacity = 1, ShadowEnabled = true } };
            foreach (bool transparency in new[] { false, true })
            {
                var visual = ThemeService.Resolve(config, false, transparency);
                Assert(visual.Background.A == 0 && visual.Border.A == 0 && !visual.ShadowEnabled, "全透明仍留有底板装饰");
            }
        });
        Check("最大圆角是胶囊而不是整块椭圆", () =>
        {
            var geometry = DockSurface.CreateGeometry(new System.Windows.Size(300, 80), 100);
            Assert(geometry.FillContains(new System.Windows.Point(80, 2)) && !geometry.FillContains(new System.Windows.Point(1, 1)) && geometry.Bounds.Width == 300 && geometry.Bounds.Height == 80, "最大圆角形状或边界错误");
            var continuous = DockSurface.CreateGeometry(new System.Windows.Size(300, 80), 22);
            Assert(continuous.IsFrozen && continuous.Bounds.Width <= 300 && continuous.Bounds.Height <= 80 && continuous.FillContains(new System.Windows.Point(150, 2)), "连续圆角形状错误");
            Assert(DockSurface.CreateGeometry(new System.Windows.Size(300, 80), 99.9) is not System.Windows.Media.RectangleGeometry, "未到100%就提前变成了半圆");
            Assert(DockSurface.CreateGeometry(new System.Windows.Size(300, 80), 100) is System.Windows.Media.RectangleGeometry, "100%没有收敛到半圆端帽");
        });
        Check("倒影与弹跳配置校验和持久化", () =>
        {
            var config = new DockSettings { ReflectionOpacity = 9, ReflectionLength = -2, ReflectionGap = -1, BounceHeight = 999, BounceDuration = 1 };
            config.Normalize();
            Assert(config.ReflectionOpacity == 1 && config.ReflectionLength == .05 && config.ReflectionGap == 0 && config.BounceHeight == 64 && config.BounceDuration == 350, "动效设置未限制范围");
            var copy = config.Copy(); var target = new DockSettings(); target.ApplyPreferences(copy);
            Assert(target.Reflections && target.BounceHeight == 64 && target.ReflectionLength == .05, "动效设置未应用");
        });
        Check("波浪上浮与底边距离独立保存且保留合理默认", () =>
        {
            var config = new DockSettings();
            Assert(config.HoverLift == 12 && config.EdgeDistance == 6, "波浪和底边距离默认值错误");
            config.HoverLift = 20; config.EdgeDistance = 3;
            var target = new DockSettings(); target.ApplyPreferences(config.Copy());
            Assert(target.HoverLift == 20 && target.EdgeDistance == 3, "偏好复制丢失波浪或距离");
            var waveStore = new SettingsService(Path.Combine(root, "wave-position")); waveStore.Save(target);
            Assert(waveStore.Load().EdgeDistance == 3 && waveStore.Load().HoverLift == 20, "波浪和距离未持久化");
            config.HoverLift = double.NaN; config.EdgeDistance = double.PositiveInfinity; config.Normalize();
            Assert(config.HoverLift == 12 && config.EdgeDistance == 6, "非法偏好未恢复默认");
        });
        Check("常驻区与运行最近区分开并始终以回收站结尾", () =>
        {
            var config = new DockSettings { Pins = new() { LaunchService.CreatePin(root) } };
            var vm = new DockViewModel(config, new SettingsService(Path.Combine(root, "zones")), icons);
            vm.UpdateWindows(new[] { new TrackedWindow(new nint(456), 999, "测试应用", executable) });
            var display = vm.DisplayItems.ToArray();
            Assert(display[0].IsPinned && display[0].Pin.Kind == ItemKind.Folder && !display[1].IsPinned && display[^1].Pin.Kind == ItemKind.RecycleBin, "项目分区顺序错误");
            vm.UpdateWindows(Array.Empty<TrackedWindow>());
            Assert(vm.Items.Any(i => !i.IsPinned && !i.IsRunning), "已关闭应用没有进入最近区");
            config.ShowRecentApps = false; vm.UpdateWindows(Array.Empty<TrackedWindow>());
            Assert(vm.Items.All(i => i.IsPinned), "关闭最近应用后仍保留历史项");
        });
        Check("旧版普通主题配置迁移为磨砂并保留其他偏好", () =>
        {
            var migrationStore = new SettingsService(Path.Combine(root, "migration"));
            File.WriteAllText(migrationStore.SettingsPath, "{\"SchemaVersion\":1,\"Theme\":\"Light\",\"IconSize\":32,\"Spacing\":2,\"AutoHide\":true}");
            var migrated = migrationStore.Load();
            Assert(migrated.Theme == DockTheme.Frosted && migrated.IconSize == 32 && migrated.Spacing == 2 && migrated.AutoHide && migrated.Appearance != null, "迁移丢失原有偏好");
        });
        Check("颜色格式归一化并拒绝无效输入", () =>
        {
            Assert(ThemeAppearance.TryColor(" abc ", out var shortColor) && shortColor == "#AABBCC", "短色号未展开");
            Assert(ThemeAppearance.TryColor("#1234aB", out var color) && color == "#1234AB", "有效色号被拒绝");
            Assert(!ThemeAppearance.TryColor("##123456", out _) && !ThemeAppearance.TryColor("#GG3344", out _) && !ThemeAppearance.TryColor("#12345678", out _), "无效色号被接受");
        });
        Check("主题异常数值不会令底座消失或越界", () =>
        {
            var appearance = new ThemeAppearance { BackgroundColor = "bad-color", Opacity = -1, CornerRadius = 999, BorderThickness = double.NaN, ShadowBlur = double.PositiveInfinity, ShadowOpacity = 9 };
            appearance.Normalize();
            Assert(appearance.BackgroundColor == "#242B38" && appearance.Opacity == 0 && appearance.CornerRadius == 100 && appearance.BorderThickness == 1 && appearance.ShadowBlur == 22 && appearance.ShadowOpacity == .65, "主题数值校验失败");
        });
        Check("磨砂主题圆角阴影与浅深模式切换生效", () =>
        {
            var frosted = new DockSettings { Theme = DockTheme.Frosted, InterfaceTheme = InterfaceTheme.System, Appearance = new() { CornerRadius = 30, ShadowEnabled = false } };
            var darkVisuals = ThemeService.Resolve(frosted, true, true);
            var lightVisuals = ThemeService.Resolve(frosted, false, true);
            Assert(darkVisuals.Dark && !lightVisuals.Dark && darkVisuals.Background.R < 32 && darkVisuals.Background.A > 60 && darkVisuals.Background.A < 160 && lightVisuals.Background.R == 255 && lightVisuals.Background.A > 0 && lightVisuals.Background.A <= 110 && darkVisuals.CornerRadius == 30 && !darkVisuals.ShadowEnabled, "磨砂主题参数未传入实际视觉结果");
        });
        Check("系统关闭透明时磨砂仍保持半透明以透出高斯模糊", () =>
        {
            var config = new DockSettings { Theme = DockTheme.Frosted };
            var visuals = ThemeService.Resolve(config, false, false);
            Assert(visuals.Background.A > 0 && visuals.Background.A <= 110, "系统关闭透明时磨砂变成不透明挡住了高斯模糊");
        });
        Check("磨砂主题浅色白雾深色暗雾", () =>
        {
            var config = new DockSettings { Theme = DockTheme.Frosted, InterfaceTheme = InterfaceTheme.Light };
            var light = ThemeService.Resolve(config, true, true);
            config.InterfaceTheme = InterfaceTheme.Dark;
            var dark = ThemeService.Resolve(config, false, true);
            Assert(!light.Dark && light.Background.R == 255 && dark.Dark && dark.Background.R < 32 && dark.Background.A < 160, "磨砂浅深模式底色切换不正确");
        });
        Check("预览副本隔离主题且不共享固定列表容器", () =>
        {
            var original = new DockSettings { Pins = new() { LaunchService.CreatePin(executable) } };
            var draft = original.Copy(); draft.Theme = DockTheme.Frosted; draft.Appearance.CornerRadius = 50; draft.Pins.Clear();
            Assert(original.Theme == DockTheme.Glass && original.Appearance.CornerRadius == 22 && original.Pins.Count == 1, "编辑副本污染正式设置");
        });
        Check("主题保存往返并保留设置期间新增固定项", () =>
        {
            var preferenceStore = new SettingsService(Path.Combine(root, "preferences"));
            var original = new DockSettings { Pins = new() { LaunchService.CreatePin(executable) } };
            var vm = new DockViewModel(original, preferenceStore, icons);
            var draft = original.Copy(); draft.Theme = DockTheme.Frosted; draft.Appearance.CornerRadius = 36;
            vm.Items.Add(new DockItem(LaunchService.CreatePin(root)));
            Assert(vm.TryApplyPreferences(draft), "保存失败");
            var loaded = preferenceStore.Load();
            Assert(loaded.Theme == DockTheme.Frosted && loaded.Appearance.CornerRadius == 36 && loaded.Pins.Count(p => p.Kind != ItemKind.RecycleBin) == 2, "主题或新固定项丢失");
        });
        Check("保存失败保留正式设置和原有磁盘配置", () =>
        {
            var failureStore = new SettingsService(Path.Combine(root, "save-failure"));
            var original = new DockSettings(); failureStore.Save(original);
            var vm = new DockViewModel(original, failureStore, icons); var draft = original.Copy(); draft.Theme = DockTheme.Frosted;
            using (new FileStream(failureStore.SettingsPath + ".tmp", FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                Assert(!vm.TryApplyPreferences(draft), "文件被锁时仍报告保存成功");
            Assert(original.Theme == DockTheme.Glass && failureStore.Load().Theme == DockTheme.Glass, "失败后原配置被修改");
        });
        Check("配色预设各自独立且均为有效颜色", () =>
        {
            foreach (var name in ThemePresets.Names.Skip(1))
            {
                var appearance = ThemePresets.Create(name);
                Assert(ThemeAppearance.TryColor(appearance.BackgroundColor, out _) && ThemeAppearance.TryColor(appearance.IndicatorColor, out _), "预设颜色无效");
                var copy = ThemePresets.Create(name); copy.Opacity = .2; Assert(appearance.Opacity != .2, "预设共享可变对象");
            }
        });
        Check("Shell 图标异步提取且可跨线程访问", () =>
        {
            var icon = icons.GetAsync(LaunchService.CreatePin(executable)).GetAwaiter().GetResult();
            Assert(icon.IsFrozen && icon.Width > 0 && icon.Height > 0, "图标无效或未冻结");
        });
        Check("真实回收站图标提取", () =>
        {
            var icon = icons.GetAsync(new() { Kind = ItemKind.RecycleBin, Target = "shell:RecycleBinFolder" }).GetAwaiter().GetResult();
            Assert(icon.IsFrozen && icon.Width > 0, "回收站图标失败");
        });
        Check("重复添加、拖动排序与重启顺序", () =>
        {
            var vm = new DockViewModel(new DockSettings { ShowRunningApps = false }, new SettingsService(Path.Combine(root, "view-model")), icons);
            vm.AddAsync(new[] { executable, root, executable }).GetAwaiter().GetResult();
            Assert(vm.Items.Count(i => i.Pin.Kind != ItemKind.RecycleBin) == 2, "重复添加未去重");
            vm.Reorder(vm.Items.First(i => i.Pin.Kind == ItemKind.Application), vm.Items.First(i => i.Pin.Kind == ItemKind.Folder));
            var restored = new SettingsService(Path.Combine(root, "view-model")).Load();
            Assert(restored.Pins.First(p => p.Kind != ItemKind.RecycleBin).Kind == ItemKind.Folder && restored.Pins.Count(p => p.Kind != ItemKind.RecycleBin) == 2, "顺序未持久化");
        });
        Check("窗口状态、取消固定、重新固定、退出清理", () =>
        {
            var config = new DockSettings { ShowRunningApps = true, Pins = new() { LaunchService.CreatePin(executable) } };
            var vm = new DockViewModel(config, new SettingsService(Path.Combine(root, "windows")), icons);
            vm.UpdateWindows(new[] { new TrackedWindow(new nint(123), 999, "测试窗口", executable) });
            Assert(vm.Items[0].IsRunning && vm.Items[0].Windows.Count == 1, "运行状态不匹配");
            var applicationItem = vm.Items[0]; vm.Remove(applicationItem); Assert(!applicationItem.IsPinned && config.Pins.Count(p => p.Kind != ItemKind.RecycleBin) == 0, "取消固定删除了运行项或仍被保存");
            vm.Pin(applicationItem); Assert(applicationItem.IsPinned && config.Pins.Count(p => p.Kind != ItemKind.RecycleBin) == 1, "重新固定失败");
            vm.Remove(applicationItem); vm.UpdateWindows(Array.Empty<TrackedWindow>()); Assert(vm.Items.Count(i => i.Pin.Kind != ItemKind.RecycleBin) == 0, "运行项未清理");
        });
        Check("不将文件夹当成 Explorer 运行实例", () =>
        {
            var config = new DockSettings { ShowRunningApps = false, Pins = new() { LaunchService.CreatePin(root) } };
            var vm = new DockViewModel(config, store, icons);
            vm.UpdateWindows(new[] { new TrackedWindow(new nint(123), 999, "Folder", executable) });
            Assert(!vm.Items[0].IsRunning, "文件夹被误标为应用");
        });
        Check("放大曲线连续、对称且边缘回归", () =>
        {
            Assert(DockMath.Scale(0, 2.4, 1.5) == 1.5 && DockMath.Scale(2.4, 2.4, 1.5) == 1, "曲线端点错误");
            double previous = 1.5;
            for (double x = 0; x <= 3; x += .01) { var scale = DockMath.Scale(x, 2.4, 1.5); Assert(scale <= previous + 1e-8 && scale >= 1, "曲线非单调"); previous = scale; }
        });
        Check("动画对不同帧率保持相近时长", () =>
        {
            double a = 1, b = 1;
            for (int i = 0; i < 30; i++) a = DockMath.Step(a, 1.5, 1d / 60);
            for (int i = 0; i < 60; i++) b = DockMath.Step(b, 1.5, 1d / 120);
            Assert(Math.Abs(a - b) < .000001 && a > 1.49, "帧率改变动画时长");
        });
        Check("真实 Windows 窗口枚举排除自身", () =>
        {
            var snapshot = WindowTracker.Snapshot();
            Assert(snapshot.All(w => w.ProcessId != Environment.ProcessId && w.Handle != 0 && w.ExecutablePath.Length > 0), "枚举包含自身或无效窗口");
            Console.WriteLine("INFO Visible application windows: " + snapshot.Count);
        });
        Check("媒体时间轴连续推进、暂停与倍速",()=>{
            var p=TimeSpan.FromSeconds(10);var d=TimeSpan.FromSeconds(300);
            Assert(MediaControlService.PositionAt(p,d,true,1,75)==TimeSpan.FromSeconds(85),"long intervals must not freeze at 60 seconds");
            Assert(MediaControlService.PositionAt(p,d,false,1,75)==p,"paused timeline must not drift");
            Assert(MediaControlService.PositionAt(p,d,true,2,3)==TimeSpan.FromSeconds(16),"playback rate must propagate");
            Assert(MediaControlService.PositionAt(p,d,true,1,500)==d,"position clamps at end");
            Assert(MediaControlService.PositionAt(p,TimeSpan.Zero,true,1,10)==TimeSpan.Zero,"unknown duration must not invent progress");
            (string Track,bool Playing,TimeSpan RawPos,DateTimeOffset LastUpdated,TimeSpan EffectivePos,DateTimeOffset ObservedUtc)? clock=null;
            var t0=new DateTimeOffset(2026,12,25,12,0,0,TimeSpan.Zero);
            var pos1=MediaControlService.ResolveTimelinePosition("trackA",true,TimeSpan.FromSeconds(10),d,1,t0,t0.AddSeconds(20),ref clock);
            Assert(Math.Abs(pos1.TotalSeconds-30)<.01,$"正常播放应推算到30秒: {pos1.TotalSeconds}");
            var posPaused=MediaControlService.ResolveTimelinePosition("trackA",false,TimeSpan.FromSeconds(10),d,1,t0,t0.AddSeconds(80),ref clock);
            var held=posPaused;
            var posResumed=MediaControlService.ResolveTimelinePosition("trackA",true,TimeSpan.FromSeconds(10),d,1,t0,t0.AddSeconds(140),ref clock);
            Assert(Math.Abs(posResumed.TotalSeconds-held.TotalSeconds)<.01,$"暂停后恢复且播放器未刷新时间戳时不应叠加暂停时长跳飞: held={held.TotalSeconds}, resumed={posResumed.TotalSeconds}");
            var posAfterPlay=MediaControlService.ResolveTimelinePosition("trackA",true,TimeSpan.FromSeconds(10),d,1,t0,t0.AddSeconds(145),ref clock);
            Assert(Math.Abs(posAfterPlay.TotalSeconds-(held.TotalSeconds+5))<.01,$"恢复播放后应按实际播放秒数继续推进: {posAfterPlay.TotalSeconds}");
            // PlaybackRate==0 or frozen heartbeat with identical non-zero RawPos must still advance instead of freezing lyrics.
            var posZeroRate=MediaControlService.ResolveTimelinePosition("trackA",true,TimeSpan.FromSeconds(10),d,0,t0,t0.AddSeconds(150),ref clock);
            Assert(Math.Abs(posZeroRate.TotalSeconds-(posAfterPlay.TotalSeconds+5))<.01,$"倍速为0时应按1x正常推进而非卡住: {posZeroRate.TotalSeconds}");
            var posFrozenHb=MediaControlService.ResolveTimelinePosition("trackA",true,TimeSpan.FromSeconds(10),d,1,t0.AddSeconds(154),t0.AddSeconds(154),ref clock);
            Assert(Math.Abs(posFrozenHb.TotalSeconds-(posZeroRate.TotalSeconds+4))<.01,$"播放器重复上报同一旧位置心跳时不应把歌词拉回卡死: {posFrozenHb.TotalSeconds}");
            // Advancing rawPos with a stuck LastUpdatedTime must not double-count (nowUtc - lastUpdated) on top of rawPos.
            var posStaleStamp=MediaControlService.ResolveTimelinePosition("trackA",true,TimeSpan.FromSeconds(52),d,1,t0.AddSeconds(154),t0.AddSeconds(170),ref clock);
            Assert(Math.Abs(posStaleStamp.TotalSeconds-52)<.01,$"播放器更新位置但未刷新时间戳时不应叠加旧时间差导致歌词超前: {posStaleStamp.TotalSeconds}");
            // Switching track while TimelineProperties still carries the previous track's stale position/timestamp must start at 0.
            var posSwitchStale=MediaControlService.ResolveTimelinePosition("trackB",true,TimeSpan.FromSeconds(52),d,1,t0.AddSeconds(154),t0.AddSeconds(171),ref clock);
            Assert(posSwitchStale==TimeSpan.Zero,$"切歌瞬间时间线尚未刷新时不应沿用上一首进度: {posSwitchStale.TotalSeconds}");

            var emphasisLine=new LyricLine(TimeSpan.Zero,"Harder when it's cold"){
                End=TimeSpan.FromSeconds(5),
                Words=new[]{
                    new LyricWord(TimeSpan.FromSeconds(0),TimeSpan.FromSeconds(0.8),"Harder "),
                    new LyricWord(TimeSpan.FromSeconds(0.8),TimeSpan.FromSeconds(1.4),"when "),
                    new LyricWord(TimeSpan.FromSeconds(1.4),TimeSpan.FromSeconds(2.0),"it's "),
                    new LyricWord(TimeSpan.FromSeconds(2.0),TimeSpan.FromSeconds(4.5),"cold")
                }
            };
            var lyricView=new SingingLyricLine{MaxLines=2,HorizontalInset=10,FontSize=14,Width=155,Height=48};
            lyricView.Update(emphasisLine,emphasisLine.Text,2500,true,5000);
            lyricView.Measure(new System.Windows.Size(155,48));
            lyricView.Arrange(new System.Windows.Rect(0,0,155,48));
            var lFlags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            var wordsArr=(Array)typeof(SingingLyricLine).GetField("_words",lFlags)!.GetValue(lyricView)!;
            var lastWord=wordsArr.GetValue(wordsArr.Length-1)!;
            var glyphsArr=(Array)lastWord.GetType().GetField("Glyphs",lFlags)!.GetValue(lastWord)!;
            int firstRow=(int)glyphsArr.GetValue(0)!.GetType().GetField("Row",lFlags)!.GetValue(glyphsArr.GetValue(0))!;
            for(int gi=1;gi<glyphsArr.Length;gi++){
                var g=glyphsArr.GetValue(gi)!;
                int row=(int)g.GetType().GetField("Row",lFlags)!.GetValue(g)!;
                Assert(row==firstRow,$"英文单词 'cold' 被拆到了不同行: firstRow={firstRow}, glyph[{gi}].Row={row}");
            }
            var yrcSample="""
            [43650,1080](43650,210,0)And (43860,150,0)I (44010,270,0)was (44280,450,0)like
            [44730,3630](44730,840,0)Baby(45570,30,0), (45600,690,0)baby(46290,0,0), (46290,720,0)baby(47010,60,0), (47070,870,0)oh (47940,420,0)like
            [49260,2820](49260,750,0)Baby(50010,0,0), (50010,690,0)baby(50700,0,0), (50700,540,0)baby(51240,0,0), (51240,390,0)no (51630,450,0)like
            """;
            var parsedYrc=MediaLyricsService.ParseYrc(yrcSample);
            Assert(parsedYrc.Lines.Count==3&&parsedYrc.Lines[1].Text=="Baby, baby, baby, oh like",$"含0ms标点token的YRC行不应被丢弃: count={parsedYrc.Lines.Count}");

            Assert(MediaPlayerAdapters.Identify("KuGou.exe")==MediaPlayerKind.KuGou,"未能识别酷狗音乐进程");
            Assert(PlayerAudioService.Matches("KuGou.exe",@"C:\Program Files\KuGou\KuGou.exe",""),"音频会话未能匹配酷狗音乐");
            var krcSample="""
            [offset:100]
            [9034,1302]<0,210,0>We <210,154,0>were <364,261,0>staying <625,282,0>in <907,395,0>Paris
            [11466,1307]<0,188,0>To <188,172,0>get <360,162,0>away <522,0,0>, <522,178,0>from
            """;
            var krcBytes=EncodeKrcFixture(krcSample);
            var decodedKrc=KuGouLyricsReader.DecodeKrcBytes(krcBytes);
            Assert(decodedKrc is not null&&decodedKrc.Contains("staying"),"酷狗 .krc 二进制解码失败");
            var parsedKrc=KuGouLyricsReader.ParseKrcText(decodedKrc!);
            Assert(parsedKrc.Lines.Count==2&&parsedKrc.Lines[0].Text=="We were staying in Paris"&&parsedKrc.Lines[0].Words.Count==5&&parsedKrc.Lines[0].At==TimeSpan.FromMilliseconds(9134),$"酷狗 .krc 逐字解析不正确: count={parsedKrc.Lines.Count}");
            Assert(parsedKrc.Lines[1].Words.Count==5,"酷狗 .krc 0ms 标点行不应被丢弃");
        });
        Check("界面异常偶发时恢复，连续出错或致命错误时退出",()=>{
            var policy=new UiFaultPolicy(3,60_000);var fault=new InvalidOperationException("fixture");
            Assert(policy.ShouldRecover(fault,0)&&policy.ShouldRecover(fault,1_000),"偶发错误未恢复");
            Assert(!policy.ShouldRecover(fault,2_000),"一分钟内第三次错误仍在恢复");
            Assert(policy.ShouldRecover(fault,200_000),"时间窗口过后未重新允许恢复");
            Assert(!new UiFaultPolicy().ShouldRecover(new OutOfMemoryException(),0),"内存不足仍尝试恢复");
            Assert(UiFaultPolicy.IsFatal(new System.Reflection.TargetInvocationException(new AccessViolationException())),"包装后的致命错误未识别");
        });
        Check("低级鼠标钩子运行在独立线程并可干净退出",()=>{
            int calls=0;var hook=new LowLevelMouseHook((_,_,_)=>{Interlocked.Increment(ref calls);return false;},"DockForWindows.TestHook");
            Assert(hook.Active,"钩子未安装");hook.Dispose();Assert(!hook.Active,"释放后钩子仍在");
            hook.Dispose();
        });
        Check("桌面抽屉支持用户桌面与公共桌面项目及提权清单校验",()=>{
            string userDesktop=Path.Combine(root,"user-desktop"),publicDesktop=Path.Combine(root,"public-desktop"),otherDir=Path.Combine(root,"other");
            Directory.CreateDirectory(userDesktop);Directory.CreateDirectory(publicDesktop);Directory.CreateDirectory(otherDir);
            string userFile=Path.Combine(userDesktop,"Note.txt"),pubFile=Path.Combine(publicDesktop,"iTunes.lnk"),iniFile=Path.Combine(publicDesktop,"desktop.ini"),otherFile=Path.Combine(otherDir,"Outside.lnk");
            File.WriteAllText(userFile,"u");File.WriteAllText(pubFile,"p");File.WriteAllText(iniFile,"i");File.WriteAllText(otherFile,"o");
            Assert(DesktopDrawerAttributes.IsDesktopEntry(userFile,userDesktop,publicDesktop),"未接受用户桌面文件");
            Assert(DesktopDrawerAttributes.IsDesktopEntry(pubFile,userDesktop,publicDesktop),"未接受公共桌面文件");
            Assert(!DesktopDrawerAttributes.IsDesktopEntry(iniFile,userDesktop,publicDesktop),"误接受了 desktop.ini");
            Assert(!DesktopDrawerAttributes.IsDesktopEntry(otherFile,userDesktop,publicDesktop),"误接受了非桌面文件");
            string manifest=Path.Combine(root,"drawer-manifest.json");
            var hidden=(int)(FileAttributes.Archive|FileAttributes.Hidden|FileAttributes.System);
            File.WriteAllText(manifest,System.Text.Json.JsonSerializer.Serialize(new[]{new DesktopDrawerAttributes.AttributeChange(pubFile,hidden)}));
            Assert(DesktopDrawerAttributes.ApplyFromManifest(manifest,userDesktop,publicDesktop)==0,"提权清单未生效");
            Assert((File.GetAttributes(pubFile)&(FileAttributes.Hidden|FileAttributes.System))==(FileAttributes.Hidden|FileAttributes.System),"公共桌面文件未隐藏");
            File.WriteAllText(manifest,System.Text.Json.JsonSerializer.Serialize(new[]{new DesktopDrawerAttributes.AttributeChange(pubFile,(int)FileAttributes.Archive)}));
            Assert(DesktopDrawerAttributes.ApplyFromManifest(manifest,userDesktop,publicDesktop)==0,"提权清单恢复失败");
            Assert((File.GetAttributes(pubFile)&(FileAttributes.Hidden|FileAttributes.System))==0,"公共桌面文件未恢复可见");
            File.WriteAllText(manifest,System.Text.Json.JsonSerializer.Serialize(new[]{new DesktopDrawerAttributes.AttributeChange(otherFile,hidden)}));
            Assert(DesktopDrawerAttributes.ApplyFromManifest(manifest,userDesktop,publicDesktop)!=0,"提权清单未拒绝非桌面路径");
            Assert((File.GetAttributes(otherFile)&FileAttributes.Hidden)==0,"非桌面文件被错误修改");
            string dotnetArgs=DesktopDrawerAttributes.BuildElevatedArguments(@"D:\dotnet.exe",@"D:\DockForWindows.dll",manifest);
            string exeArgs=DesktopDrawerAttributes.BuildElevatedArguments(@"D:\DockForWindows.exe",@"D:\DockForWindows.dll",manifest);
            Assert(dotnetArgs.Contains("DockForWindows.dll")&&dotnetArgs.Contains("--apply-drawer-attributes"),"dotnet 模式提权参数错误");
            Assert(!exeArgs.Contains("DockForWindows.dll")&&exeArgs.Contains("--apply-drawer-attributes"),"独立版提权参数错误");
        });
        Check("窗口命中区域在隐藏与透明边缘时真正裁剪 Win32 区域",()=>{
            var probe=new System.Windows.Window{Width=300,Height=140,WindowStyle=System.Windows.WindowStyle.None,ResizeMode=System.Windows.ResizeMode.NoResize,ShowInTaskbar=false,ShowActivated=false,Left=-32000,Top=-32000};
            var helper=new System.Windows.Interop.WindowInteropHelper(probe);
            nint hwnd=helper.EnsureHandle();
            try{
                ComposedPopupSurface.SetHitRegion(probe,empty:true);
                int kind=GetWindowRgnBox(hwnd,out var box);
                Assert(kind==1,"隐藏状态未将 Win32 窗口区域清空为 NULLREGION");
                var visible=new System.Windows.Int32Rect(20,70,260,64);
                ComposedPopupSurface.SetHitRegion(probe,empty:false,visible);
                kind=GetWindowRgnBox(hwnd,out box);
                Assert(kind==2&&box.Left==20&&box.Top==70&&box.Right==280&&box.Bottom==134,"可见状态未按实际底板区域裁剪透明上方留白");
                ComposedPopupSurface.SetHitRegion(probe,empty:false,visible,new System.Windows.Int32Rect(40,75,5,5));
                kind=GetWindowRgnBox(hwnd,out box);
                Assert(kind==3,"阴影/圆角外缘未扣出指针穿透孔");
            }finally{probe.Close();}
        });
        Check("程序坞切歌开头展示歌名与歌手，并在进入歌词后平滑切换",()=>{
            using var player=new DockMusicPlayer(_=>Task.CompletedTask,_=>{},()=>{},_=>{});
            player.Configure(50,false,false,showLyrics:true);
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            var intro=(System.Windows.Controls.StackPanel)typeof(DockMusicPlayer).GetField("_trackIntro",flags)!.GetValue(player)!;
            var title=(System.Windows.Controls.TextBlock)typeof(DockMusicPlayer).GetField("_introTitle",flags)!.GetValue(player)!;
            var artist=(System.Windows.Controls.TextBlock)typeof(DockMusicPlayer).GetField("_introArtist",flags)!.GetValue(player)!;
            var lyric=(System.Windows.UIElement)typeof(DockMusicPlayer).GetField("_lyricsLine",flags)!.GetValue(player)!;
            var lyricsA=MediaLyricsService.Parse("[00:01.00]第一首歌词",null,false);
            var songA=new DockForWindows.Services.MediaState("旧歌","歌手A",true,true,true,true,null,TimeSpan.FromSeconds(20),TimeSpan.FromSeconds(180),true){SourceApp="test.exe",Lyrics=lyricsA};
            player.Update(songA);
            Assert(intro.Opacity==0&&lyric.Opacity==1,"中途接入正在播放的歌曲应直接显示歌词");
            var lyricsB=MediaLyricsService.Parse("[00:10.00]新歌第一句",null,false);
            var songB=new DockForWindows.Services.MediaState("晴天","周杰伦",true,true,true,true,null,TimeSpan.FromSeconds(1),TimeSpan.FromSeconds(240),true){SourceApp="test.exe",Lyrics=lyricsB};
            player.Update(songB);
            Assert(player.LyricsProgress==1&&intro.Opacity==1&&lyric.Opacity==0,"切换到下一首时开头应展示歌名与歌手");
            Assert(title.Text=="晴天"&&artist.Text=="周杰伦"&&artist.Visibility==System.Windows.Visibility.Visible,"开头展示的歌名与歌手内容不正确");
            typeof(DockMusicPlayer).GetField("_trackIntroUntil",flags)!.SetValue(player,-1000d);
            player.Update(songB with{Position=TimeSpan.FromSeconds(6)});
            Assert(intro.Opacity==1&&lyric.Opacity==0,"第一句歌词尚未开始前应继续保持歌名与歌手展示");
            player.Update(songB with{Position=TimeSpan.FromSeconds(11)});
            Assert(intro.Opacity==0&&lyric.Opacity==1,"进入正式歌词时间后应切回歌词显示");
        });
        Check("跨版本节日彩蛋引擎支持日期匹配、云端拉取、自定义图片缓存与单期收起恢复",()=>{
            Assert(HolidayEasterEggService.TryMatchDateRange("12-24","12-26",new DateTime(2026,12,25),out var y1)&&y1=="2026","年度圣诞日期未命中");
            Assert(!HolidayEasterEggService.TryMatchDateRange("12-24","12-26",new DateTime(2026,12,28),out _),"非节日期间不应命中");
            Assert(HolidayEasterEggService.TryMatchDateRange("12-31","01-02",new DateTime(2026,12,31),out var nyA)&&
                   HolidayEasterEggService.TryMatchDateRange("12-31","01-02",new DateTime(2027,1,1),out var nyB)&&nyA=="2026"&&nyB=="2026","跨年日期区间未统一到同一节日季标识");
            Assert(HolidayEasterEggService.TryMatchDateRange("2027-02-05","2027-02-12",new DateTime(2027,2,6),out var lunar)&&lunar=="2027","指定年份农历节日区间未命中");

            var s1=new DockSettings{ShowHolidayEasterEggs=false};
            var s2=new DockSettings();s2.ApplyPreferences(s1);
            Assert(!s2.ShowHolidayEasterEggs,"节日彩蛋开关未随偏好复制保存");

            string holidayData=Path.Combine(root,"holiday-test");
            byte[] customPng=HolidayArtwork.RenderPng(HolidayArtwork.BuildSantaHat(System.Windows.Media.Color.FromRgb(232,74,95),System.Windows.Media.Color.FromRgb(46,158,107)),64);
            string remoteManifestJson="""
            {
              "version": 20990101,
              "events": [
                {
                  "id": "custom-xmas",
                  "enabled": true,
                  "start": "12-24",
                  "end": "12-26",
                  "preset": "christmas",
                  "dockIcon": "remote-hat.png",
                  "titleZh": "云端圣诞彩蛋",
                  "messageZh": "远端热更新生效",
                  "launchpadBadgeZh": "圣诞限定 ✨"
                }
              ]
            }
            """;

            using var listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
            listener.Start();
            int port=((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            using var serverCts=new CancellationTokenSource();
            var serverTask=Task.Run(async()=>{
                while(!serverCts.IsCancellationRequested){
                    System.Net.Sockets.TcpClient client;
                    try{client=await listener.AcceptTcpClientAsync(serverCts.Token);}catch{break;}
                    _ = Task.Run(async()=>{
                        using(client)using(var stream=client.GetStream()){
                            var buf=new byte[2048];
                            int n=await stream.ReadAsync(buf);
                            string req=System.Text.Encoding.ASCII.GetString(buf,0,Math.Max(0,n));
                            byte[] body=req.Contains("remote-hat.png")?customPng:System.Text.Encoding.UTF8.GetBytes(remoteManifestJson);
                            string ctype=req.Contains("remote-hat.png")?"image/png":"application/json; charset=utf-8";
                            byte[] header=System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: {ctype}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
                            await stream.WriteAsync(header);
                            await stream.WriteAsync(body);
                        }
                    });
                }
            });
            try{
                using var service=new HolidayEasterEggService(holidayData,()=>new DateTime(2026,12,25));
                service.SyncRemoteAndEvaluateAsync(new[]{ $"http://127.0.0.1:{port}/manifest.json" }).GetAwaiter().GetResult();
                Assert(service.Current is not null&&service.Current.Config.Id=="custom-xmas"&&service.Current.Title=="云端圣诞彩蛋","客户端未拉取并切换到云端新版本彩蛋");
                Assert(service.Current.DockImage is System.Windows.Media.Imaging.BitmapSource bmp&&bmp.PixelWidth==64,"客户端未下载解码云端自定义挂件图片");
                Assert(service.ShouldAutoPopup(service.Current),"当期首次触发应允许自动弹出祝福气泡");
                service.MarkPopupSeen(service.Current.SeasonKey);
                Assert(!service.ShouldAutoPopup(service.Current),"同一节日季已展示后不应重复自动打扰");
                string season=service.Current.SeasonKey;
                service.Dismiss(season);
                Assert(service.Current is null,"用户点击收起本期彩蛋后应立即隐藏");
                service.SetEnabled(true,clearDismissedWhenEnabling:true);
                service.RefreshEvaluationAsync().GetAwaiter().GetResult();
                Assert(service.Current is not null&&service.Current.SeasonKey==season,"重新开启节日彩蛋开关后应恢复当期被收起的彩蛋");
            }finally{
                serverCts.Cancel();
                listener.Stop();
            }

            var lpFlags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            Assert(typeof(LaunchpadWindow).GetField("_holidayPillButton",lpFlags) is null&&typeof(LaunchpadWindow).GetField("_holidayCard",lpFlags) is null,"启动台不应保留右上角可点击彩蛋按钮或展开卡片");
            Assert(typeof(LaunchpadWindow).GetField("_holidaySearchTree",lpFlags) is not null,"启动台搜索框右下角应保留纯装饰圣诞树挂件");

            // Verify built-in holidays, calendar rules, artwork and preview switching.
            var builtInManifest=HolidayEasterEggService.CreateBuiltInManifest();
            Assert(builtInManifest.Events.Count==53,$"内置节日总数应为 53，实际为 {builtInManifest.Events.Count}");
            Assert(builtInManifest.Events.Select(e=>e.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count()==53,"内置节日存在重复 ID");
            foreach(var ev in builtInManifest.Events)
                foreach(var part in new[]{"title","left","right"})
                    Assert(SettingsShellWindow.LoadHolidayArtwork(ev.Id,part) is not null,$"缺少 {ev.Id} 的 {part} 素材");
            Assert(HolidayEasterEggService.SelectActiveEvent(builtInManifest,new DateTime(2027,1,1))?.Config.Id=="new-years-day","元旦主题优先级错误");
            foreach(var ev in builtInManifest.Events){
                var ac=(System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(ev.Accent);
                var sc=(System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(ev.SecondaryAccent);
                var imgA=HolidayArtwork.CreatePreset(ev.Preset,false,ac,sc);
                var imgB=HolidayArtwork.CreatePreset(ev.Preset,true,ac,sc);
                Assert(imgA is not null&&imgB is not null,$"节日预设 {ev.Id} ({ev.Preset}) 未能生成有效矢量图像");
            }
            Assert(HolidayCalendar.TryMatchRule("lunar:12-00..01-07",new DateTime(2026,2,16),out _),"2026 除夕农历规则未命中");
            Assert(HolidayCalendar.TryMatchRule("lunar:12-00..01-07",new DateTime(2026,2,17),out _),"2026 春节正月初一未命中");
            Assert(HolidayCalendar.TryMatchRule("lunar:05-05",new DateTime(2026,6,19),out _),"2026 端午节未命中");
            Assert(HolidayCalendar.TryMatchRule("lunar:08-15",new DateTime(2026,9,25),out _),"2026 中秋节未命中");
            Assert(HolidayCalendar.TryMatchRule("solar:lichun",new DateTime(2026,2,4),out _),"2026 立春节气未命中");
            Assert(HolidayCalendar.TryMatchRule("solar:qingming",new DateTime(2026,4,5),out _),"2026 清明节气未命中");
            Assert(HolidayCalendar.TryMatchRule("solar:dongzhi",new DateTime(2026,12,22),out _),"2026 冬至节气未命中");
            Assert(HolidayCalendar.TryMatchRule("easter",new DateTime(2026,4,5),out _),"2026 复活节未命中");
            Assert(HolidayCalendar.TryMatchRule("nth:05-0-2",new DateTime(2026,5,10),out _),"2026 母亲节未命中");
            Assert(HolidayCalendar.TryMatchRule("nth:06-0-3",new DateTime(2026,6,21),out _),"2026 父亲节未命中");
            Assert(HolidayCalendar.TryMatchRule("nth:11-4-4",new DateTime(2026,11,26),out _),"2026 感恩节未命中");
            using(var previewSvc=new HolidayEasterEggService(Path.Combine(root,"holiday-preview-test"),()=>new DateTime(2026,7,15))){
                previewSvc.RefreshEvaluationAsync().GetAwaiter().GetResult();
                previewSvc.SetPreviewHolidayAsync("dia-de-muertos").GetAwaiter().GetResult();
                Assert(previewSvc.Current is not null&&previewSvc.Current.Config.Id=="dia-de-muertos","手动预览亡灵节未生效");
                previewSvc.SetPreviewHolidayAsync(null).GetAwaiter().GetResult();
                Assert(previewSvc.PreviewHolidayId is null,"恢复自动后 PreviewHolidayId 应清空");
            }

            string dockHolidayDir=Path.Combine(root,"holiday-dock-pos");
            Directory.CreateDirectory(Path.Combine(dockHolidayDir,"holiday"));
            using var icons=new IconService();
            var cfg=new DockSettings{Theme=DockTheme.Glass,Animations=false,IconSize=40,Spacing=2,Magnification=1.2,EdgeDistance=9,AutoHide=false,HideWhenFullscreen=false,HideOnDesktop=false,ShowRunningApps=false,ShowRecentApps=false,ShowDockMusicLyrics=false,ShowHolidayEasterEggs=true,InterfaceAccent="#007AFF"};
            cfg.Appearance.CornerRadius=69.5;
            var vm=new DockViewModel(cfg,new SettingsService(dockHolidayDir),icons);
            using var tracker=new WindowTracker(System.Windows.Threading.Dispatcher.CurrentDispatcher);
            var dock=new DockWindow(vm,tracker);
            SettingsWindow? settings=null;
            try{
                dock.Show();
                Pump(220);
                dock.SetPreviewHoliday("spring-festival");
                Pump(220);
                var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
                var ornament=(System.Windows.Controls.Button)typeof(DockWindow).GetField("_holidayOrnament",flags)!.GetValue(dock)!;
                Assert(ornament.Visibility==System.Windows.Visibility.Collapsed,"程序坞左上角节日装饰物应已移除并保持隐藏");

                settings=new SettingsWindow(dock,new Palette(cfg),cfg.Copy(),page:3);
                settings.Show();
                Pump(240);
                System.Windows.FrameworkElement? FindId(System.Windows.DependencyObject obj,string id){
                    if(obj is System.Windows.FrameworkElement fe&&System.Windows.Automation.AutomationProperties.GetAutomationId(fe)==id)return fe;
                    int count=System.Windows.Media.VisualTreeHelper.GetChildrenCount(obj);
                    for(int i=0;i<count;i++){var hit=FindId(System.Windows.Media.VisualTreeHelper.GetChild(obj,i),id);if(hit is not null)return hit;}
                    return null;
                }
                var topDecor=FindId(settings,"settings-holiday-top-decor");
                var sideCard=FindId(settings,"settings-holiday-sidebar-card");
                var rail=FindId(settings,"settings-holiday-rail");
                var bottomStrip=FindId(settings,"settings-holiday-bottom-strip");
                var picker=FindId(settings,"holiday-preview-picker");
                var toastBtn=FindId(settings,"holiday-preview-toast");
                Assert(topDecor is not null&&topDecor.Visibility==System.Windows.Visibility.Visible,"设置窗顶栏左右节日装饰未显示");
                Assert(sideCard is null&&bottomStrip is null,"不应恢复旧版节日挂卡或祝福条");
                Assert(rail is not null&&rail.IsVisible&&rail.ActualWidth<=167&&rail.ActualHeight<=93,"春节侧栏小篆装饰应显示在导航留白内");
                Assert(topDecor is System.Windows.Controls.Grid header&&header.Children.Count==3,"顶栏只应有标题和左右两张贴纸");
                Assert(picker is null&&toastBtn is null,"设置页应已移除节日预览下拉与祝福弹窗按钮，仅保留总开关");
                Assert(typeof(DockWindow).Assembly.GetType("DockForWindows.Views.HolidayGreetingPopup") is null,"祝福弹窗类应已移除");
                var holidayTitle=FindId(settings,"settings-holiday-title") as System.Windows.Controls.Image;
                Assert(holidayTitle?.Source is not null&&holidayTitle.IsVisible,"节日标题图未显示");
                Assert(FindId(settings,"settings-app-title")?.Visibility==System.Windows.Visibility.Collapsed,"节日标题与常规标题重叠");
                var accentColor=(System.Windows.Media.Color)settings.Resources["SettingsAccentColor"];
                Assert(accentColor==System.Windows.Media.Color.FromRgb(0xD9,0x38,0x29),$"设置窗主题色未切换为春节限定色 #D93829，实际 #{accentColor.R:X2}{accentColor.G:X2}{accentColor.B:X2}");
                Assert(cfg.InterfaceAccent=="#007AFF","节日限定主题色不应覆盖用户已保存的主题色配置");
            }finally{
                settings?.ClosePermanently();
                dock.Close();
            }
        });
        Check("屏幕顶部停靠配置持久化与顶边布局定位正确", () =>
        {
            string topDir = Path.Combine(root, "top-edge-dock");
            var settingsSvc = new SettingsService(topDir);
            var cfg = new DockSettings { Edge = DockEdge.Top, EdgeDistance = 10, Theme = DockTheme.Glass, Animations = false, AutoHide = false, HideWhenFullscreen = false, HideOnDesktop = false, ShowRunningApps = false, ShowRecentApps = false, ShowHolidayEasterEggs = false };
            cfg.Normalize();
            settingsSvc.Save(cfg);
            var loaded = settingsSvc.Load();
            Assert(loaded.Edge == DockEdge.Top, $"顶部停靠枚举未持久化: {loaded.Edge}");

            using var icons = new IconService();
            var vm = new DockViewModel(loaded, settingsSvc, icons);
            using var tracker = new WindowTracker(System.Windows.Threading.Dispatcher.CurrentDispatcher);
            var dock = new DockWindow(vm, tracker);
            try
            {
                dock.Show();
                Pump(200);
                var handle = new System.Windows.Interop.WindowInteropHelper(dock).Handle;
                Assert(NativeMethods.GetWindowRect(handle, out var rect), "读取顶部程序坞窗口坐标失败");
                var area = System.Windows.Forms.Screen.FromHandle(handle).WorkingArea;
                Assert(Math.Abs(rect.Top - area.Top) <= 4, $"顶部停靠的程序坞应贴齐工作区顶部: rectTop={rect.Top}, areaTop={area.Top}");
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var strip = (DockStrip)typeof(DockWindow).GetField("_strip", flags)!.GetValue(dock)!;
                Assert(!strip.Vertical && strip.TopEdge, "顶部停靠时 DockStrip 应保持水平且 TopEdge=true");
            }
            finally
            {
                dock.Close();
            }
        });
        Check("彩色 Emoji 渲染器输出真实彩色像素且内置微信支付宝收款码可加载", () =>
        {
            foreach (string emoji in new[] { "☕", "🎉", "💛", "🚀" })
            {
                var bmp = ColorEmojiRenderer.Render(emoji, 36);
                Assert(bmp is not null && bmp.PixelWidth == 36 && bmp.PixelHeight == 36, $"彩色 Emoji 渲染失败: {emoji}");
                var pixels = new byte[36 * 36 * 4];
                bmp!.CopyPixels(pixels, 36 * 4, 0);
                int colored = 0;
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    byte b = pixels[i], g = pixels[i + 1], r = pixels[i + 2], a = pixels[i + 3];
                    if (a > 64 && (Math.Abs(r - g) > 12 || Math.Abs(g - b) > 12)) colored++;
                }
                Assert(colored > 15, $"Emoji 渲染结果为黑白而非彩色: {emoji}, coloredPixels={colored}");
            }
            foreach (string name in new[] { "DonateWeChat.jpg", "DonateAlipay.jpg" })
            {
                var uri = new Uri("pack://application:,,,/DockForWindows;component/Assets/" + name, UriKind.Absolute);
                var info = System.Windows.Application.GetResourceStream(uri);
                Assert(info is not null, $"缺少内置收款码资源: {name}");
                using var stream = info!.Stream;
                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                bmp.BeginInit(); bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; bmp.StreamSource = stream; bmp.EndInit();
                Assert(bmp.PixelWidth >= 200 && bmp.PixelHeight >= 200, $"收款码尺寸异常: {name} ({bmp.PixelWidth}x{bmp.PixelHeight})");
            }
        });
        Check("内置思源黑体（Noto Sans SC）资源打包完整且全局字体链生效", () =>
        {
            string fontPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", "NotoSansSC-VF.ttf");
            Assert(File.Exists(fontPath), $"缺少随包部署的思源黑体文件: {fontPath}");
            long fontBytes = new FileInfo(fontPath).Length;
            Assert(fontBytes > 10_000_000, $"思源黑体字体文件体积异常: {fontBytes}");
            Assert(DesignSystem.TextFont.Source.Contains("#Noto Sans SC", StringComparison.Ordinal), $"TextFont 未指向思源黑体: {DesignSystem.TextFont.Source}");
            Assert(DesignSystem.DisplayFont.Source.Contains("#Noto Sans SC", StringComparison.Ordinal), $"DisplayFont 未指向思源黑体: {DesignSystem.DisplayFont.Source}");
            var embedded = System.Windows.Media.Fonts.GetFontFamilies(DesignSystem.FontDirectoryUri, "./");
            var noto = embedded.FirstOrDefault(f => f.Source.Contains("Noto Sans SC", StringComparison.Ordinal));
            Assert(noto is not null, "WPF 未能从文件目录加载 Noto Sans SC");
            var weights = noto!.GetTypefaces().Select(t => t.Weight).Distinct().ToList();
            Assert(weights.Contains(System.Windows.FontWeights.Normal) && weights.Contains(System.Windows.FontWeights.Bold), $"思源黑体缺少常规或粗体字重: {string.Join(",", weights)}");
            string nunitoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", "Nunito-VF.ttf");
            Assert(File.Exists(nunitoPath), $"缺少随包部署的 Nunito 圆体文件: {nunitoPath}");
            Assert(DesignSystem.TextFont.Source.Contains("#Nunito", StringComparison.Ordinal) && DesignSystem.DisplayFont.Source.Contains("#Nunito", StringComparison.Ordinal), "全局 TextFont/DisplayFont 未优先指向圆体 Nunito");
            var nunito = embedded.FirstOrDefault(f => f.Source.Contains("Nunito", StringComparison.Ordinal));
            Assert(nunito is not null, "WPF 未能从文件目录加载 Nunito 圆体");
            var nWeights = nunito!.GetTypefaces().Select(t => t.Weight).Distinct().ToList();
            Assert(nWeights.Contains(System.Windows.FontWeights.Normal) && nWeights.Contains(System.Windows.FontWeights.Medium) && nWeights.Contains(System.Windows.FontWeights.SemiBold) && nWeights.Contains(System.Windows.FontWeights.Bold) && nWeights.Contains(System.Windows.FontWeights.ExtraBold), $"Nunito 缺少分级字重: {string.Join(",", nWeights)}");
        });
        Check("英文界面词典无重复键且所有补全条目均无遗漏中文", () =>
        {
            var prev = UiText.IsEnglish ? "en-US" : "zh-CN";
            try
            {
                UiText.SetLanguage("en-US");
                string[] keys = {
                    "启动台", "系统与集成", "桌面预览", "程序坞的当前状态", "上一页", "下一页",
                    "程序坞和启动台共用透明度、折射与磨砂参数。磨砂只叠加高斯模糊，不会放大背景或减少折射。",
                    "需要管理员权限才能隐藏公共桌面项目，已取消",
                    "需要管理员权限才能恢复公共桌面项目，已取消",
                    "没有可控制的播放器。", "等待播放器提供媒体信息", "网易云音乐", "QQ 音乐", "酷狗音乐",
                    "桌面已启用“自动排列图标”，无法按放下位置摆放；文件已恢复显示。"
                };
                foreach (string k in keys)
                {
                    string translated = UiText.Get(k);
                    Assert(translated != k && !System.Text.RegularExpressions.Regex.IsMatch(translated, @"[\u4e00-\u9fff]"), $"英文词典漏译: {k} => {translated}");
                }
                string formatted = UiText.Format($"{2} 个项目未收纳：仅支持桌面文件，公共桌面项目需要管理员权限");
                Assert(!System.Text.RegularExpressions.Regex.IsMatch(formatted, @"[\u4e00-\u9fff]"), $"格式化文案漏译: {formatted}");
            }
            finally
            {
                UiText.SetLanguage(prev);
            }
        });
        Check("应用退出时桌面抽屉自动吐出所有隐藏文件与文件夹回桌面并保留初始化状态", () =>
        {
            string box = Path.Combine(root, "drawer-restore-on-exit");
            string userDesk = Path.Combine(box, "UserDesktop");
            string pubDesk = Path.Combine(box, "PublicDesktop");
            string outside = Path.Combine(box, "Outside");
            Directory.CreateDirectory(userDesk);
            Directory.CreateDirectory(pubDesk);
            Directory.CreateDirectory(outside);

            string fileA = Path.Combine(userDesk, "note.txt");
            string dirB = Path.Combine(pubDesk, "WorkFolder");
            string outsideFile = Path.Combine(outside, "untouched.txt");
            File.WriteAllText(fileA, "hello");
            Directory.CreateDirectory(dirB);
            File.WriteAllText(outsideFile, "keep");

            File.SetAttributes(fileA, FileAttributes.Archive | FileAttributes.Hidden | FileAttributes.System);
            File.SetAttributes(dirB, FileAttributes.Directory | FileAttributes.Hidden | FileAttributes.System);
            File.SetAttributes(outsideFile, FileAttributes.Archive | FileAttributes.Hidden | FileAttributes.System);

            string statePath = Path.Combine(box, "desktop-drawer.json");
            File.WriteAllText(statePath, System.Text.Json.JsonSerializer.Serialize(new
            {
                Initialized = true,
                Paths = new[] { fileA, dirB, outsideFile },
                OriginalAttributes = new Dictionary<string, FileAttributes>
                {
                    [fileA] = FileAttributes.Archive,
                    [dirB] = FileAttributes.Directory,
                    [outsideFile] = FileAttributes.Archive
                },
                Width = 640d,
                Height = 720d
            }));

            int restored = DesktopDrawerAttributes.RestoreAllToDesktop(statePath, userDesk, pubDesk, allowElevation: false, notifyShell: false);
            Assert(restored == 2, $"应恢复 2 个桌面项目，实际={restored}");
            Assert((File.GetAttributes(fileA) & (FileAttributes.Hidden | FileAttributes.System)) == 0, "用户桌面文件未解除隐藏");
            Assert((File.GetAttributes(dirB) & (FileAttributes.Hidden | FileAttributes.System)) == 0, "公共桌面文件夹未解除隐藏");
            Assert((File.GetAttributes(outsideFile) & (FileAttributes.Hidden | FileAttributes.System)) != 0, "非桌面目录文件不应被修改");

            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(statePath));
            Assert(doc.RootElement.GetProperty("Initialized").GetBoolean(), "清空后应保持 Initialized=true 防止下次打开抽屉把整个桌面吸入");
            Assert(doc.RootElement.GetProperty("Paths").GetArrayLength() == 0, "全部恢复后抽屉列表应为空");
            Assert(Math.Abs(doc.RootElement.GetProperty("Width").GetDouble() - 640d) < 0.01, "抽屉宽度偏好应保留");
        });
        Check("启动自动收纳桌面文件配置持久化及收纳-退出恢复往返正确", () =>
        {
            string box = Path.Combine(root, "drawer-auto-collect");
            var svc = new SettingsService(box);
            var cfg = new DockSettings { AutoCollectDesktopOnStartup = true };
            var copy = new DockSettings();
            copy.ApplyPreferences(cfg);
            Assert(copy.AutoCollectDesktopOnStartup, "ApplyPreferences 未保留 AutoCollectDesktopOnStartup");
            svc.Save(copy);
            Assert(svc.Load().AutoCollectDesktopOnStartup, "SettingsService 未持久化 AutoCollectDesktopOnStartup");

            string userDesk = Path.Combine(box, "UserDesktop");
            string pubDesk = Path.Combine(box, "PublicDesktop");
            Directory.CreateDirectory(userDesk);
            Directory.CreateDirectory(pubDesk);

            string visibleFile = Path.Combine(userDesk, "report.pdf");
            string visibleDir = Path.Combine(userDesk, "Photos");
            string pubShortcut = Path.Combine(pubDesk, "App.lnk");
            string desktopIni = Path.Combine(userDesk, "desktop.ini");
            string alreadyHidden = Path.Combine(userDesk, "secret.txt");
            File.WriteAllText(visibleFile, "pdf");
            Directory.CreateDirectory(visibleDir);
            File.WriteAllText(pubShortcut, "lnk");
            File.WriteAllText(desktopIni, "[.ShellClassInfo]");
            File.WriteAllText(alreadyHidden, "hidden");
            File.SetAttributes(alreadyHidden, FileAttributes.Archive | FileAttributes.Hidden);

            string statePath = Path.Combine(box, "desktop-drawer.json");
            int collected = DesktopDrawerAttributes.CollectDesktopToDrawer(statePath, userDesk, pubDesk, allowElevation: false, notifyShell: false);
            Assert(collected == 3, $"应自动收纳 3 个可见桌面项目，实际={collected}");
            Assert((File.GetAttributes(visibleFile) & (FileAttributes.Hidden | FileAttributes.System)) == (FileAttributes.Hidden | FileAttributes.System), "可见文件未被隐藏收纳");
            Assert((File.GetAttributes(visibleDir) & (FileAttributes.Hidden | FileAttributes.System)) == (FileAttributes.Hidden | FileAttributes.System), "可见文件夹未被隐藏收纳");
            Assert((File.GetAttributes(pubShortcut) & (FileAttributes.Hidden | FileAttributes.System)) == (FileAttributes.Hidden | FileAttributes.System), "公共桌面可写快捷方式未被收纳");
            Assert((File.GetAttributes(desktopIni) & FileAttributes.Hidden) == 0, "desktop.ini 不应被收纳或修改");
            Assert((File.GetAttributes(alreadyHidden) & FileAttributes.System) == 0, "原本已隐藏文件不应被强行收纳");

            int restored = DesktopDrawerAttributes.RestoreAllToDesktop(statePath, userDesk, pubDesk, allowElevation: false, notifyShell: false);
            Assert(restored == 3, $"退出时应吐出 3 个已收纳项目，实际={restored}");
            Assert((File.GetAttributes(visibleFile) & (FileAttributes.Hidden | FileAttributes.System)) == 0, "退出后文件应恢复可见");
            Assert((File.GetAttributes(visibleDir) & (FileAttributes.Hidden | FileAttributes.System)) == 0, "退出后文件夹应恢复可见");
            Assert((File.GetAttributes(pubShortcut) & (FileAttributes.Hidden | FileAttributes.System)) == 0, "退出后公共桌面快捷方式应恢复可见");
            Assert((File.GetAttributes(alreadyHidden) & FileAttributes.Hidden) != 0, "原本已隐藏文件在退出恢复后应维持原状");
        });
        Check("音乐播放器支持立即显示当前曲目、久置暂停后恢复立即展示及快速切歌同步", () =>
        {
            var player = new DockMusicPlayer(_ => Task.CompletedTask, _ => { }, () => { }, _ => { });
            try
            {
                player.Configure(48, vertical: false, animate: false, radius: 80, exponent: 2.5, showLyrics: true);
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var introTitle = (System.Windows.Controls.TextBlock)typeof(DockMusicPlayer).GetField("_introTitle", flags)!.GetValue(player)!;
                var introArtist = (System.Windows.Controls.TextBlock)typeof(DockMusicPlayer).GetField("_introArtist", flags)!.GetValue(player)!;
                bool ShowingIntro() => (bool)typeof(DockMusicPlayer).GetField("_showingIntro", flags)!.GetValue(player)!;
                bool LyricsExpanded() => (bool)typeof(DockMusicPlayer).GetField("_lyricsExpanded", flags)!.GetValue(player)!;

                // 1. Mid-song start without lyrics yet -> immediately displays current track title & artist.
                var song1 = new DockForWindows.Services.MediaState("晴天", "周杰伦", true, true, true, true, null, TimeSpan.FromSeconds(85), TimeSpan.FromSeconds(269), true) { SourceApp = "cloudmusic.exe" };
                player.Update(song1, ControlMotion.Now);
                Assert(ShowingIntro() && LyricsExpanded(), "中途开始播放应立即展开并展示歌名与歌手");
                Assert(introTitle.Text == "晴天" && introArtist.Text == "周杰伦", $"歌名歌手未立即更新: {introTitle.Text} / {introArtist.Text}");

                // 2. Simulate long idle pause (>20s) -> collapses, then resume -> immediately re-expands and shows this track.
                typeof(DockMusicPlayer).GetField("_lastPlayingAt", flags)!.SetValue(player, ControlMotion.Now - 45);
                typeof(DockMusicPlayer).GetField("_trackIntroUntil", flags)!.SetValue(player, ControlMotion.Now - 40);
                player.Update(song1 with { Playing = false }, ControlMotion.Now);
                Assert(!LyricsExpanded(), "久置暂停超过 20 秒应自动收起歌词区");
                player.Update(song1 with { Playing = true }, ControlMotion.Now);
                Assert(ShowingIntro() && LyricsExpanded(), "久置暂停后重新播放应立刻重新展开并显示当前歌曲");
                Assert(player.OpenProgress >= .99, $"重新播放时播放器主体应完全展开: OpenProgress={player.OpenProgress}");

                // 3. Rapid track switch -> immediately updates to next and previous song.
                var song2 = new DockForWindows.Services.MediaState("七里香", "周杰伦", true, true, true, true, null, TimeSpan.Zero, TimeSpan.FromSeconds(299), true) { SourceApp = "cloudmusic.exe" };
                player.Update(song2, ControlMotion.Now);
                Assert(ShowingIntro() && introTitle.Text == "七里香" && introArtist.Text == "周杰伦", $"切到下一首未立即更新: {introTitle.Text}");
                var song3 = new DockForWindows.Services.MediaState("夜曲", "周杰伦", true, true, true, true, null, TimeSpan.Zero, TimeSpan.FromSeconds(226), true) { SourceApp = "cloudmusic.exe" };
                player.Update(song3, ControlMotion.Now);
                Assert(ShowingIntro() && introTitle.Text == "夜曲" && introArtist.Text == "周杰伦", $"连续切歌未立即更新: {introTitle.Text}");
            }
            finally
            {
                player.Dispose();
            }
        });
        Check("图标弹跳时命中裁剪区自动向上外扩且不裁切图标顶部，结束后延迟回缩不留残线", () =>
        {
            string box = Path.Combine(root, "bounce-hit-region");
            var svc = new SettingsService(box);
            var cfg = new DockSettings { Edge = DockEdge.Bottom, Theme = DockTheme.Glass, Animations = true, IconSize = 43, Magnification = 1.2, HoverLift = 9, BounceHeight = 24, BounceDuration = 220, AutoHide = false, HideWhenFullscreen = false, HideOnDesktop = false, ShowRunningApps = false, ShowRecentApps = false, ShowHolidayEasterEggs = false };
            cfg.Appearance.ShadowEnabled = false;
            using var icons = new IconService();
            var vm = new DockViewModel(cfg, svc, icons);
            using var tracker = new WindowTracker(System.Windows.Threading.Dispatcher.CurrentDispatcher);
            var dock = new DockWindow(vm, tracker);
            try
            {
                dock.Show();
                Pump(200);
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var strip = (DockStrip)typeof(DockWindow).GetField("_strip", flags)!.GetValue(dock)!;
                var tile = strip.Children.OfType<DockTile>().First();
                Assert(tile.CacheMode is null, "DockTile 外层不应挂 BitmapCache 以免弹跳越界裁切或残留顶部细线");
                var innerImage = (System.Windows.Controls.Image)typeof(DockTile).GetField("_image", flags)!.GetValue(tile)!;
                Assert(innerImage.CacheMode is null, "内部图标 Image 直接渲染冻结高清位图，不叠加二次 BitmapCache 导致发糊");
                Assert(System.Windows.Media.RenderOptions.GetBitmapScalingMode(innerImage) == System.Windows.Media.BitmapScalingMode.HighQuality, "图标缩放应启用 HighQuality");

                var handle = new System.Windows.Interop.WindowInteropHelper(dock).Handle;
                Assert(NativeMethods.GetWindowRect(handle, out var winRect), "获取窗口矩形失败");
                var compute = typeof(DockWindow).GetMethod("ComputeDockHitRegion", flags)!;
                var resting = (System.Windows.Int32Rect)compute.Invoke(dock, new object[] { winRect })!;
                tile.Bounce(true, cfg.BounceHeight, cfg.BounceDuration);
                var bouncingRect = (System.Windows.Int32Rect)compute.Invoke(dock, new object[] { winRect })!;
                Assert(bouncingRect.Y < resting.Y - 16, $"弹跳时命中区应向上扩展留出完整弹跳高度: restingY={resting.Y}, bouncingY={bouncingRect.Y}");
                Pump(560);
                var settled = (System.Windows.Int32Rect)compute.Invoke(dock, new object[] { winRect })!;
                long holdLeft = (long)typeof(DockWindow).GetField("_hitRegionHoldUntil", flags)!.GetValue(dock)! - Environment.TickCount64;
                Assert(settled.Y >= resting.Y - 2, $"弹跳并稳定后命中区应干净回缩以保持上方点击穿透: restingY={resting.Y}, settledY={settled.Y}, bouncing={tile.IsBouncing}, hover={strip.IsHoverOrAnimating}, holdLeft={holdLeft}");
            }
            finally
            {
                dock.Close();
            }
        });
        Check("程序坞右键气泡菜单随 Dock 同步切换液态玻璃与磨砂并生成四向指向尖角", () =>
        {
            var size = new System.Windows.Size(220, 180);
            var bottomBubble = DockSurface.CreateBubbleGeometry(size, 16, 1, DockGlassMenu.CornerExponent, BubbleTailEdge.Bottom, 110, DockGlassMenu.TailWidth, DockGlassMenu.TailHeight, DockGlassMenu.OuterCornerRadius);
            Assert(bottomBubble.FillContains(new System.Windows.Point(110, 178)), "底部气泡尖角应向下伸出到中心点");
            Assert(!bottomBubble.FillContains(new System.Windows.Point(20, 178)), "底部气泡非尖角区域下方应保持透明");

            // Constant outer corner radius across different menu sizes (small vs large).
            var smallBubble = DockSurface.CreateBubbleGeometry(new System.Windows.Size(190, 96), 16, 0, DockGlassMenu.CornerExponent, BubbleTailEdge.Bottom, 95, DockGlassMenu.TailWidth, DockGlassMenu.TailHeight, DockGlassMenu.OuterCornerRadius);
            var largeBubble = DockSurface.CreateBubbleGeometry(new System.Windows.Size(340, 280), 16, 0, DockGlassMenu.CornerExponent, BubbleTailEdge.Bottom, 170, DockGlassMenu.TailWidth, DockGlassMenu.TailHeight, DockGlassMenu.OuterCornerRadius);
            Assert(smallBubble.FillContains(new System.Windows.Point(10, 10)) == largeBubble.FillContains(new System.Windows.Point(10, 10)) &&
                   smallBubble.FillContains(new System.Windows.Point(4, 4)) == largeBubble.FillContains(new System.Windows.Point(4, 4)),
                "不同尺寸菜单的气泡外圆角大小应完全一致");

            var topBubble = DockSurface.CreateBubbleGeometry(size, 16, 1, DockGlassMenu.CornerExponent, BubbleTailEdge.Top, 110, DockGlassMenu.TailWidth, DockGlassMenu.TailHeight, DockGlassMenu.OuterCornerRadius);
            Assert(topBubble.FillContains(new System.Windows.Point(110, 2)), "顶部气泡尖角应向上伸出");

            var leftBubble = DockSurface.CreateBubbleGeometry(size, 16, 1, DockGlassMenu.CornerExponent, BubbleTailEdge.Left, 90, DockGlassMenu.TailWidth, DockGlassMenu.TailHeight, DockGlassMenu.OuterCornerRadius);
            Assert(leftBubble.FillContains(new System.Windows.Point(2, 90)), "左侧气泡尖角应向左伸出");

            var rightBubble = DockSurface.CreateBubbleGeometry(size, 16, 1, DockGlassMenu.CornerExponent, BubbleTailEdge.Right, 90, DockGlassMenu.TailWidth, DockGlassMenu.TailHeight, DockGlassMenu.OuterCornerRadius);
            Assert(rightBubble.FillContains(new System.Windows.Point(218, 90)), "右侧气泡尖角应向右伸出");

            var settings = new DockSettings { Theme = DockTheme.Glass, Edge = DockEdge.Bottom };
            var palette = new Palette(settings);
            var menu = new System.Windows.Controls.ContextMenu();
            var item = new System.Windows.Controls.MenuItem { Header = "Open" };
            menu.Items.Add(item);
            DockGlassMenu.Attach(menu, () => settings, () => palette, bubbleTail: true, () => settings.Edge);
            DockGlassMenu.RefreshMaterial(menu);
            var surface = (DockSurface)menu.Template.FindName("GlassSurface", menu)!;
            Assert(surface.UseGlass && !surface.UseFrosted && surface.BubbleTailEdge == BubbleTailEdge.Bottom && Math.Abs(surface.FixedCornerRadius - DockGlassMenu.OuterCornerRadius) < .01 && Math.Abs(surface.CornerExponent - DockGlassMenu.CornerExponent) < .01,
                "液态玻璃模式下菜单应启用玻璃、固定外圆角与底部气泡尖角");
            Assert(Math.Abs((DockGlassMenu.OuterCornerRadius - DockGlassMenu.MenuInset) - DockGlassMenu.InnerCornerRadius) < .01, "内圆角应严格等于外圆角减去内边距");

            settings.Theme = DockTheme.Frosted;
            settings.Edge = DockEdge.Top;
            palette = new Palette(settings);
            DockGlassMenu.RefreshMaterial(menu);
            Assert(!surface.UseGlass && surface.UseFrosted && surface.BubbleTailEdge == BubbleTailEdge.Top, "切换磨砂与顶部停靠后菜单应实时同步磨砂与顶部气泡尖角");
        });
        Check("系统通知支持顶部居中下滑玻璃卡片、动态多层堆叠、全局隐藏内容与图标角标", () =>
        {
            var work = new System.Windows.Rect(0, 0, 1920, 1040);
            var origin = NotificationBannerHost.ComputeTopCenterWindowOrigin(work);
            Assert(Math.Abs((origin.X + NotificationBannerHost.CardWidth / 2) - work.Width / 2) < .5, "顶部通知卡片应严格水平居中");

            var l0 = NotificationBannerHost.ComputeLayerTransform(0);
            var l1 = NotificationBannerHost.ComputeLayerTransform(1);
            var l2 = NotificationBannerHost.ComputeLayerTransform(2);
            Assert(l0.OffsetY == 0 && l1.OffsetY > l0.OffsetY && l2.OffsetY > l1.OffsetY, "多条通知时旧通知应逐层向下沉");
            Assert(l0.ScaleX == 1.0 && l1.ScaleX < l0.ScaleX && l2.ScaleX < l1.ScaleX, "下沉层应逐层略微内缩形成真实堆叠");
            Assert(l0.Opacity == 1.0 && l1.Opacity < l0.Opacity && l2.Opacity < l1.Opacity, "下沉层透明度应逐层柔和递减");

            var slide = NotificationBannerHost.ComputeSlideOffset();
            Assert(slide.X == 0 && slide.Y < 0, "顶部通知应严格从上方垂直滑入，不得从侧边滑入");

            var tlSlide = NotificationBannerHost.ComputeSlideOffset(NotificationPosition.TopLeft);
            var trSlide = NotificationBannerHost.ComputeSlideOffset(NotificationPosition.TopRight);
            var blSlide = NotificationBannerHost.ComputeSlideOffset(NotificationPosition.BottomLeft);
            var brSlide = NotificationBannerHost.ComputeSlideOffset(NotificationPosition.BottomRight);
            Assert(tlSlide.X < 0 && tlSlide.Y == 0 && blSlide.X < 0 && blSlide.Y == 0, "左上/左下角通知应从左侧水平滑入");
            Assert(trSlide.X > 0 && trSlide.Y == 0 && brSlide.X > 0 && brSlide.Y == 0, "右上/右下角通知应从右侧水平滑入");
            Assert(NotificationBannerHost.NormalizePosition(NotificationPosition.TopCenter) == NotificationPosition.TopRight, "已移除的顶部居中应自动归一到右上角");
            var blNoDock = NotificationBannerHost.ComputeDeckOrigin(work, NotificationPosition.BottomLeft, deckHeight: 140, bottomClearance: 0);
            var blAboveDock = NotificationBannerHost.ComputeDeckOrigin(work, NotificationPosition.BottomLeft, deckHeight: 140, bottomClearance: 96);
            Assert(blAboveDock.Y < blNoDock.Y - 70, "底部通知在程序坞位于底边时应整体抬升至程序坞上方");
            var bottomStack1 = NotificationBannerHost.ComputeLayerTransform(1, stackUpward: true);
            Assert(bottomStack1.OffsetY < 0, "底部角落通知堆叠时旧通知应向上叠出");

            // Expand / collapse layout & multi-app alias matching (QQ, Weixin/微信, ChatGPT/Codex, Antigravity)
            var collapsed0 = NotificationBannerHost.ComputeCardLayout(0, 3, expanded: false, stackUpward: false, NotificationBannerHost.CornerCardHeight);
            var collapsed1 = NotificationBannerHost.ComputeCardLayout(1, 3, expanded: false, stackUpward: false, NotificationBannerHost.CornerCardHeight);
            var expanded1 = NotificationBannerHost.ComputeCardLayout(1, 3, expanded: true, stackUpward: false, NotificationBannerHost.CornerCardHeight);
            Assert(collapsed0.OffsetY == NotificationBannerHost.HeaderBand && collapsed1.OffsetY == NotificationBannerHost.HeaderBand + NotificationBannerHost.LayerStepY, "多条折叠时顶部应预留展开控制栏且第二层紧凑下沉");
            Assert(expanded1.OffsetY > collapsed1.OffsetY + 40 && expanded1.ScaleX == 1.0 && expanded1.Opacity == 1.0, "展开多条通知时各卡片应完整分离并恢复 100% 尺寸与透明度");

            var weixinItem = new DockItem(new PinnedItem { Name = "微信", Target = "D:\\Weixin\\Weixin.exe", ExecutablePath = "D:\\Weixin\\Weixin.exe" });
            var wechatNotif = new DockNotification(2, "Tencent.WeChat", "WeChat", "好友消息", "晚上一起吃饭？", DateTimeOffset.Now);
            Assert(WindowsNotificationService.MatchesItem(wechatNotif, weixinItem), "微信通知应兼容匹配 Weixin.exe 与 WeChat/微信");

            var gptItem = new DockItem(new PinnedItem { Name = "ChatGPT", Target = "shell:AppsFolder\\OpenAI.Codex_2p2nqsd0c76g0!App", ExecutablePath = "C:\\Program Files\\WindowsApps\\OpenAI.Codex\\ChatGPT.exe" });
            var gptNotif = new DockNotification(3, "OpenAI.Codex_2p2nqsd0c76g0!App", "ChatGPT", "回复完成", "代码已生成", DateTimeOffset.Now);
            Assert(WindowsNotificationService.MatchesItem(gptNotif, gptItem), "ChatGPT 通知应通过 shell:AppsFolder AUMID 精准匹配");

            var qqItem = new DockItem(new PinnedItem { Name = "QQ", Target = "D:\\QQ\\QQ.exe", ExecutablePath = "D:\\QQ\\QQ.exe" });
            var qqNotif = new DockNotification(4, "Tencent.QQ", "QQ", "群消息", "收到新文件", DateTimeOffset.Now);
            Assert(WindowsNotificationService.MatchesItem(qqNotif, qqItem), "QQ 通知应匹配 QQ.exe");

            var agyItem = new DockItem(new PinnedItem { Name = "Antigravity", Target = "C:\\Users\\HENG\\AppData\\Local\\Programs\\antigravity\\Antigravity.exe", ExecutablePath = "C:\\Users\\HENG\\AppData\\Local\\Programs\\antigravity\\Antigravity.exe" });
            var agyNotif = new DockNotification(5, "com.google.antigravity", "Antigravity", "任务完成", "编译通过", DateTimeOffset.Now);
            Assert(WindowsNotificationService.MatchesItem(agyNotif, agyItem), "Antigravity 通知应匹配 Antigravity.exe");

            // Normal unpackaged Shell Toast UIA parser verification
            Assert(WindowsNotificationService.IsShellToastWindowTitle("新通知") && WindowsNotificationService.IsShellToastWindowTitle("New notification"), "系统通知弹窗标题识别失败");
            Assert(!WindowsNotificationService.IsShellToastWindowTitle("通知中心") && !WindowsNotificationService.IsShellToastWindowTitle("开始"), "非通知弹窗窗口不应误识别");
            var parsedToast = WindowsNotificationService.ParseShellToastTexts(new[]
            {
                ("AppNameText", "微信"),
                ("TitleText", "张三"),
                ("MessageText", "今晚七点见"),
                ("DismissButton", "关闭")
            }, 500_001, DateTimeOffset.Now);
            Assert(parsedToast is not null && parsedToast.AppDisplayName == "微信" && parsedToast.Title == "张三" && parsedToast.Body == "今晚七点见", "普通模式 UIA 通知正文解析失败");
            Assert(WindowsNotificationService.MatchesItem(parsedToast!, weixinItem), "普通模式解析的微信通知应匹配 Dock 微信图标");
            var parsedWin11Toast = WindowsNotificationService.ParseShellToastTexts(new[]
            {
                ("SenderName", "QQ"),
                ("Title", "我的手机"),
                ("MessageText", "这是一条测试信息 1")
            }, 500_002, DateTimeOffset.Now);
            Assert(parsedWin11Toast is not null && parsedWin11Toast.AppDisplayName == "QQ" && parsedWin11Toast.Title == "我的手机" && parsedWin11Toast.Body == "这是一条测试信息 1", "Win11 25H2 SenderName/Title/MessageText 通知解析失败");
            Assert(WindowsNotificationService.MatchesItem(parsedWin11Toast!, qqItem), "Win11 25H2 解析的 QQ 通知应匹配 Dock QQ 图标");

            // 3-tier notification banner size calibration (corners: current = Large)
            var cornerL = NotificationBannerHost.GetCardMetrics(NotificationPosition.TopRight, NotificationBannerSize.Large);
            var cornerM = NotificationBannerHost.GetCardMetrics(NotificationPosition.TopRight, NotificationBannerSize.Medium);
            var cornerS = NotificationBannerHost.GetCardMetrics(NotificationPosition.TopRight, NotificationBannerSize.Small);
            Assert(cornerL.Width == NotificationBannerHost.CornerCardWidth && cornerL.Height == NotificationBannerHost.CornerCardHeight, "四角大号应保持原四角尺寸");
            Assert(cornerS.Width < cornerM.Width && cornerM.Width < cornerL.Width && cornerS.Height < cornerM.Height && cornerM.Height < cornerL.Height, "四角小/中/大尺寸应严格递增");
            var sizeSettings = new DockSettings { NotificationSize = NotificationBannerSize.Small };
            Assert(sizeSettings.Copy().NotificationSize == NotificationBannerSize.Small, "通知弹窗大小设置复制失败");

            // Shared Dock / Launchpad / Drawer GlassWhiteTint verification & notification isolation
            var dockWhite = new DockSettings { Theme = DockTheme.Glass, GlassWhiteTint = .42, GlassTint = .10 };
            dockWhite.Normalize();
            Assert(Math.Abs(dockWhite.Copy().GlassWhiteTint - .42) < 1e-6, "程序坞白雾提亮配置复制失败");
            var dockWhiteSurface = new DockSurface();
            DockPopupGlass.ApplyMaterial(dockWhiteSurface, dockWhite, new Palette(dockWhite));
            Assert(dockWhiteSurface.GlassTintColor.A >= 100 && dockWhiteSurface.GlassTintColor.R == 255 && dockWhiteSurface.GlassTintColor.G == 255 && dockWhiteSurface.GlassTintColor.B == 255, "液态玻璃白雾底色未应用到共享 DockSurface");
            var dockFrostedWhite = new DockSettings { Theme = DockTheme.Frosted, GlassWhiteTint = .45 };
            var dockFrostedSurface = new DockSurface();
            DockPopupGlass.ApplyMaterial(dockFrostedSurface, dockFrostedWhite, new Palette(dockFrostedWhite));
            Assert(dockFrostedSurface.Fill is System.Windows.Media.SolidColorBrush fb && fb.Color.R >= 245 && fb.Color.G >= 248 && fb.Color.B == 255 && fb.Color.A >= 110, "磨砂模式白雾底色未应用到共享 DockSurface");
            var isolatedNotify = new NotificationMaterialOptions { MaterialMode = NotificationMaterialMode.FollowDock, WhiteTint = 0 }.ResolveSettings(dockWhite);
            Assert(isolatedNotify.GlassWhiteTint == 0, "通知白雾设置应独立于程序坞白雾设置");

            // Per-app notification grouping & 5-minute auto-stash verification
            Assert(NotificationBannerHost.AutoStashTimeout == TimeSpan.FromMinutes(5), "通知自动收起时长应为 5 分钟");
            Assert(NotificationBannerHost.ResolveAppGroupKey(qqNotif) == NotificationBannerHost.ResolveAppGroupKey(parsedWin11Toast!), "同一应用的 QQ 通知应归入同一分组");
            Assert(NotificationBannerHost.ResolveAppGroupKey(qqNotif) != NotificationBannerHost.ResolveAppGroupKey(gptNotif), "不同应用的通知应分成独立分组");
            var collapsedGroupLayouts = NotificationBannerHost.ComputeGroupedCardLayouts(new[] { 2, 2 }, expanded: false, stackUpward: false, cardHeight: 64, showHeader: true);
            Assert(collapsedGroupLayouts.Count == 4 && collapsedGroupLayouts[0].Interactive && !collapsedGroupLayouts[1].Interactive && collapsedGroupLayouts[2].Interactive && !collapsedGroupLayouts[3].Interactive, "折叠分组时每组仅首张可交互且次卡下沉堆叠");
            Assert(collapsedGroupLayouts[2].OffsetY > collapsedGroupLayouts[0].OffsetY + 64, "不同应用分组之间应保持独立纵向间距");
            var expandedGroupLayouts = NotificationBannerHost.ComputeGroupedCardLayouts(new[] { 2, 2 }, expanded: true, stackUpward: false, cardHeight: 64, showHeader: true);
            Assert(expandedGroupLayouts.All(l => l.Interactive && Math.Abs(l.Opacity - 1.0) < 1e-6), "展开分组后全部卡片应完全不透明且可交互");

            // Independent notification glass material resolution & copy isolation
            var dockSettings = new DockSettings { Theme = DockTheme.Frosted, GlassFrost = .8, GlassHighlight = .2 };
            dockSettings.NotificationMaterial = new NotificationMaterialOptions
            {
                MaterialMode = NotificationMaterialMode.LiquidGlass,
                Intensity = .9,
                Distortion = .8,
                Frost = .15,
                Opacity = .88,
                Highlight = .76,
                HighlightWidth = 4.5,
                Tint = .12,
                ShadowOpacity = .35
            };
            var dockCopy = dockSettings.Copy();
            dockCopy.NotificationMaterial.Frost = .65;
            Assert(Math.Abs(dockSettings.NotificationMaterial.Frost - .15) < .001, "通知独立材质副本不应污染原配置");
            var (resolvedMat, _, isCustomMat, resolvedShadow, resolvedWhite) = NotificationBannerHost.ResolveMaterial(dockSettings, new Palette(dockSettings));
            Assert(isCustomMat && resolvedMat.Theme == DockTheme.Glass && Math.Abs(resolvedMat.GlassFrost - .15) < .001 && Math.Abs(resolvedMat.GlassHighlight - .76) < .001 && Math.Abs(resolvedShadow - .35) < .001 && Math.Abs(resolvedWhite - .38) < .001, "通知独立液态玻璃参数未正确独立于程序坞生效");
            dockSettings.NotificationMaterial.MaterialMode = NotificationMaterialMode.FollowDock;
            var (followMat, _, isCustomFollow, _, _) = NotificationBannerHost.ResolveMaterial(dockSettings, new Palette(dockSettings));
            Assert(!isCustomFollow && followMat.Theme == DockTheme.Frosted, "通知材质选择跟随程序坞时应继承程序坞主题");

            // Fast spatial adaptive ink check: left half pure black, right half pure white -> immediate opposite ink on same line
            var splitPixels = new byte[120 * 20 * 4];
            for (int y = 0; y < 20; y++)
            {
                for (int x = 0; x < 120; x++)
                {
                    int idx = (y * 120 + x) * 4;
                    byte v = x < 60 ? (byte)15 : (byte)245;
                    splitPixels[idx] = v; splitPixels[idx + 1] = v; splitPixels[idx + 2] = v; splitPixels[idx + 3] = 255;
                }
            }
            var splitBmp = System.Windows.Media.Imaging.BitmapSource.Create(120, 20, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, splitPixels, 120 * 4);
            Span<double> lums = stackalloc double[6];
            NotificationBannerHost.SampleHorizontalLuminance(splitBmp, new System.Windows.Rect(0, 0, 120, 20), new System.Windows.Rect(0, 0, 120, 20), lums, System.Windows.Media.Colors.Transparent, 0, 0, 0);
            Assert(NotificationBannerHost.IsLightInkForLuminance(lums[0], null) && !NotificationBannerHost.IsLightInkForLuminance(lums[5], null), "深浅分界背景应按局部明暗立即分别输出浅色与深色文字");
            Assert(!NotificationBannerHost.IsLightInkForLuminance(lums[5], previous: true) && NotificationBannerHost.IsLightInkForLuminance(lums[0], previous: false), "背景明暗切换时字体颜色应无延迟立即翻转");

            var sample = new DockNotification(1, "App.Mail!App", "Mail", "机密会议议程", "下午三点讨论方案细节", DateTimeOffset.Now);
            var shown = NotificationBannerHost.FormatBannerCopy(sample, showContent: true, unreadCount: 3);
            Assert(shown.Heading == "机密会议议程" && shown.Subtitle == "下午三点讨论方案细节", "显示内容模式未展示标题与正文");
            var hidden = NotificationBannerHost.FormatBannerCopy(sample, showContent: false, unreadCount: 3);
            Assert(hidden.Heading == "Mail" && !hidden.Subtitle.Contains("机密") && !hidden.Subtitle.Contains("方案"), "隐藏内容模式不应泄露标题或正文");

            // Badge & Do Not Disturb verification on DockTile
            var item = new DockItem(new PinnedItem { Name = "Mail", Target = "C:\\Windows\\notepad.exe", ExecutablePath = "C:\\Windows\\notepad.exe", AppUserModelId = "App.Mail!App" });
            Assert(WindowsNotificationService.MatchesItem(sample, item), "通知应用匹配逻辑失败");
            var cfg = new DockSettings { NotificationShowBadges = true, NotificationDoNotDisturb = false };
            var tile = new DockTile(item, new Palette(cfg), cfg);
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var badge = (System.Windows.Controls.Border)typeof(DockTile).GetField("_badge", flags)!.GetValue(tile)!;
            var badgeText = (System.Windows.Controls.TextBlock)typeof(DockTile).GetField("_badgeText", flags)!.GetValue(tile)!;
            Assert(badge.Visibility == System.Windows.Visibility.Collapsed, "无未读时不应显示角标");
            item.NeedsAttention = true;
            Assert(badge.Visibility == System.Windows.Visibility.Visible && badgeText.Visibility == System.Windows.Visibility.Collapsed, "仅提醒状态应显示红点");
            item.UnreadCount = 5;
            Assert(badge.Visibility == System.Windows.Visibility.Visible && badgeText.Text == "5", "未读数应显示数字角标");
            item.UnreadCount = 128;
            Assert(badgeText.Text == "99+", "超过 99 条未读应显示 99+");
            tile.SetNotificationPolicy(showBadges: true, doNotDisturb: true);
            Assert(badge.Visibility == System.Windows.Visibility.Collapsed, "勿扰模式应隐藏图标红点与数字角标");

            // Persistence & Sparse Package manifest check
            string box = Path.Combine(root, "notify-settings");
            var svc = new SettingsService(box);
            cfg.NotificationPosition = NotificationPosition.TopCenter;
            cfg.NotificationShowContent = false;
            cfg.NotificationDoNotDisturb = true;
            svc.Save(cfg);
            var reloaded = svc.Load();
            Assert(reloaded.NotificationPosition == NotificationPosition.TopRight && !reloaded.NotificationShowContent && reloaded.NotificationDoNotDisturb, "旧顶部居中应迁移至右上角且通知偏好持久化成功");
            string manifest = Path.Combine(AppContext.BaseDirectory, "Package", "AppxManifest.xml");
            Assert(File.Exists(manifest) && File.ReadAllText(manifest).Contains("userNotificationListener", StringComparison.Ordinal), "缺少稀疏包通知清单 Package\\AppxManifest.xml");
        });
        Check("默认配置同步当前运行版参数且设置窗告示弹窗支持不再提示持久化", () =>
        {
            Assert(ReleaseDefaultsChecks.Run() == 0, "ReleaseDefaultsChecks 校验失败");
            string dir = Path.Combine(root, "usage-notice-test");
            var svc = new SettingsService(dir);
            var cfg = svc.Load();
            cfg.Animations = false;
            using var icons = new IconService();
            var vm = new DockViewModel(cfg, svc, icons);
            using var tracker = new WindowTracker(System.Windows.Threading.Dispatcher.CurrentDispatcher);
            var dock = new DockWindow(vm, tracker);
            SettingsWindow? settings = null;
            SettingsWindow? settingsAgain = null;
            static System.Windows.FrameworkElement? FindId(System.Windows.DependencyObject obj, string id)
            {
                if (obj is System.Windows.FrameworkElement fe && System.Windows.Automation.AutomationProperties.GetAutomationId(fe) == id) return fe;
                int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(obj);
                for (int i = 0; i < count; i++) { var hit = FindId(System.Windows.Media.VisualTreeHelper.GetChild(obj, i), id); if (hit is not null) return hit; }
                return null;
            }
            try
            {
                dock.Show();
                Pump(160);
                settings = new SettingsWindow(dock, new Palette(cfg), cfg.Copy(), page: 0);
                settings.Show();
                Pump(180);
                var overlay = FindId(settings, "settings-usage-notice-overlay");
                var dontShow = FindId(settings, "usage-notice-dont-show") as System.Windows.Controls.CheckBox;
                var ack = FindId(settings, "usage-notice-acknowledge") as System.Windows.Controls.Button;
                Assert(overlay is not null && overlay.Visibility == System.Windows.Visibility.Visible, "首次打开设置窗应弹出告示浮层");
                Assert(dontShow is not null && dontShow.IsChecked == false && ack is not null, "告示浮层应包含下次不再提示复选框与我已知晓按钮");
                dontShow!.IsChecked = true;
                ack!.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Pump(120);
                Assert(overlay!.Visibility == System.Windows.Visibility.Collapsed, "点击我已知晓后告示浮层应关闭");
                Assert(svc.Load().DismissedUsageNotice, "勾选下次不再提示并确认后应立即持久化 DismissedUsageNotice=true");

                settingsAgain = new SettingsWindow(dock, new Palette(vm.Settings), vm.Settings.Copy(), page: 0);
                settingsAgain.Show();
                Pump(160);
                var overlayAgain = FindId(settingsAgain, "settings-usage-notice-overlay");
                Assert(overlayAgain is not null && overlayAgain.Visibility == System.Windows.Visibility.Collapsed, "已勾选不再提示后再次打开设置窗不应自动弹出告示");
            }
            finally
            {
                settings?.ClosePermanently();
                settingsAgain?.ClosePermanently();
                dock.Close();
            }
        });
        Console.WriteLine($"RESULT {_passed} passed, {_failed} failed");
        Console.WriteLine("Artifacts: " + root);
        return _failed == 0 ? 0 : 1;
    }
    private static byte[] EncodeKrcFixture(string text)
    {
        byte[] key = { 0x40, 0x47, 0x61, 0x77, 0x5E, 0x32, 0x74, 0x47, 0x51, 0x36, 0x31, 0x2D, 0xCE, 0xD2, 0x6E, 0x69 };
        using var compressed = new MemoryStream();
        using (var zlib = new System.IO.Compression.ZLibStream(compressed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
        {
            byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(text);
            zlib.Write(utf8, 0, utf8.Length);
        }
        byte[] payload = compressed.ToArray();
        byte[] output = new byte[4 + payload.Length];
        output[0] = (byte)'k'; output[1] = (byte)'r'; output[2] = (byte)'c'; output[3] = (byte)'1';
        for (int i = 0; i < payload.Length; i++) output[4 + i] = (byte)(payload[i] ^ key[i & 15]);
        return output;
    }
    private static int RunFixture()
    {
        System.Windows.Forms.Application.EnableVisualStyles();
        using var first = new System.Windows.Forms.Form { Text = "DockForWindows Test A", Width = 440, Height = 220, StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen };
        using var second = new System.Windows.Forms.Form { Text = "DockForWindows Test B", Width = 440, Height = 220, StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen };
        first.Controls.Add(new System.Windows.Forms.Label { Text = "程序坞窗口切换测试 A（无用户数据）", Dock = System.Windows.Forms.DockStyle.Fill, TextAlign = System.Drawing.ContentAlignment.MiddleCenter });
        second.Controls.Add(new System.Windows.Forms.Label { Text = "程序坞窗口切换测试 B（无用户数据）", Dock = System.Windows.Forms.DockStyle.Fill, TextAlign = System.Drawing.ContentAlignment.MiddleCenter });
        first.Show(); second.Show();
        System.Windows.Forms.Application.Run(first);
        return 0;
    }
[DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
[DllImport("user32.dll")] private static extern int GetWindowRgnBox(nint window, out NativeMethods.WindowRect rect);
    private static int RunDropFixture(string file)
    {
        System.Windows.Forms.Application.EnableVisualStyles();
        using var window = new System.Windows.Forms.Form { Text = "DockForWindows Drag Source", Width = 360, Height = 220, StartPosition = System.Windows.Forms.FormStartPosition.Manual, Location = new System.Drawing.Point(120, 120) };
        var label = new System.Windows.Forms.Label { Text = "拖动此测试文档到程序坞", Dock = System.Windows.Forms.DockStyle.Fill, TextAlign = System.Drawing.ContentAlignment.MiddleCenter };
        label.MouseDown += (_, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Left) label.DoDragDrop(new System.Windows.Forms.DataObject(System.Windows.Forms.DataFormats.FileDrop, new[] { file }), System.Windows.Forms.DragDropEffects.Copy); };
        window.Load += (_, _) => window.BeginInvoke(new Action(() => ShowWindow(window.Handle, 5)));
        window.Controls.Add(label); System.Windows.Forms.Application.Run(window); return 0;
    }
}

