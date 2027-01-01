using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using DockForWindows.Services;
using DockForWindows.ViewModels;
using DockForWindows.Views;
using Forms = System.Windows.Forms;

namespace DockForWindows;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        try { NativeMethods.SetProcessDpiAwarenessContext(new nint(-4)); } catch { }
        if (args.Length == 2 && args[0] == "--apply-drawer-attributes")
            return DesktopDrawerAttributes.ApplyFromManifest(args[1]);
        // DOCKFORWINDOWS_INSTANCE gives a test run its own instance, so it never hands its arguments (or --shutdown)
        // to the copy the person is using.
        string instance = Environment.GetEnvironmentVariable("DOCKFORWINDOWS_INSTANCE") is { Length: > 0 } tag ? "." + tag : "";
        using var mutex = new Mutex(true, @"Local\DockForWindows.Development.Instance" + instance, out bool first);
        using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\DockForWindows.Development.Show" + instance);
        using var settingsSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\DockForWindows.Development.Settings" + instance);
        using var exitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\DockForWindows.Development.Exit" + instance);
        bool exitRequested = Array.Exists(args, a => a == "--shutdown");
        if (!first)
        {
            // This launch came from the user, so it may hand its foreground right to the running instance;
            // otherwise Windows keeps the requested settings window behind the active app.
            AllowSetForegroundWindow(-1);
            if (exitRequested) exitSignal.Set(); else if (Array.Exists(args, a => a == "--settings")) settingsSignal.Set(); else signal.Set(); return 0;
        }
        if (exitRequested) { mutex.ReleaseMutex(); return 0; }
        int profileIndex=Array.IndexOf(args,"--data-directory");
        string? explicitProfile=profileIndex>=0 && profileIndex+1<args.Length ? args[profileIndex+1] : null;
        var store = new SettingsService(explicitProfile);
        store.Log("DockForWindows " + typeof(Program).Assembly.GetName().Version + " started");
        try
        {
            var settings = store.Load();
            UiText.SetLanguage(settings.Language);
            using var icons = new IconService();
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            var tooltipStyle = new Style(typeof(System.Windows.Controls.ToolTip));
            tooltipStyle.Setters.Add(new Setter(System.Windows.Controls.Control.FontFamilyProperty, DesignSystem.TextFont));
            app.Resources[typeof(System.Windows.Controls.ToolTip)] = tooltipStyle;
            var tracker = new WindowTracker(app.Dispatcher);
            var model = new DockViewModel(settings, store, icons);
            var window = new DockWindow(model, tracker);
            app.MainWindow = window;
            tracker.WindowsChanged += model.UpdateWindows;
            using var trayIcon = CreateTrayIcon();
            using var tray = new Forms.NotifyIcon { Text = LocalizedText.Get("DockForWin · 程序坞"), Icon = trayIcon, Visible = true };
            Action refreshTrayText = () => { try { tray.Text = LocalizedText.Get("DockForWin · 程序坞"); } catch { } };
            UiText.LanguageChanged += refreshTrayText;
            app.Exit += (_, _) => UiText.LanguageChanged -= refreshTrayText;
            var faults = new UiFaultPolicy();
            bool fatalUiFault=false;
            app.DispatcherUnhandledException += (_, e) =>
            {
                e.Handled=true;if(fatalUiFault)return;
                store.Log(LocalizedText.Get("UI 异常"), e.Exception);
                e.Handled = true;
                string log = Path.Combine(store.DataDirectory, "dock.log");
                if (faults.ShouldRecover(e.Exception, Environment.TickCount64))
                {
                    // Close only the transient surfaces whose state may be inconsistent; keep the Dock running.
                    try { window.RecoverFromUiFault(); tray.ShowBalloonTip(4000, "DockForWindows", LocalizedText.Get("界面出现错误，已关闭出错的面板，程序坞继续运行。详情见日志。"), Forms.ToolTipIcon.Warning); return; }
                    catch (Exception recovery) { store.Log(LocalizedText.Get("界面恢复失败"), recovery); }
                }
                fatalUiFault=true;
                MessageBox.Show(LocalizedText.Get("程序遇到错误，日志：") + log + "\n" + e.Exception.Message, "DockForWindows", MessageBoxButton.OK, MessageBoxImage.Error);
                app.Shutdown(1);
            };
            // Clicking the icon opens the settings, where everything else lives; the menu adds quit.
            var menu = TrayMenu.Create(window.OpenSettings, app.Shutdown,()=>model.Settings);

            tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) window.OpenSettings();else if(e.Button==Forms.MouseButtons.Right)app.Dispatcher.BeginInvoke(()=>TrayMenu.Show(menu),DispatcherPriority.Normal); };
            var registration = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => app.Dispatcher.BeginInvoke(window.Reveal), null, Timeout.Infinite, false);
            var settingsRegistration = ThreadPool.RegisterWaitForSingleObject(settingsSignal, (_, _) => app.Dispatcher.BeginInvoke(window.OpenSettings), null, Timeout.Infinite, false);
            var exitRegistration = ThreadPool.RegisterWaitForSingleObject(exitSignal, (_, _) => app.Dispatcher.BeginInvoke(() => app.Shutdown()), null, Timeout.Infinite, false);

            using var taskbarVisibility=new TaskbarVisibilityService(()=>model.Settings.HideTaskbarApplications,(message,error)=>store.Log(message,error));
            void OnSystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) => app.Dispatcher.BeginInvoke(() => { window.RefreshSystemAppearance(); window.RefreshSettingsAppearance(); }, DispatcherPriority.Background);
            void OnDisplayChanged(object? sender, EventArgs e) => app.Dispatcher.BeginInvoke(window.PositionDock, DispatcherPriority.Background);
            SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            bool drawerRestored = false;
            void RestoreDrawerFiles(bool allowElevation)
            {
                if (drawerRestored) return;
                drawerRestored = true;
                try { DesktopDrawerAttributes.RestoreAllToDesktop(store.DataDirectory, allowElevation); }
                catch (Exception ex) { store.Log("Restore drawer files on exit", ex); }
            }
            app.SessionEnding += (_, _) => RestoreDrawerFiles(allowElevation: false);
            app.Exit += (_, _) =>
            {
                registration.Unregister(null);
                settingsRegistration.Unregister(null);
                exitRegistration.Unregister(null);
                SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
                SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
                tray.Visible = false; menu.IsOpen=false;
                RestoreDrawerFiles(allowElevation: true);
                model.Save(); store.Log(LocalizedText.Get("程序退出"));
            };
            if (settings.AutoCollectDesktopOnStartup)
            {
                window.Loaded += (_, _) =>
                {
                    _ = System.Threading.Tasks.Task.Run(() =>
                    {
                        try
                        {
                            if (DesktopDrawerAttributes.CollectDesktopToDrawer(store.DataDirectory, allowElevation: true) > 0)
                                app.Dispatcher.BeginInvoke(window.ReloadDesktopDrawerFromDisk);
                        }
                        catch (Exception ex) { store.Log("Auto-collect desktop files to drawer on startup", ex); }
                    });
                };
            }
            if (store.RecoveryNotice is not null) window.Loaded += (_, _) => window.ShowError(store.RecoveryNotice);
            if (Array.Exists(args, a => a == "--settings")) window.Loaded += (_, _) => window.OpenSettings();
            return app.Run(window);
        }
        catch (Exception ex)
        {
            store.Log(LocalizedText.Get("启动失败"), ex);
            MessageBox.Show(LocalizedText.Get("启动失败：") + ex.Message, "DockForWindows", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
        finally { mutex.ReleaseMutex(); }
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
    private static Icon CreateTrayIcon()
    {
        using var stream = typeof(Program).Assembly.GetManifestResourceStream("DockForWindows.Assets.DockForWindows.ico")
            ?? throw new InvalidOperationException("Application icon is missing.");
        using var icon = new Icon(stream, 32, 32);
        return (Icon)icon.Clone();
    }
}
