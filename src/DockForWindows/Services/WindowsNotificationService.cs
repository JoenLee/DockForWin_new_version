using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using DockForWindows.Models;
using Windows.Foundation;
using Windows.Management.Deployment;
using Windows.Storage.Streams;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace DockForWindows.Services;

public enum NotificationAccessState
{
    Unchecked,
    NoPackageIdentity,
    Allowed,
    Denied,
    Unspecified,
    Unsupported
}

public sealed record DockNotification(
    uint Id,
    string AppUserModelId,
    string AppDisplayName,
    string Title,
    string Body,
    DateTimeOffset ReceivedAt,
    byte[]? AppLogoBytes = null,
    bool IsSynthetic = false);

/// <summary>
/// Dual-engine Windows notification service:
/// - Packaged mode (MSIX Sparse Package): official WinRT UserNotificationListener + 450ms polling fallback.
/// - Normal unpackaged mode (no Developer Mode required): official Win32 + UI Automation Shell Toast watcher.
/// </summary>
public sealed class WindowsNotificationService : IDisposable
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, StringBuilder? packageFullName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint hWndParent, nint hWndChildAfter, string? lpszClass, string? lpszWindow);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint hWnd, StringBuilder lpString, int nMaxCount);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hWnd, out NativeMethods.WindowRect lpRect);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);
    private const int DwmwaCloaked = 14;

    private readonly object _gate = new();
    private readonly Dictionary<uint, DockNotification> _active = new();
    private readonly HashSet<uint> _seenIds = new();
    private readonly Dictionary<string, long> _recentShellSignatures = new(StringComparer.Ordinal);
    private readonly HashSet<nint> _loggedShellHwnds = new();
    private readonly ConcurrentDictionary<string, byte[]?> _logoCache = new(StringComparer.OrdinalIgnoreCase);
    private UserNotificationListener? _listener;
    private CancellationTokenSource? _pollCts;
    private bool _initialized;
    private bool _shellWatcherStarted;
    private bool _disposed;
    private int _syncing;
    private int _resyncPending;
    private int _pendingAnnounce;
    private int _shellToastSeq = 500_000;
    private volatile bool _suppressNativeToast = true;
    private int _emptyShellTicks;
    private HashSet<int> _cachedShellHostPids = new();
    private int _cachedExplorerPid;
    private long _cachedShellHostCheckedTick;

    public void SetSuppressNativeToast(bool enabled) => _suppressNativeToast = enabled;

    public NotificationAccessState AccessState { get; private set; } = NotificationAccessState.Unchecked;
    public string StatusDetail { get; private set; } = "";
    public static bool HasPackageIdentity => CheckPackageIdentity(out _);

    public event Action<DockNotification>? NotificationArrived;
    public event Action<IReadOnlyList<DockNotification>>? NotificationsUpdated;
    public event Action<NotificationAccessState>? AccessStateChanged;
    public event Action<string>? DiagnosticMessage;

    public static bool CheckPackageIdentity(out string packageFullName)
    {
        uint length = 0;
        int rc = GetCurrentPackageFullName(ref length, null);
        if (rc == 122 && length > 0)
        {
            var sb = new StringBuilder((int)length);
            if (GetCurrentPackageFullName(ref length, sb) == 0)
            {
                packageFullName = sb.ToString();
                return true;
            }
        }
        packageFullName = "";
        return false;
    }

    public IReadOnlyList<DockNotification> Snapshot()
    {
        lock (_gate) return _active.Values.OrderByDescending(n => n.ReceivedAt).ToList();
    }

    public async Task<NotificationAccessState> InitializeAsync(bool requestPermission = true)
    {
        if (_disposed) return AccessState;
        if (!CheckPackageIdentity(out _))
        {
            StartShellToastWatcher();
            SetAccessState(NotificationAccessState.Allowed,
                LocalizedText.Get("普通模式：已实时监听系统弹窗通知（无需开发者模式；系统勿扰隐藏弹窗时需注册通知包身份）。"));
            return AccessState;
        }
        try
        {
            var listener = _listener ??= UserNotificationListener.Current;
            if (listener is null)
            {
                SetAccessState(NotificationAccessState.Unsupported, LocalizedText.Get("当前系统不支持 Windows 通知监听接口。"));
                return AccessState;
            }
            var status = requestPermission
                ? await listener.RequestAccessAsync().AsTask()
                : listener.GetAccessStatus();
            var mapped = status switch
            {
                UserNotificationListenerAccessStatus.Allowed => NotificationAccessState.Allowed,
                UserNotificationListenerAccessStatus.Denied => NotificationAccessState.Denied,
                _ => NotificationAccessState.Unspecified
            };
            string detail = mapped switch
            {
                NotificationAccessState.Allowed => LocalizedText.Get("已接入 Windows 通知中心，实时接收系统与应用通知。"),
                NotificationAccessState.Denied => LocalizedText.Get("Windows 通知访问权限被拒绝，请在系统隐私设置中允许访问。"),
                _ => LocalizedText.Get("尚未授予 Windows 通知访问权限。")
            };
            SetAccessState(mapped, detail);
            if (mapped == NotificationAccessState.Allowed)
            {
                await SyncNotificationsAsync(announceNew: false);
                if (!_initialized)
                {
                    _initialized = true;
                    listener.NotificationChanged += OnListenerChanged;
                    StartWinRtPollingLoop();
                }
            }
            return AccessState;
        }
        catch (Exception ex)
        {
            SetAccessState(NotificationAccessState.Unsupported, ex.Message);
            return AccessState;
        }
    }

    private void StartWinRtPollingLoop()
    {
        _pollCts?.Cancel();
        _pollCts?.Dispose();
        var cts = _pollCts = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            // NotificationChanged fires within ~40ms in packaged mode; use a low-overhead 5s safety-net poll.
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
            try
            {
                while (await timer.WaitForNextTickAsync(cts.Token))
                {
                    if (_disposed || AccessState != NotificationAccessState.Allowed) break;
                    await SyncNotificationsAsync(announceNew: true);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { DiagnosticMessage?.Invoke($"WinRT poll loop stopped: {ex.Message}"); }
        }, cts.Token);
    }

    private void StartShellToastWatcher()
    {
        if (_shellWatcherStarted || _disposed) return;
        _shellWatcherStarted = true;
        _pollCts?.Cancel();
        _pollCts?.Dispose();
        var cts = _pollCts = new CancellationTokenSource();
        DiagnosticMessage?.Invoke("ShellToastWatcher started (normal unpackaged mode)");
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
            var visibleSignatures = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                while (await timer.WaitForNextTickAsync(cts.Token))
                {
                    if (_disposed) break;
                    PollShellToastsOnce(visibleSignatures);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { DiagnosticMessage?.Invoke($"ShellToastWatcher stopped: {ex.Message}"); }
        }, cts.Token);
    }

    private HashSet<int> GetShellHostPids()
    {
        long now = Environment.TickCount64;
        if (_cachedShellHostPids.Count > 0 && now - _cachedShellHostCheckedTick < 4000)
            return _cachedShellHostPids;
        _cachedShellHostCheckedTick = now;
        var next = new HashSet<int>();
        string[] names = { "ShellExperienceHost", "ShellHost", "ApplicationFrameHost" };
        foreach (string name in names)
        {
            try
            {
                var procs = Process.GetProcessesByName(name);
                for (int i = 0; i < procs.Length; i++)
                {
                    next.Add(procs[i].Id);
                    procs[i].Dispose();
                }
            }
            catch { }
        }
        _cachedShellHostPids = next;
        try
        {
            var exps = Process.GetProcessesByName("explorer");
            _cachedExplorerPid = exps.Length > 0 ? exps[0].Id : 0;
            for (int i = 0; i < exps.Length; i++) exps[i].Dispose();
        }
        catch { _cachedExplorerPid = 0; }
        return next;
    }

    private int GetExplorerPid() => _cachedExplorerPid;

    private static bool IsWindowCloaked(nint hwnd)
        => DwmGetWindowAttribute(hwnd, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    private static readonly string[] NonToastShellTitles =
    {
        "开始", "Start", "搜索", "Search", "快速设置", "Quick settings",
        "通知中心", "Notification Center", "任务视图", "Task View",
        "剪贴板", "Clipboard", "小组件", "Widgets", "Windows 输入体验", "Windows Input Experience"
    };

    private static bool IsExcludedNonToastTitle(string title)
    {
        if (string.IsNullOrEmpty(title)) return false;
        for (int i = 0; i < NonToastShellTitles.Length; i++)
            if (string.Equals(title, NonToastShellTitles[i], StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private static readonly string[] ShellToastWindowClasses =
    {
        "Windows.UI.Core.CoreWindow",
        "XamlExplorerHostIslandWindow",
        "Xaml_WindowedPopupClass",
        "WinUIDesktopWin32WindowClass"
    };

    private void PollShellToastsOnce(HashSet<string> previousVisibleSignatures)
    {
        var shellPids = GetShellHostPids();
        int explorerPid = GetExplorerPid();
        if (shellPids.Count == 0 && explorerPid <= 0) return;

        var candidates = new List<(nint Hwnd, string ClassName, string Title, int Width, int Height)>();
        var txtBuf = new StringBuilder(128);
        for (int cIdx = 0; cIdx < ShellToastWindowClasses.Length; cIdx++)
        {
            string cls = ShellToastWindowClasses[cIdx];
            nint hwnd = 0;
            int guard = 0;
            // FindWindowEx(0, ...) traverses ZBID_IMMERSIVE_NOTIFICATION bands that EnumWindows hides.
            while (guard++ < 64 && (hwnd = FindWindowEx(0, hwnd, cls, null)) != 0)
            {
                if (!IsWindowVisible(hwnd) || IsWindowCloaked(hwnd)) continue;
                GetWindowThreadProcessId(hwnd, out uint pid);
                if (!shellPids.Contains((int)pid) && (int)pid != explorerPid) continue;
                txtBuf.Clear();
                GetWindowText(hwnd, txtBuf, txtBuf.Capacity);
                string title = txtBuf.ToString().Trim();
                if (IsExcludedNonToastTitle(title)) continue;
                if (!GetWindowRect(hwnd, out var rect)) continue;
                int w = rect.Right - rect.Left;
                int h = rect.Bottom - rect.Top;
                if (w < 100 || h < 40) continue;
                candidates.Add((hwnd, cls, title, w, h));
            }
        }

        if (candidates.Count == 0)
        {
            if (++_emptyShellTicks >= 3)
            {
                previousVisibleSignatures.Clear();
                _loggedShellHwnds.Clear();
            }
            return;
        }
        _emptyShellTicks = 0;

        var currentVisibleSignatures = new HashSet<string>(StringComparer.Ordinal);
        long nowTick = Environment.TickCount64;
        var newlyArrived = new List<DockNotification>();
        List<DockNotification>? updatedSnapshot = null;

        for (int i = 0; i < candidates.Count; i++)
        {
            var c = candidates[i];
            var (hasToastMarker, texts, dismissBtn) = ReadShellToastElements(c.Hwnd, IsShellToastWindowTitle(c.Title));
            if (_loggedShellHwnds.Add(c.Hwnd))
            {
                string preview = string.Join(" | ", texts.Take(8).Select(t => $"{t.AutomationId}:{t.Name}"));
                DiagnosticMessage?.Invoke($"ShellCandidate hwnd=0x{c.Hwnd:X} cls='{c.ClassName}' title='{c.Title}' size={c.Width}x{c.Height} marker={hasToastMarker} dismiss={dismissBtn is not null} texts=[{preview}]");
            }
            if (!hasToastMarker || texts.Count == 0) continue;
            uint id = (uint)Interlocked.Increment(ref _shellToastSeq);
            var parsed = ParseShellToastTexts(texts, id, DateTimeOffset.Now);
            if (parsed is null) continue;
            if (_suppressNativeToast && dismissBtn is not null)
                TryDismissNativeToast(dismissBtn);
            string sig = $"{parsed.AppDisplayName}\0{parsed.Title}\0{parsed.Body}";
            currentVisibleSignatures.Add(sig);
            if (previousVisibleSignatures.Contains(sig)) continue;
            lock (_gate)
            {
                if (_recentShellSignatures.TryGetValue(sig, out long lastTick) && nowTick - lastTick < 10_000)
                    continue;
                _recentShellSignatures[sig] = nowTick;
                if (_recentShellSignatures.Count > 64)
                {
                    var stale = _recentShellSignatures.Where(kv => nowTick - kv.Value > 20_000).Select(kv => kv.Key).ToList();
                    foreach (var k in stale) _recentShellSignatures.Remove(k);
                }
                _active[parsed.Id] = parsed;
                if (_active.Count > 40)
                {
                    var oldest = _active.Values.OrderBy(n => n.ReceivedAt).Take(_active.Count - 40).Select(n => n.Id).ToList();
                    foreach (var oldId in oldest) _active.Remove(oldId);
                }
                updatedSnapshot = _active.Values.OrderByDescending(n => n.ReceivedAt).ToList();
            }
            newlyArrived.Add(parsed);
        }

        previousVisibleSignatures.Clear();
        foreach (var s in currentVisibleSignatures) previousVisibleSignatures.Add(s);

        if (updatedSnapshot is not null)
            NotificationsUpdated?.Invoke(updatedSnapshot);
        foreach (var item in newlyArrived)
        {
            DiagnosticMessage?.Invoke($"ShellToast captured app='{item.AppDisplayName}' title='{item.Title}'");
            NotificationArrived?.Invoke(item);
        }
    }

    internal static bool IsShellToastWindowTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return false;
        return string.Equals(title, "新通知", StringComparison.OrdinalIgnoreCase)
            || string.Equals(title, "New notification", StringComparison.OrdinalIgnoreCase)
            || title.IndexOf("新通知", StringComparison.OrdinalIgnoreCase) >= 0
            || title.IndexOf("New notification", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private void TryDismissNativeToast(AutomationElement dismissButton)
    {
        try
        {
            if (dismissButton.TryGetCurrentPattern(InvokePattern.Pattern, out object pattern) && pattern is InvokePattern invoker)
                invoker.Invoke();
        }
        catch { }
    }

    private (bool HasToastMarker, List<(string AutomationId, string Name)> Texts, AutomationElement? DismissButton) ReadShellToastElements(nint hwnd, bool titleMatchedToast)
    {
        var result = new List<(string AutomationId, string Name)>();
        bool hasToastMarker = titleMatchedToast;
        AutomationElement? dismissButton = null;
        try
        {
            var root = AutomationElement.FromHandle(hwnd);
            if (root is null) return (false, result, null);
            string rootName = (root.Current.Name ?? "").Trim();
            if (IsShellToastWindowTitle(rootName)) hasToastMarker = true;
            var all = root.FindAll(TreeScope.Descendants, Condition.TrueCondition);
            if (all is null) return (hasToastMarker, result, null);
            int limit = Math.Min(all.Count, 140);
            for (int i = 0; i < limit; i++)
            {
                try
                {
                    var el = all[i];
                    var ct = el.Current.ControlType;
                    string aid = (el.Current.AutomationId ?? "").Trim();
                    string cls = (el.Current.ClassName ?? "").Trim();
                    string name = (el.Current.Name ?? "").Trim();
                    if (!hasToastMarker && (
                        cls.IndexOf("Toast", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        aid.IndexOf("Toast", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        aid.Equals("SenderName", StringComparison.OrdinalIgnoreCase) ||
                        aid.Equals("Title", StringComparison.OrdinalIgnoreCase) ||
                        aid.Equals("TitleText", StringComparison.OrdinalIgnoreCase) ||
                        aid.Equals("MessageText", StringComparison.OrdinalIgnoreCase) ||
                        aid.Equals("AppNameText", StringComparison.OrdinalIgnoreCase) ||
                        aid.Equals("DismissButton", StringComparison.OrdinalIgnoreCase) ||
                        aid.Equals("SettingsButton", StringComparison.OrdinalIgnoreCase) ||
                        aid.Equals("NormalToastView", StringComparison.OrdinalIgnoreCase) ||
                        IsShellToastWindowTitle(name)))
                    {
                        hasToastMarker = true;
                    }
                    if (ct == ControlType.Text && !string.IsNullOrEmpty(name))
                        result.Add((aid, name));
                    else if (dismissButton is null && ct == ControlType.Button && IsDismissButton(aid, name))
                        dismissButton = el;
                    else if (ct == ControlType.Button && !string.IsNullOrEmpty(aid) && aid.IndexOf("Dismiss", StringComparison.OrdinalIgnoreCase) >= 0)
                        dismissButton = el;
                }
                catch { }
            }
            if (dismissButton is null && hasToastMarker)
            {
                // Fallback: on Win11 Chinese/English toast, the dismiss button is typically the last top-bar Button whose name isn't "更多选项"/"More options".
                for (int i = 0; i < limit; i++)
                {
                    try
                    {
                        var el = all[i];
                        if (el.Current.ControlType != ControlType.Button) continue;
                        string aid = (el.Current.AutomationId ?? "").Trim();
                        string name = (el.Current.Name ?? "").Trim();
                        if (aid.IndexOf("Settings", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            name.IndexOf("更多", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            name.IndexOf("设置", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            name.IndexOf("More", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            name.IndexOf("Settings", StringComparison.OrdinalIgnoreCase) >= 0)
                            continue;
                        if (aid.IndexOf("Close", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            name.IndexOf("关", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            name.IndexOf("消", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            name.IndexOf("驳回", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            name.IndexOf("Dismiss", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            name.IndexOf("Close", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            dismissButton = el;
                            break;
                        }
                    }
                    catch { }
                }
            }
        }
        catch (Exception ex)
        {
            DiagnosticMessage?.Invoke($"ReadShellToastElements hwnd=0x{hwnd:X} error: {ex.GetType().Name}: {ex.Message}");
        }
        return (hasToastMarker, result, dismissButton);
    }

    private static bool IsDismissButton(string aid, string name)
    {
        if (aid.IndexOf("Dismiss", StringComparison.OrdinalIgnoreCase) >= 0 ||
            aid.Equals("CloseButton", StringComparison.OrdinalIgnoreCase) ||
            aid.Equals("Close", StringComparison.OrdinalIgnoreCase))
            return true;
        return string.Equals(name, "关闭", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "关闭通知", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "忽略通知", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "清除通知", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "Dismiss", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "Dismiss notification", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "Close", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "Close notification", StringComparison.OrdinalIgnoreCase);
    }

    private static readonly HashSet<string> BoilerplateToastTexts = new(StringComparer.OrdinalIgnoreCase)
    {
        "关闭", "关闭通知", "更多选项", "设置", "通知设置", "展开", "折叠", "清除", "全部清除",
        "Close", "Dismiss", "More options", "Settings", "Notification settings", "Expand", "Collapse", "Clear", "Clear all"
    };

    internal static DockNotification? ParseShellToastTexts(IReadOnlyList<(string AutomationId, string Name)> elements, uint id, DateTimeOffset now)
    {
        if (elements is null || elements.Count == 0) return null;
        string appName = "";
        string title = "";
        var bodyParts = new List<string>();
        var orderedFallback = new List<string>();

        for (int i = 0; i < elements.Count; i++)
        {
            string aid = (elements[i].AutomationId ?? "").Trim();
            string text = (elements[i].Name ?? "").Trim();
            if (string.IsNullOrEmpty(text) || BoilerplateToastTexts.Contains(text)) continue;

            if (aid.Equals("SenderName", StringComparison.OrdinalIgnoreCase) ||
                aid.Equals("AppNameText", StringComparison.OrdinalIgnoreCase) ||
                aid.Equals("HeaderText", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(appName)) appName = text;
            }
            else if (aid.Equals("Title", StringComparison.OrdinalIgnoreCase) ||
                     aid.Equals("TitleText", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(title)) title = text;
            }
            else if (aid.Equals("MessageText", StringComparison.OrdinalIgnoreCase) ||
                     aid.Equals("BodyText", StringComparison.OrdinalIgnoreCase) ||
                     aid.Equals("AttributionText", StringComparison.OrdinalIgnoreCase))
            {
                bodyParts.Add(text);
            }
            else
            {
                orderedFallback.Add(text);
            }
        }

        if (string.IsNullOrEmpty(appName) && string.IsNullOrEmpty(title) && bodyParts.Count == 0)
        {
            if (orderedFallback.Count == 0) return null;
            if (orderedFallback.Count == 1)
            {
                appName = LocalizedText.Get("系统通知");
                title = orderedFallback[0];
            }
            else if (orderedFallback.Count == 2)
            {
                appName = orderedFallback[0];
                title = orderedFallback[0];
                bodyParts.Add(orderedFallback[1]);
            }
            else
            {
                appName = orderedFallback[0];
                title = orderedFallback[1];
                for (int i = 2; i < orderedFallback.Count; i++) bodyParts.Add(orderedFallback[i]);
            }
        }
        else
        {
            if (string.IsNullOrEmpty(title) && orderedFallback.Count > 0)
            {
                title = orderedFallback[0];
                for (int i = 1; i < orderedFallback.Count; i++) bodyParts.Add(orderedFallback[i]);
            }
            else if (bodyParts.Count == 0 && orderedFallback.Count > 0)
            {
                bodyParts.AddRange(orderedFallback);
            }
            if (string.IsNullOrEmpty(title)) title = appName;
            if (string.IsNullOrEmpty(appName)) appName = title;
        }

        string body = string.Join(" ", bodyParts.Where(p => !string.IsNullOrWhiteSpace(p) && !string.Equals(p, title, StringComparison.Ordinal)));
        return new DockNotification(id, "", appName, title, body, now);
    }

    private void SetAccessState(NotificationAccessState state, string detail)
    {
        bool changed = AccessState != state || StatusDetail != detail;
        AccessState = state;
        StatusDetail = detail;
        if (changed) AccessStateChanged?.Invoke(state);
    }

    private void OnListenerChanged(UserNotificationListener sender, UserNotificationChangedEventArgs args)
    {
        if (_disposed) return;
        DiagnosticMessage?.Invoke($"NotificationChanged kind={args.ChangeKind} id={args.UserNotificationId}");
        _ = SyncNotificationsAsync(announceNew: true, addedHintId: args.ChangeKind == UserNotificationChangedKind.Added ? args.UserNotificationId : null);
    }

    public async Task SyncNotificationsAsync(bool announceNew, uint? addedHintId = null)
    {
        if (_disposed || _listener is null || AccessState != NotificationAccessState.Allowed) return;
        if (announceNew) Interlocked.Exchange(ref _pendingAnnounce, 1);
        if (Interlocked.Exchange(ref _syncing, 1) != 0)
        {
            Interlocked.Exchange(ref _resyncPending, 1);
            return;
        }
        bool currentAnnounce = announceNew;
        uint? hintId = addedHintId;
        try
        {
            while (!_disposed && _listener is not null && AccessState == NotificationAccessState.Allowed)
            {
                Interlocked.Exchange(ref _resyncPending, 0);
                if (Interlocked.Exchange(ref _pendingAnnounce, 0) != 0) currentAnnounce = true;
                var rawList = await _listener.GetNotificationsAsync(NotificationKinds.Toast).AsTask();
                var nextMap = new Dictionary<uint, DockNotification>(rawList.Count);
                var newlyArrived = new List<DockNotification>();
                foreach (var raw in rawList)
                {
                    if (_disposed) return;
                    DockNotification? existing;
                    lock (_gate) _active.TryGetValue(raw.Id, out existing);
                    if (existing is not null)
                    {
                        nextMap[existing.Id] = existing;
                        continue;
                    }
                    var parsed = await ConvertAsync(raw);
                    if (parsed is null) continue;
                    nextMap[parsed.Id] = parsed;
                }
                if (hintId is uint targetId && !nextMap.ContainsKey(targetId))
                {
                    try
                    {
                        var direct = _listener.GetNotification(targetId);
                        if (direct is not null)
                        {
                            var parsedDirect = await ConvertAsync(direct);
                            if (parsedDirect is not null) nextMap[parsedDirect.Id] = parsedDirect;
                        }
                    }
                    catch (Exception ex)
                    {
                        DiagnosticMessage?.Invoke($"GetNotification({targetId}) failed: {ex.Message}");
                    }
                }
                hintId = null;
                List<DockNotification> snapshot;
                bool activeChanged;
                lock (_gate)
                {
                    activeChanged = _active.Count != nextMap.Count;
                    if (!activeChanged)
                    {
                        foreach (var id in nextMap.Keys)
                            if (!_active.ContainsKey(id)) { activeChanged = true; break; }
                    }
                    foreach (var pair in nextMap)
                    {
                        if (_seenIds.Add(pair.Key) && currentAnnounce)
                            newlyArrived.Add(pair.Value);
                    }
                    _active.Clear();
                    foreach (var pair in nextMap) _active[pair.Key] = pair.Value;
                    if (_seenIds.Count > 512)
                    {
                        _seenIds.IntersectWith(nextMap.Keys);
                    }
                    snapshot = _active.Values.OrderByDescending(n => n.ReceivedAt).ToList();
                }
                if (activeChanged || newlyArrived.Count > 0 || !currentAnnounce)
                {
                    DiagnosticMessage?.Invoke($"Synced raw={rawList.Count} active={snapshot.Count} new={newlyArrived.Count} announce={currentAnnounce}");
                    NotificationsUpdated?.Invoke(snapshot);
                }
                if (currentAnnounce && newlyArrived.Count > 0)
                {
                    foreach (var item in newlyArrived.OrderBy(n => n.ReceivedAt))
                        NotificationArrived?.Invoke(item);
                }
                if (Interlocked.Exchange(ref _resyncPending, 0) == 0) break;
                currentAnnounce = true;
            }
        }
        catch (Exception ex)
        {
            DiagnosticMessage?.Invoke($"SyncNotificationsAsync error: {ex.GetType().Name}: {ex.Message}");
        }
        finally { Interlocked.Exchange(ref _syncing, 0); }
    }

    private async Task<DockNotification?> ConvertAsync(UserNotification raw)
    {
        try
        {
            string aumid = "";
            string appName = "";
            byte[]? logo = null;
            if (raw.AppInfo is { } appInfo)
            {
                aumid = appInfo.AppUserModelId ?? "";
                appName = appInfo.DisplayInfo?.DisplayName ?? "";
                logo = await LoadLogoCachedAsync(aumid, appInfo);
            }
            var visual = raw.Notification?.Visual;
            var binding = visual?.GetBinding(KnownNotificationBindings.ToastGeneric)
                ?? visual?.Bindings?.FirstOrDefault();
            var lines = new List<string>();
            if (binding is not null)
            {
                foreach (var elem in binding.GetTextElements())
                {
                    string text = (elem.Text ?? "").Trim();
                    if (!string.IsNullOrEmpty(text)) lines.Add(text);
                }
            }
            string title = lines.Count > 0 ? lines[0] : (string.IsNullOrWhiteSpace(appName) ? LocalizedText.Get("系统通知") : appName);
            string body = lines.Count > 1 ? string.Join(" ", lines.Skip(1)) : "";
            if (string.IsNullOrWhiteSpace(appName)) appName = title;
            return new DockNotification(raw.Id, aumid, appName, title, body, raw.CreationTime, logo);
        }
        catch (Exception ex)
        {
            DiagnosticMessage?.Invoke($"ConvertAsync id={raw.Id} error: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    private async Task<byte[]?> LoadLogoCachedAsync(string aumid, Windows.ApplicationModel.AppInfo appInfo)
    {
        if (string.IsNullOrWhiteSpace(aumid)) return null;
        if (_logoCache.TryGetValue(aumid, out var cached)) return cached;
        try
        {
            var streamRef = appInfo.DisplayInfo?.GetLogo(new Size(64, 64));
            if (streamRef is null) { _logoCache[aumid] = null; return null; }
            using var stream = await streamRef.OpenReadAsync().AsTask();
            uint size = (uint)Math.Min(stream.Size, 512 * 1024);
            if (size == 0) { _logoCache[aumid] = null; return null; }
            using var input = stream.GetInputStreamAt(0);
            using var reader = new DataReader(input);
            uint loaded = await reader.LoadAsync(size).AsTask();
            var bytes = new byte[loaded];
            reader.ReadBytes(bytes);
            _logoCache[aumid] = bytes;
            return bytes;
        }
        catch
        {
            _logoCache[aumid] = null;
            return null;
        }
    }

    public void RemoveNotification(uint id)
    {
        if (_disposed) return;
        try { _listener?.RemoveNotification(id); } catch { }
        List<DockNotification> snapshot;
        lock (_gate)
        {
            if (!_active.Remove(id)) return;
            snapshot = _active.Values.OrderByDescending(n => n.ReceivedAt).ToList();
        }
        NotificationsUpdated?.Invoke(snapshot);
    }

    public int RemoveNotificationsFor(Func<DockNotification, bool> predicate)
    {
        if (_disposed) return 0;
        List<uint> removeIds;
        List<DockNotification> snapshot;
        lock (_gate)
        {
            removeIds = _active.Values.Where(predicate).Select(n => n.Id).ToList();
            if (removeIds.Count == 0) return 0;
            foreach (uint id in removeIds) _active.Remove(id);
            snapshot = _active.Values.OrderByDescending(n => n.ReceivedAt).ToList();
        }
        foreach (uint id in removeIds)
        {
            try { _listener?.RemoveNotification(id); } catch { }
        }
        NotificationsUpdated?.Invoke(snapshot);
        return removeIds.Count;
    }

    public void ClearAll()
    {
        RemoveNotificationsFor(_ => true);
    }

    private static readonly string[][] AppAliasGroups =
    {
        new[] { "微信", "wechat", "weixin", "tencent.wechat", "tencent.weixin" },
        new[] { "qq", "qqnt", "tencent.qq", "tim" },
        new[] { "chatgpt", "codex", "openai.codex", "openai.chatgpt" },
        new[] { "antigravity", "com.google.antigravity" },
        new[] { "microsoft edge", "msedge", "edge" }
    };

    public static bool MatchesItem(DockNotification notification, DockItem item)
    {
        if (item.Pin.Kind == ItemKind.RecycleBin) return false;
        string aumid = (notification.AppUserModelId ?? "").Trim();
        string itemAumid = ResolveItemAumid(item.Pin);
        if (!string.IsNullOrWhiteSpace(aumid) && !string.IsNullOrWhiteSpace(itemAumid))
        {
            if (string.Equals(aumid, itemAumid, StringComparison.OrdinalIgnoreCase)) return true;
            int bang = aumid.IndexOf('!');
            if (bang > 0 && itemAumid.StartsWith(aumid[..(bang + 1)], StringComparison.OrdinalIgnoreCase)) return true;
            int itemBang = itemAumid.IndexOf('!');
            if (itemBang > 0 && aumid.StartsWith(itemAumid[..(itemBang + 1)], StringComparison.OrdinalIgnoreCase)) return true;
            string nFamily = ExtractPackageFamilyPrefix(aumid);
            string iFamily = ExtractPackageFamilyPrefix(itemAumid);
            if (!string.IsNullOrEmpty(nFamily) && string.Equals(nFamily, iFamily, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        string aumidStem = ExtractExeStem(aumid);
        string exeStem = ExtractExeStem(item.Pin.ExecutablePath);
        string targetStem = ExtractExeStem(item.Pin.Target);
        if (!string.IsNullOrEmpty(aumidStem))
        {
            if (string.Equals(aumidStem, exeStem, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(aumidStem, targetStem, StringComparison.OrdinalIgnoreCase))
                return true;
            foreach (var win in item.Windows)
                if (string.Equals(aumidStem, ExtractExeStem(win.ExecutablePath), StringComparison.OrdinalIgnoreCase))
                    return true;
        }
        string appName = (notification.AppDisplayName ?? "").Trim();
        string itemName = (item.Name ?? "").Trim();
        if (!string.IsNullOrEmpty(appName) && !string.IsNullOrEmpty(itemName))
        {
            if (string.Equals(appName, itemName, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        // Match well-known desktop apps whose exe/AUMID/display name differ (e.g. Weixin.exe <-> 微信/WeChat, OpenAI.Codex <-> ChatGPT, QQ, Antigravity).
        int notifGroup = FindAliasGroup(aumid, aumidStem, appName);
        if (notifGroup >= 0)
        {
            int itemGroup = FindAliasGroup(itemAumid, exeStem, targetStem, itemName);
            if (itemGroup == notifGroup) return true;
            foreach (var win in item.Windows)
                if (FindAliasGroup(ExtractExeStem(win.ExecutablePath)) == notifGroup)
                    return true;
        }
        return false;
    }

    private static string ResolveItemAumid(PinnedItem pin)
    {
        if (!string.IsNullOrWhiteSpace(pin.AppUserModelId)) return pin.AppUserModelId.Trim();
        string target = (pin.Target ?? "").Trim();
        const string prefix = "shell:AppsFolder\\";
        if (target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return target[prefix.Length..].Trim();
        return "";
    }

    private static string ExtractPackageFamilyPrefix(string aumid)
    {
        int bang = aumid.IndexOf('!');
        string left = bang > 0 ? aumid[..bang] : aumid;
        int underscore = left.IndexOf('_');
        return underscore > 0 ? left[..underscore] : "";
    }

    private static int FindAliasGroup(params string[] tokens)
    {
        for (int g = 0; g < AppAliasGroups.Length; g++)
        {
            var aliases = AppAliasGroups[g];
            for (int t = 0; t < tokens.Length; t++)
            {
                string raw = tokens[t];
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string norm = raw.Trim().ToLowerInvariant();
                for (int a = 0; a < aliases.Length; a++)
                {
                    string alias = aliases[a];
                    if (norm == alias || (alias.Length >= 4 && norm.Contains(alias, StringComparison.Ordinal)))
                        return g;
                }
            }
        }
        return -1;
    }

    private static string ExtractExeStem(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        string v = value.Trim();
        int bang = v.IndexOf('!');
        if (bang > 0) v = v[..bang];
        int slash = Math.Max(v.LastIndexOf('\\'), v.LastIndexOf('/'));
        if (slash >= 0 && slash + 1 < v.Length) v = v[(slash + 1)..];
        if (v.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) v = v[..^4];
        return v;
    }

    public static async Task<(bool Ok, string Message)> RegisterSparsePackageAsync()
    {
        try
        {
            string baseDir = AppContext.BaseDirectory;
            string manifestPath = Path.Combine(baseDir, "Package", "AppxManifest.xml");
            if (!File.Exists(manifestPath))
                return (false, LocalizedText.Get("未找到稀疏包清单 Package\\AppxManifest.xml。"));
            string exePath = Path.Combine(baseDir, "DockForWindows.exe");
            if (!File.Exists(exePath))
                return (false, LocalizedText.Get("当前目录缺少 DockForWindows.exe，请先使用 tools\\Register-NotificationIdentity.ps1 生成并注册带包身份的可执行文件。"));
            var manager = new PackageManager();
            var options = new RegisterPackageOptions
            {
                ExternalLocationUri = new Uri(baseDir),
                AllowUnsigned = true
            };
            var result = await manager.RegisterPackageByUriAsync(new Uri(manifestPath), options).AsTask();
            if (result.IsRegistered)
                return (true, LocalizedText.Get("通知包身份注册成功，重新启动 DockForWindows.exe 后生效。"));
            return (false, string.IsNullOrWhiteSpace(result.ErrorText) ? LocalizedText.Get("注册未完成，请确认已开启 Windows 开发者模式。") : result.ErrorText);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public static void OpenNotificationPrivacySettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:privacy-notifications") { UseShellExecute = true }); } catch { }
    }

    public static void OpenDeveloperSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:developers") { UseShellExecute = true }); } catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _pollCts?.Cancel(); } catch { }
        try { _pollCts?.Dispose(); } catch { }
        _pollCts = null;
        if (_listener is not null && _initialized)
        {
            try { _listener.NotificationChanged -= OnListenerChanged; } catch { }
        }
        _listener = null;
        lock (_gate) { _active.Clear(); _seenIds.Clear(); _recentShellSignatures.Clear(); }
        _logoCache.Clear();
    }
}
