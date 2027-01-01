using System;
using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace DockForWindows.Services;

internal static class MemoryTrimService
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSizeEx(nint process, nint minimumWorkingSetSize, nint maximumWorkingSetSize, uint flags);
    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool EmptyWorkingSet(nint process);

    private static DispatcherTimer? _timer;
    private static DispatcherTimer? _wsTimer;
    private static Func<bool>? _canTrim;
    private static int _trimRunning;
    private static long _lastTrimManagedBytes;

    internal static long ManagedHeapBytes => GC.GetTotalMemory(false);
    internal static bool HasHeapGrowthSinceTrim(long thresholdBytes = 10L * 1024 * 1024)
        => _lastTrimManagedBytes == 0 || GC.GetTotalMemory(false) - _lastTrimManagedBytes >= thresholdBytes;

    internal static void CancelPending()
    {
        _timer?.Stop();
        _wsTimer?.Stop();
        _canTrim = null;
    }

    internal static void ScheduleTrim(Dispatcher dispatcher, int delayMs = 2200, Func<bool>? canTrim = null)
    {
        if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
        dispatcher.BeginInvoke(() =>
        {
            if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
            _canTrim = canTrim;
            if (_timer is null)
            {
                _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
                _timer.Tick += (_, _) =>
                {
                    _timer.Stop();
                    if (_canTrim is null || _canTrim()) TrimBackground(compact: true);
                };
            }
            _timer.Stop();
            _timer.Interval = TimeSpan.FromMilliseconds(Math.Max(200, delayMs));
            _timer.Start();
        }, DispatcherPriority.Background);
    }

    internal static void ScheduleWorkingSetTrim(Dispatcher dispatcher, int delayMs = 600)
    {
        if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
        dispatcher.BeginInvoke(() =>
        {
            if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
            if (_wsTimer is null)
            {
                _wsTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
                _wsTimer.Tick += (_, _) => { _wsTimer.Stop(); TrimBackground(compact: false); };
            }
            _wsTimer.Stop();
            _wsTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(100, delayMs));
            _wsTimer.Start();
        }, DispatcherPriority.Background);
    }

    internal static void TrimBackground(bool compact = true)
    {
        if (Interlocked.CompareExchange(ref _trimRunning, 1, 0) != 0) return;
        Task.Run(() =>
        {
            try { TrimCore(compact); }
            finally { Interlocked.Exchange(ref _trimRunning, 0); }
        });
    }

    internal static void TrimNow(bool compact = true)
    {
        if (Interlocked.CompareExchange(ref _trimRunning, 1, 0) != 0) return;
        try { TrimCore(compact); }
        finally { Interlocked.Exchange(ref _trimRunning, 0); }
    }

    private static void TrimCore(bool compact)
    {
        try
        {
            if (compact)
            {
                WindowSnapshotCache.TrimIdle();
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                // Forced non-blocking Gen-2 compaction reclaims dead LOH bitmaps/buffers without pausing UI animations.
                GC.Collect(2, GCCollectionMode.Forced, blocking: false, compacting: true);
                GC.WaitForPendingFinalizers();
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(2, GCCollectionMode.Forced, blocking: false, compacting: true);
            }
            WindowFrameCapture.TrimSharedDriverMemory();
            _lastTrimManagedBytes = GC.GetTotalMemory(false);
            using var process = Process.GetCurrentProcess();
            SetProcessWorkingSetSizeEx(process.Handle, new nint(-1), new nint(-1), 0);
            if (compact) EmptyWorkingSet(process.Handle);
        }
        catch (Exception) { }
    }
}
