using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using DockForWindows.Models;
using DockForWindows.Services;

namespace DockForWindows.Views;

public sealed partial class DockWindow
{
    private readonly WindowsNotificationService _notifications = new();
    private NotificationBannerHost? _notificationBanners;
    private uint _testNotificationSeq = 900_000;

    internal NotificationAccessState NotificationAccessState => _notifications.AccessState;
    internal string NotificationStatusDetail => string.IsNullOrWhiteSpace(_notifications.StatusDetail)
        ? (WindowsNotificationService.HasPackageIdentity
            ? LocalizedText.Get("等待初始化 Windows 通知接入。")
            : LocalizedText.Get("当前为免安装运行模式，未注册 Windows 通知包身份（需注册稀疏包并以 EXE 启动）。"))
        : _notifications.StatusDetail;

    private void InitializeDockNotifications()
    {
        _notificationBanners = new NotificationBannerHost(this, ActivateNotificationSource, DismissNotificationFromBanner);
        _notificationBanners.LivePreviewClosed += () => NotificationLivePreviewClosed?.Invoke();
        _notifications.NotificationArrived += OnNotificationArrived;
        _notifications.NotificationsUpdated += OnNotificationsUpdated;
        _notifications.AccessStateChanged += OnNotificationAccessStateChanged;
        _notifications.DiagnosticMessage += OnNotificationDiagnostic;
        Loaded += (_, _) =>
        {
            SyncNotificationSettings();
            if (ViewSettings.NotificationsEnabled)
                _ = _notifications.InitializeAsync(requestPermission: true);
        };
        Closed += (_, _) =>
        {
            _notifications.NotificationArrived -= OnNotificationArrived;
            _notifications.NotificationsUpdated -= OnNotificationsUpdated;
            _notifications.AccessStateChanged -= OnNotificationAccessStateChanged;
            _notifications.DiagnosticMessage -= OnNotificationDiagnostic;
            _notificationBanners?.Dispose();
            _notificationBanners = null;
            _notifications.Dispose();
        };
    }

    private void OnNotificationDiagnostic(string message)
    {
        _model.LogDiagnostic("WindowsNotification " + message);
    }

    private void OnNotificationAccessStateChanged(NotificationAccessState state)
    {
        _model.LogDiagnostic($"WindowsNotification AccessState={state}: {_notifications.StatusDetail}");
    }

