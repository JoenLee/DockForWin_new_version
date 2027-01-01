using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DockForWindows.Models;
using DockForWindows.Services;

namespace DockForWindows.Views;

public sealed partial class DockWindow
{
    private HolidayEasterEggService? _holidayService;
    private DispatcherTimer? _holidayPollTimer;
    private Button? _holidayOrnament;
    private long _lastHolidayRemoteSyncTick;
    private bool _lastHolidayEnabledSetting;

    internal ActiveHolidayEasterEgg? ActiveHoliday => !ViewSettings.UseMilkFrogTheme && (ViewSettings.ShowHolidayEasterEggs || !string.IsNullOrWhiteSpace(_holidayService?.PreviewHolidayId)) ? _holidayService?.Current : null;
    internal string? PreviewHolidayId => _holidayService?.PreviewHolidayId;
    internal System.Collections.Generic.IReadOnlyList<HolidayEventConfig> GetAllHolidays() => _holidayService?.GetAllEvents() ?? Array.Empty<HolidayEventConfig>();
    internal async void SetPreviewHoliday(string? holidayId)
    {
        if (_closing || _holidayService is null) return;
        await _holidayService.SetPreviewHolidayAsync(holidayId);
        if (!_closing) ApplyActiveHolidayState();
    }
    internal event Action? ActiveHolidayChanged;

    private void InitializeDockHoliday()
    {
        _lastHolidayEnabledSetting = ViewSettings.ShowHolidayEasterEggs;
        _holidayService = new HolidayEasterEggService(_model.DataDirectory, log: (msg, ex) => _model.LogDiagnostic(msg, ex));
        _holidayService.SetEnabled(_lastHolidayEnabledSetting);
        _holidayService.Changed += () =>
        {
            if (!_closing && !Dispatcher.HasShutdownStarted)
                Dispatcher.BeginInvoke(DispatcherPriority.Normal, ApplyActiveHolidayState);
        };

        EnsureHolidayOrnamentElement();

        Loaded += async (_, _) =>
        {
            if (_closing || _holidayService is null) return;
            _lastHolidayRemoteSyncTick = Environment.TickCount64;
            await _holidayService.RefreshEvaluationAsync();
            if (!_closing) ApplyActiveHolidayState();
            _ = _holidayService.SyncRemoteAndEvaluateAsync();

            _holidayPollTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(30) };
            _holidayPollTimer.Tick += async (_, _) =>
            {
                if (_closing || _holidayService is null) return;
                long now = Environment.TickCount64;
                if (now - _lastHolidayRemoteSyncTick >= 3 * 3600 * 1000L)
                {
                    _lastHolidayRemoteSyncTick = now;
                    await _holidayService.SyncRemoteAndEvaluateAsync();
                }
                else
                {
                    await _holidayService.RefreshEvaluationAsync();
                }
            };
            _holidayPollTimer.Start();
        };

        Closed += (_, _) =>
        {
            _holidayPollTimer?.Stop();
            _holidayService?.Dispose();
        };
    }

    private void SyncHolidayEasterEggSetting(bool clearDismissedOnEnable = false)
    {
        if (_holidayService is null) return;
        bool enabled = ViewSettings.ShowHolidayEasterEggs;
        bool turnedOn = enabled && !_lastHolidayEnabledSetting;
        _lastHolidayEnabledSetting = enabled;
        _holidayService.SetEnabled(enabled, clearDismissedWhenEnabling: clearDismissedOnEnable && turnedOn);
        ApplyActiveHolidayState();
    }

    internal void DismissActiveHoliday()
    {
        var active = ActiveHoliday;
        if (active is not null)
            _holidayService?.Dismiss(active.SeasonKey);
    }

    private void EnsureHolidayOrnamentElement()
    {
        if (_holidayOrnament is not null) return;
        var btn = new Button
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Focusable = false,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            Opacity = 0
        };
        AutomationProperties.SetAutomationId(btn, "dock-holiday-ornament");
        _holidayOrnament = btn;
        _root.Children.Add(btn);
    }

    private void ApplyActiveHolidayState()
    {
        if (_closing) return;
        EnsureHolidayOrnamentElement();
        // Holiday decorations live in Settings & Launchpad only; no corner ornament or greeting popup on the Dock.
        if (_holidayOrnament is not null)
            _holidayOrnament.Visibility = Visibility.Collapsed;
        UpdateClickThrough();
        _launchpad?.RefreshHolidayBanner();
        ActiveHolidayChanged?.Invoke();
    }

    internal void ScheduleHolidayOrnamentPosition() { }

    private Int32Rect ComputeHolidayOrnamentHitRegion(NativeMethods.WindowRect winRect) => default;
}
