using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DockForWindows.Models;

namespace DockForWindows.Services;

public sealed class IconService : IDisposable
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellFileInfo
    {
        public nint Icon;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern nint SHGetFileInfo(string path, uint attributes, out ShellFileInfo info, uint size, uint flags);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHGetStockIconInfo(uint identifier, uint flags, ref StockIconInfo info);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint bitmap);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, nint context, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory factory);
    [StructLayout(LayoutKind.Sequential)] private struct ImageSize { public int Width; public int Height; }
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(ImageSize size, uint flags, out nint bitmap);
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StockIconInfo
    {
        public uint Size;
        public nint Icon;
        public int SystemIndex;
        public int IconIndex;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Path;
    }
    private readonly BlockingCollection<Action> _jobs = new();
    private readonly BlockingCollection<Action> _iconJobs = new();
    private readonly ConcurrentDictionary<string, WeakReference<ImageSource>> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<ImageSource> _hotPins = new();
    private readonly Thread _worker;
    private readonly Thread[] _iconWorkers = new Thread[2];
    private bool _disposed;
    public IconService()
    {
        _worker = new Thread(() => { foreach (var job in _jobs.GetConsumingEnumerable()) job(); }) { IsBackground = true, Name = "Dock shell worker (STA)" };
        _worker.SetApartmentState(ApartmentState.STA);
        _worker.Start();
        for (int i = 0; i < _iconWorkers.Length; i++)
        {
            int idx = i + 1;
            var thread = new Thread(() => { foreach (var job in _iconJobs.GetConsumingEnumerable()) job(); }) { IsBackground = true, Name = "Dock shell icons (STA " + idx + ")" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            _iconWorkers[i] = thread;
        }
    }
    public async Task<ImageSource> GetAsync(PinnedItem pin, bool force = false, CancellationToken cancellation = default, int requestSize = 256)
    {
        cancellation.ThrowIfCancellationRequested();
        int clampedSize = Math.Clamp(requestSize, 64, 256);
        string baseKey = pin.Kind == ItemKind.RecycleBin ? "recycle-bin" : pin.Target + "|" + pin.ExecutablePath + "|" + pin.ManagedShortcut;
        string key = clampedSize == 256 ? baseKey : baseKey + "@" + clampedSize;
        if (force) { _cache.TryRemove(key, out _); if (clampedSize != 256) _cache.TryRemove(baseKey, out _); }
        if (_cache.TryGetValue(baseKey, out var weakHi) && weakHi.TryGetTarget(out var cachedHi)) return cachedHi;
        if (clampedSize != 256 && _cache.TryGetValue(key, out var weak) && weak.TryGetTarget(out var cached)) return cached;
        for (int attempt = 0; attempt < 3 && !_disposed; attempt++)
        {
            var icon = await RunIconAsync(() => { cancellation.ThrowIfCancellationRequested(); return Load(pin, clampedSize); });
            cancellation.ThrowIfCancellationRequested();
            if (icon is not null)
            {
                _cache[key] = new WeakReference<ImageSource>(icon);
                _hotPins.Enqueue(icon);
                while (_hotPins.Count > 40) _hotPins.TryDequeue(out _);
                if (_cache.Count > 96) PruneDeadCacheEntries();
                return icon;
            }
            if (attempt < 2) await Task.Delay(150 * (attempt + 1), cancellation);
        }
        return Fallback();
    }
    private Task<T> RunIconAsync<T>(Func<T> action)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_disposed) { completion.SetException(new ObjectDisposedException(nameof(IconService))); return completion.Task; }
        try { _iconJobs.Add(() => { try { completion.SetResult(action()); } catch (Exception ex) { completion.SetException(ex); } }); }
        catch (InvalidOperationException) { completion.TrySetException(new ObjectDisposedException(nameof(IconService))); }
        return completion.Task;
    }
    private void PruneDeadCacheEntries()
    {
        foreach (var pair in _cache)
            if (!pair.Value.TryGetTarget(out _)) _cache.TryRemove(pair.Key, out _);
    }
    public Task<ImageSource?> GetThumbnailAsync(string path, CancellationToken cancellation = default) => RunShellAsync(() =>
    {
        cancellation.ThrowIfCancellationRequested();
        try { return LoadCandidate(new PinnedItem { Target = Path.GetFullPath(path), Kind = ItemKind.Document }, thumbnail: true); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (ArgumentException) { return null; }
    });
    public Task<T> RunShellAsync<T>(Func<T> action)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_disposed) { completion.SetException(new ObjectDisposedException(nameof(IconService))); return completion.Task; }
        try { _jobs.Add(() => { try { completion.SetResult(action()); } catch (Exception ex) { completion.SetException(ex); } }); }
        catch (InvalidOperationException) { completion.TrySetException(new ObjectDisposedException(nameof(IconService))); }
        return completion.Task;
    }
    public static bool IsFallback(ImageSource? image) => image is DrawingImage;
    private static ImageSource? Load(PinnedItem pin, int requestSize = 256)
    {
        if (pin.Kind == ItemKind.RecycleBin) return LoadCandidate(pin, requestSize: requestSize);
        var targets = new List<string> { pin.Target, pin.ExecutablePath, pin.ManagedShortcut };
        if (!string.IsNullOrEmpty(pin.AppUserModelId)) targets.Add("::{4234d49b-0245-4df3-b780-3893943456e1}\\" + pin.AppUserModelId);
        if (!string.IsNullOrWhiteSpace(pin.IconLocation)) { int comma = pin.IconLocation.LastIndexOf(','); targets.Add(comma > 0 ? pin.IconLocation[..comma].Trim('"') : pin.IconLocation); }
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string target in targets)
        {
            if (string.IsNullOrWhiteSpace(target) || !visited.Add(target)) continue;
            if (!target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) && !target.StartsWith("::{", StringComparison.Ordinal) && !File.Exists(target) && !Directory.Exists(target)) continue;
            try { var candidate = pin.Copy(); candidate.Target = target; var image = LoadCandidate(candidate, requestSize: requestSize); if (image is not null) return image; }
            catch { }
        }
        return null;
    }
    private static ImageSource? LoadCandidate(PinnedItem pin, bool thumbnail = false, int requestSize = 256)
    {
        IShellItemImageFactory? factory = null;
        nint bitmap = 0;
        try
        {
            string parseTarget = pin.Kind == ItemKind.RecycleBin ? "::{645FF040-5081-101B-9F08-00AA002F954E}" : pin.Target;
            var iid = typeof(IShellItemImageFactory).GUID;
            SHCreateItemFromParsingName(parseTarget, 0, ref iid, out factory);
            // Extract crisp native icons/thumbnails sized appropriately for Dock (256) or Launchpad (128).
            if (factory.GetImage(new ImageSize { Width = requestSize, Height = requestSize }, thumbnail ? 0x9u : 0x5u, out bitmap) == 0 && bitmap != 0)
            {
                var large = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                large.Freeze(); return large;
            }
        }
        catch (COMException) { }
        finally
        {
            if (bitmap != 0) DeleteObject(bitmap);
            if (factory is not null) Marshal.FinalReleaseComObject(factory);
        }
        if (thumbnail) return null;
        nint handle;
        if (pin.Kind == ItemKind.RecycleBin)
        {
            var stock = new StockIconInfo { Size = (uint)Marshal.SizeOf<StockIconInfo>(), Path = "" };
            SHGetStockIconInfo(31, 0x100, ref stock);
            handle = stock.Icon;
        }
        else
        {
            SHGetFileInfo(pin.Target, 0, out var info, (uint)Marshal.SizeOf<ShellFileInfo>(), 0x100);
            handle = info.Icon;
        }
        if (handle == 0) return null;
        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally { DestroyIcon(handle); }
    }
    private static ImageSource Fallback()
    {
        var group = new DrawingGroup();
        using (var drawing = group.Open())
        {
            drawing.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(95, 130, 190)), null, new Rect(2, 2, 44, 44), 11, 11);
            drawing.DrawRoundedRectangle(Brushes.White, null, new Rect(13, 13, 22, 22), 4, 4);
        }
        var image = new DrawingImage(group); image.Freeze(); return image;
    }
    public void Dispose() { _disposed = true; _jobs.CompleteAdding(); _iconJobs.CompleteAdding(); }
}