    private void OnNotificationArrived(DockNotification notification)
    {
        if (_closing || Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_closing || !ViewSettings.NotificationsEnabled || ViewSettings.NotificationDoNotDisturb)
            {
                _model.LogDiagnostic($"WindowsNotification BannerSkipped id={notification.Id} enabled={ViewSettings.NotificationsEnabled} dnd={ViewSettings.NotificationDoNotDisturb}");
                return;
            }
            var matched = FindMatchingDockItem(notification);
            int unread = matched?.UnreadCount ?? 1;
            _model.LogDiagnostic($"WindowsNotification ShowBanner id={notification.Id} app='{notification.AppDisplayName}' aumid='{notification.AppUserModelId}' title='{notification.Title}' matched='{matched?.Name ?? ""}' pos={ViewSettings.NotificationPosition}");
            _notificationBanners?.Show(notification, matched?.Icon, Math.Max(1, unread), ViewSettings, _palette, _screen);
        }, DispatcherPriority.Normal);
    }

    private void OnNotificationsUpdated(IReadOnlyList<DockNotification> snapshot)
    {
        if (_closing || Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_closing) return;
            ApplyNotificationCounts(snapshot);
        }, DispatcherPriority.Background);
    }

    private DockItem? FindMatchingDockItem(DockNotification notification)
    {
        foreach (var item in _model.Items)
            if (WindowsNotificationService.MatchesItem(notification, item))
                return item;
        return null;
    }

    private void ApplyNotificationCounts(IReadOnlyList<DockNotification> snapshot)
    {
        bool enabled = ViewSettings.NotificationsEnabled;
        foreach (var item in _model.Items)
        {
            if (!enabled || item.Pin.Kind == ItemKind.RecycleBin)
            {
                item.UnreadCount = 0;
                continue;
            }
            int count = 0;
            for (int i = 0; i < snapshot.Count; i++)
                if (WindowsNotificationService.MatchesItem(snapshot[i], item))
                    count++;
            item.UnreadCount = count;
        }
    }

    internal void SyncNotificationSettings()
    {
        bool showBadges = ViewSettings.NotificationShowBadges;
        bool dnd = ViewSettings.NotificationDoNotDisturb;
        var children = _strip.Children;
        for (int i = 0; i < children.Count; i++)
            if (children[i] is DockTile tile)
                tile.SetNotificationPolicy(showBadges, dnd);
        _notificationBanners?.RefreshMaterial(ViewSettings, _palette);
        _notifications.SetSuppressNativeToast(ViewSettings.NotificationsEnabled && !ViewSettings.NotificationDoNotDisturb && ViewSettings.NotificationSuppressNative);
        if (ViewSettings.NotificationsEnabled && _notifications.AccessState == NotificationAccessState.Unchecked && IsLoaded)
            _ = _notifications.InitializeAsync(requestPermission: true);
        ApplyNotificationCounts(_notifications.Snapshot());
    }

    internal void ClearItemNotifications(DockItem item)
    {
        item.UnreadCount = 0;
        item.NeedsAttention = false;
        foreach (var w in item.Windows) _attentionWindows.Remove(w.Handle);
        _notifications.RemoveNotificationsFor(n => WindowsNotificationService.MatchesItem(n, item));
        UpdateAttentionState();
    }

    internal bool HasAnyUnreadBadges()
    {
        for (int i = 0; i < _model.Items.Count; i++)
        {
            var item = _model.Items[i];
            if (item.UnreadCount > 0 || item.NeedsAttention) return true;
        }
        return false;
    }

    internal void ClearAllNotifications()
    {
        _attentionWindows.Clear();
        for (int i = 0; i < _model.Items.Count; i++)
        {
            _model.Items[i].UnreadCount = 0;
            _model.Items[i].NeedsAttention = false;
        }
        _notificationBanners?.DismissAll();
        _notifications.ClearAll();
        UpdateAttentionState();
    }

    internal void ToggleDoNotDisturb()
    {
        bool next = !ViewSettings.NotificationDoNotDisturb;
        _model.Settings.NotificationDoNotDisturb = next;
        if (_previewSettings is not null) _previewSettings.NotificationDoNotDisturb = next;
        _model.Save();
        SyncNotificationSettings();
    }

    internal async Task<NotificationAccessState> RequestNotificationPermissionAsync()
    {
        var state = await _notifications.InitializeAsync(requestPermission: true);
        if (state is NotificationAccessState.Denied or NotificationAccessState.Unspecified)
            WindowsNotificationService.OpenNotificationPrivacySettings();
        return state;
    }

    internal Task<(bool Ok, string Message)> RegisterNotificationIdentityAsync()
        => WindowsNotificationService.RegisterSparsePackageAsync();

    internal event Action? NotificationLivePreviewClosed;
    internal bool IsNotificationLivePreviewActive => _notificationBanners?.IsLivePreviewActive == true;

    internal void SetNotificationLivePreview(bool enabled, DockSettings? draft = null)
    {
        if (_closing) return;
        if (!enabled)
        {
            _notificationBanners?.CloseLivePreview();
            return;
        }
        var preview = (draft ?? ViewSettings).Copy();
        preview.Normalize();
        preview.NotificationsEnabled = true;
        preview.NotificationDoNotDisturb = false;
        var sample = new DockNotification(
            899_999,
            "DockForWindows.LivePreview",
            "DockForWin",
            LocalizedText.Get("测试通知提醒"),
            LocalizedText.Get("当前为实时材质预览，拖动滑块即可在桌面查看变化。"),
            DateTimeOffset.Now,
            IsSynthetic: true);
        _notificationBanners?.ShowOrUpdateLivePreview(sample, IosStyles.AppIcon(), preview, new Palette(preview), _screen);
    }

    internal void ShowTestNotification(DockSettings? draft = null)
    {
        if (_closing) return;
        var preview = (draft ?? ViewSettings).Copy();
        preview.Normalize();
        preview.NotificationsEnabled = true;
        preview.NotificationDoNotDisturb = false;
        uint seq = ++_testNotificationSeq;
        int idx = (int)(seq % 4);
        string appName = idx switch
        {
            0 or 1 => "QQ",
            2 => "ChatGPT",
            _ => "DockForWin"
        };
        string aumid = idx switch
        {
            0 or 1 => "QQ",
            2 => "OpenAI.Codex_2p2nqsd0c76g0!App",
            _ => "DockForWindows.Preview"
        };
        string title = idx switch
        {
            0 => UiText.IsEnglish ? "QQ Message" : "我的手机",
            1 => UiText.IsEnglish ? "QQ Group" : "产品讨论群",
            2 => UiText.IsEnglish ? "ChatGPT Reply Ready" : "ChatGPT 回复完成",
            _ => UiText.IsEnglish ? "Calendar Reminder" : "日程提醒"
        };
        string body = idx switch
        {
            0 => UiText.IsEnglish ? "Same-app messages stack together and stay for 5 minutes before stashing to the side." : "同应用消息会自动归为一组堆叠，5 分钟后自动收起到右侧拉栏。",
            1 => UiText.IsEnglish ? "Click the stash circle on the left of Show more to tuck notifications to the right edge." : "点击「展开」左侧的收回圆圈可立即收到右侧拉栏，点击侧边拉栏随时拉出。",
            2 => UiText.IsEnglish ? "Different apps form separate grouped stacks automatically." : "不同应用会自动分组排列，互不混杂。",
            _ => UiText.IsEnglish ? "Hover to dismiss a single card, or click X to clear all notifications." : "悬停可关闭单条通知，点击右上角 × 可清除全部通知。"
        };
        var sample = new DockNotification(
            seq,
            aumid,
            appName,
            title,
            body,
            DateTimeOffset.Now,
            IsSynthetic: true);
        var matched = FindMatchingDockItem(sample);
        var previewPalette = new Palette(preview);
        _notificationBanners?.Show(sample, matched?.Icon ?? IosStyles.AppIcon(), 1, preview, previewPalette, _screen);
    }

    private void ActivateNotificationSource(DockNotification notification)
    {
        if (!notification.IsSynthetic) _notifications.RemoveNotification(notification.Id);
        var matched = FindMatchingDockItem(notification);
        if (matched is null) return;
        ClearItemNotifications(matched);
        if (matched.IsRunning) ActivateTrackedWindow(matched.Windows[0]);
        else try { _launcher.Launch(matched.Pin); } catch (Exception ex) { ShowError(ex.Message); }
    }

    private void DismissNotificationFromBanner(DockNotification notification)
    {
        if (!notification.IsSynthetic) _notifications.RemoveNotification(notification.Id);
    }
}
