using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;

namespace DockForWindows.Services;

internal enum ElevatedAttributeResult
{
    Applied,
    Cancelled,
    Failed
}

internal static class DesktopDrawerAttributes
{
    internal sealed record AttributeChange(string Path, int Attributes);
    private sealed class DrawerStateSnapshot
    {
        public bool Initialized { get; set; }
        public List<string> Paths { get; set; } = new();
        public Dictionary<string, FileAttributes> OriginalAttributes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public double Width { get; set; } = 480;
        public double Height { get; set; } = 430;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(uint eventId, uint flags, string path, nint reserved);

    internal static string UserDesktop => NormalizeDirectory(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
    internal static string PublicDesktop => NormalizeDirectory(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));

    internal static bool IsDesktopEntry(string? path) => IsDesktopEntry(path, UserDesktop, PublicDesktop);

    internal static bool IsDesktopEntry(string? path, string userDesktop, string publicDesktop)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string full;
        try { full = Path.GetFullPath(path); }
        catch (Exception) { return false; }
        string name = Path.GetFileName(full);
        if (string.IsNullOrEmpty(name) || name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) return false;
        string parent = NormalizeDirectory(Path.GetDirectoryName(full));
        if (string.IsNullOrEmpty(parent)) return false;
        string user = NormalizeDirectory(userDesktop);
        string pub = NormalizeDirectory(publicDesktop);
        return (!string.IsNullOrEmpty(user) && parent.Equals(user, StringComparison.OrdinalIgnoreCase)) ||
               (!string.IsNullOrEmpty(pub) && parent.Equals(pub, StringComparison.OrdinalIgnoreCase));
    }

    internal static string BuildElevatedArguments(string processPath, string entryAssembly, string manifestPath)
    {
        static string Quote(string value) => "\"" + value.Replace("\"", "") + "\"";
        string prefix = Path.GetFileNameWithoutExtension(processPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            ? Quote(entryAssembly) + " "
            : "";
        return prefix + "--apply-drawer-attributes " + Quote(manifestPath);
    }

    internal static int ApplyFromManifest(string manifestPath) => ApplyFromManifest(manifestPath, UserDesktop, PublicDesktop);

    internal static int ApplyFromManifest(string manifestPath, string userDesktop, string publicDesktop)
    {
        if (string.IsNullOrWhiteSpace(manifestPath) || !File.Exists(manifestPath)) return 1;
        List<AttributeChange>? changes;
        try { changes = JsonSerializer.Deserialize<List<AttributeChange>>(File.ReadAllText(manifestPath)); }
        catch (Exception) { return 1; }
        if (changes is null || changes.Count == 0) return 0;
        int failed = 0;
        foreach (var item in changes)
        {
            if (!IsDesktopEntry(item.Path, userDesktop, publicDesktop)) { failed++; continue; }
            string full = Path.GetFullPath(item.Path);
            if (!File.Exists(full) && !Directory.Exists(full)) { failed++; continue; }
            try { File.SetAttributes(full, (FileAttributes)item.Attributes); }
            catch (Exception) { failed++; }
        }
        return failed == 0 ? 0 : 1;
    }

    internal static async Task<ElevatedAttributeResult> TryApplyElevatedAsync(IReadOnlyList<AttributeChange> changes)
    {
        if (changes.Count == 0) return ElevatedAttributeResult.Applied;
        string? processPath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(processPath)) return ElevatedAttributeResult.Failed;
        string entryAssembly = Path.Combine(AppContext.BaseDirectory, typeof(DesktopDrawerAttributes).Assembly.GetName().Name + ".dll");
        string manifestPath = Path.Combine(Path.GetTempPath(), "dock-drawer-attrs-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(changes));
            var start = new ProcessStartInfo
            {
                FileName = processPath,
                Arguments = BuildElevatedArguments(processPath, entryAssembly, manifestPath),
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using var process = Process.Start(start);
            if (process is null) return ElevatedAttributeResult.Failed;
            await process.WaitForExitAsync();
            return process.ExitCode == 0 ? ElevatedAttributeResult.Applied : ElevatedAttributeResult.Failed;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return ElevatedAttributeResult.Cancelled;
        }
        catch (Exception)
        {
            return ElevatedAttributeResult.Failed;
        }
        finally
        {
            try { if (File.Exists(manifestPath)) File.Delete(manifestPath); }
            catch (Exception) { }
        }
    }

    internal static ElevatedAttributeResult TryApplyElevated(IReadOnlyList<AttributeChange> changes)
    {
        if (changes.Count == 0) return ElevatedAttributeResult.Applied;
        string? processPath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(processPath)) return ElevatedAttributeResult.Failed;
        string entryAssembly = Path.Combine(AppContext.BaseDirectory, typeof(DesktopDrawerAttributes).Assembly.GetName().Name + ".dll");
        string manifestPath = Path.Combine(Path.GetTempPath(), "dock-drawer-attrs-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(changes));
            var start = new ProcessStartInfo
            {
                FileName = processPath,
                Arguments = BuildElevatedArguments(processPath, entryAssembly, manifestPath),
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using var process = Process.Start(start);
            if (process is null) return ElevatedAttributeResult.Failed;
            process.WaitForExit();
            return process.ExitCode == 0 ? ElevatedAttributeResult.Applied : ElevatedAttributeResult.Failed;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return ElevatedAttributeResult.Cancelled;
        }
        catch (Exception)
        {
            return ElevatedAttributeResult.Failed;
        }
        finally
        {
            try { if (File.Exists(manifestPath)) File.Delete(manifestPath); }
            catch (Exception) { }
        }
    }

    internal static int CollectDesktopToDrawer(string dataDirectory, bool allowElevation = true)
    {
        if (string.IsNullOrWhiteSpace(dataDirectory)) return 0;
        Directory.CreateDirectory(dataDirectory);
        string statePath = Path.Combine(dataDirectory, "desktop-drawer.json");
        return CollectDesktopToDrawer(statePath, UserDesktop, PublicDesktop, allowElevation, notifyShell: true);
    }

    internal static int CollectDesktopToDrawer(string statePath, string userDesktop, string publicDesktop, bool allowElevation = true, bool notifyShell = false)
    {
        if (string.IsNullOrWhiteSpace(statePath)) return 0;
        DrawerStateSnapshot state;
        try { state = File.Exists(statePath) ? JsonSerializer.Deserialize<DrawerStateSnapshot>(File.ReadAllText(statePath)) ?? new() : new(); }
        catch (Exception) { state = new(); }

        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string existing in state.Paths)
            if (File.Exists(existing) || Directory.Exists(existing)) paths.Add(existing);

        var originalAttrs = new Dictionary<string, FileAttributes>(StringComparer.OrdinalIgnoreCase);
        if (state.OriginalAttributes is not null)
            foreach (var pair in state.OriginalAttributes) originalAttrs[pair.Key] = pair.Value;

        var candidates = new List<(string Path, FileAttributes Original)>();
        var dirs = new[] { NormalizeDirectory(userDesktop), NormalizeDirectory(publicDesktop) }
            .Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d))
            .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (string dir in dirs)
        {
            IEnumerable<string> entries;
            try { entries = Directory.EnumerateFileSystemEntries(dir); }
            catch (Exception) { continue; }
            foreach (string entry in entries)
            {
                if (!IsDesktopEntry(entry, userDesktop, publicDesktop)) continue;
                try
                {
                    var attrs = File.GetAttributes(entry);
                    if ((attrs & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                    if (paths.Add(entry))
                    {
                        originalAttrs[entry] = attrs;
                        candidates.Add((entry, attrs));
                    }
                    else
                    {
                        if (!originalAttrs.ContainsKey(entry)) originalAttrs[entry] = attrs;
                        candidates.Add((entry, originalAttrs[entry]));
                    }
                }
                catch (Exception) { }
            }
        }

        if (candidates.Count == 0 && state.Initialized) return 0;

        void SaveSnapshot()
        {
            string? parent = Path.GetDirectoryName(statePath);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            string temporary = statePath + ".tmp";
            var updated = new DrawerStateSnapshot
            {
                Initialized = true,
                Paths = paths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList(),
                OriginalAttributes = originalAttrs,
                Width = state.Width,
                Height = state.Height
            };
            File.WriteAllText(temporary, JsonSerializer.Serialize(updated));
            File.Move(temporary, statePath, true);
        }

        // Persist exact original attributes before hiding any desktop item so crash recovery stays lossless.
        try { SaveSnapshot(); } catch (Exception) { }

        var touchedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pendingElevated = new List<(string Path, FileAttributes Target)>();
        int collected = 0;
        foreach (var item in candidates)
        {
            try
            {
                var current = File.GetAttributes(item.Path);
                var hidden = current | FileAttributes.Hidden | FileAttributes.System;
                try
                {
                    if (current != hidden) File.SetAttributes(item.Path, hidden);
                    if (notifyShell) SHChangeNotify(0x2000, 0x0005, item.Path, 0);
                    if (Path.GetDirectoryName(item.Path) is { Length: > 0 } dir) touchedDirs.Add(dir);
                    collected++;
                }
                catch (UnauthorizedAccessException)
                {
                    pendingElevated.Add((item.Path, hidden));
                }
            }
            catch (Exception)
            {
                paths.Remove(item.Path);
                originalAttrs.Remove(item.Path);
            }
        }

        if (pendingElevated.Count > 0)
        {
            // Refresh User Desktop immediately before requesting elevation for Public Desktop items.
            if (notifyShell)
            {
                foreach (string dir in touchedDirs)
                    try { SHChangeNotify(0x1000, 0x0005, dir, 0); } catch (Exception) { }
            }
            if (allowElevation)
            {
                var changes = pendingElevated.Select(item => new AttributeChange(item.Path, (int)item.Target)).ToList();
                TryApplyElevated(changes);
            }
            foreach (var item in pendingElevated)
            {
                bool hiddenNow = false;
                try { hiddenNow = (File.GetAttributes(item.Path) & (FileAttributes.Hidden | FileAttributes.System)) == (FileAttributes.Hidden | FileAttributes.System); }
                catch (Exception) { }
                if (hiddenNow)
                {
                    if (notifyShell) SHChangeNotify(0x2000, 0x0005, item.Path, 0);
                    if (Path.GetDirectoryName(item.Path) is { Length: > 0 } dir) touchedDirs.Add(dir);
                    collected++;
                }
                else
                {
                    paths.Remove(item.Path);
                    originalAttrs.Remove(item.Path);
                }
            }
        }

        try { SaveSnapshot(); } catch (Exception) { }

        if (notifyShell)
        {
            foreach (string dir in touchedDirs)
                try { SHChangeNotify(0x1000, 0x0005, dir, 0); } catch (Exception) { }
        }
        return collected;
    }

    internal static int RestoreAllToDesktop(string dataDirectory, bool allowElevation = true)
    {
        if (string.IsNullOrWhiteSpace(dataDirectory)) return 0;
        string statePath = Path.Combine(dataDirectory, "desktop-drawer.json");
        return RestoreAllToDesktop(statePath, UserDesktop, PublicDesktop, allowElevation, notifyShell: true);
    }

    internal static int RestoreAllToDesktop(string statePath, string userDesktop, string publicDesktop, bool allowElevation, bool notifyShell = false)
    {
        if (string.IsNullOrWhiteSpace(statePath) || !File.Exists(statePath)) return 0;
        DrawerStateSnapshot? state;
        try { state = JsonSerializer.Deserialize<DrawerStateSnapshot>(File.ReadAllText(statePath)); }
        catch (Exception) { return 0; }
        if (state is null || state.Paths.Count == 0) return 0;

        var originalAttrs = new Dictionary<string, FileAttributes>(StringComparer.OrdinalIgnoreCase);
        if (state.OriginalAttributes is not null)
            foreach (var pair in state.OriginalAttributes) originalAttrs[pair.Key] = pair.Value;

        var remaining = new HashSet<string>(state.Paths, StringComparer.OrdinalIgnoreCase);
        var touchedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pendingElevated = new List<(string Path, FileAttributes Target)>();
        int restored = 0;

        foreach (string path in state.Paths)
        {
            if (!IsDesktopEntry(path, userDesktop, publicDesktop))
            {
                remaining.Remove(path);
                originalAttrs.Remove(path);
                continue;
            }
            if (!File.Exists(path) && !Directory.Exists(path))
            {
                remaining.Remove(path);
                originalAttrs.Remove(path);
                continue;
            }
            try
            {
                var current = File.GetAttributes(path);
                var target = originalAttrs.TryGetValue(path, out var orig)
                    ? orig & ~(FileAttributes.Hidden | FileAttributes.System)
                    : current & ~(FileAttributes.Hidden | FileAttributes.System);
                try
                {
                    File.SetAttributes(path, target);
                    if (notifyShell) SHChangeNotify(0x2000, 0x0005, path, 0);
                    if (Path.GetDirectoryName(path) is { Length: > 0 } dir) touchedDirs.Add(dir);
                    remaining.Remove(path);
                    originalAttrs.Remove(path);
                    restored++;
                }
                catch (UnauthorizedAccessException)
                {
                    pendingElevated.Add((path, target));
                }
            }
            catch (Exception) { }
        }

        if (pendingElevated.Count > 0 && allowElevation)
        {
            var changes = pendingElevated.Select(item => new AttributeChange(item.Path, (int)item.Target)).ToList();
            TryApplyElevated(changes);
            foreach (var item in pendingElevated)
            {
                bool visibleNow = false;
                try { visibleNow = (File.GetAttributes(item.Path) & (FileAttributes.Hidden | FileAttributes.System)) == 0; }
                catch (Exception) { }
                if (visibleNow)
                {
                    if (notifyShell) SHChangeNotify(0x2000, 0x0005, item.Path, 0);
                    if (Path.GetDirectoryName(item.Path) is { Length: > 0 } dir) touchedDirs.Add(dir);
                    remaining.Remove(item.Path);
                    originalAttrs.Remove(item.Path);
                    restored++;
                }
            }
        }

        try
        {
            string temporary = statePath + ".tmp";
            var updated = new DrawerStateSnapshot
            {
                Initialized = true,
                Paths = remaining.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList(),
                OriginalAttributes = originalAttrs,
                Width = state.Width,
                Height = state.Height
            };
            File.WriteAllText(temporary, JsonSerializer.Serialize(updated));
            File.Move(temporary, statePath, true);
        }
        catch (Exception) { }

        if (notifyShell)
        {
            foreach (string dir in touchedDirs)
                try { SHChangeNotify(0x1000, 0x0005, dir, 0); } catch (Exception) { }
        }
        return restored;
    }

    private static string NormalizeDirectory(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) return "";
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)); }
        catch (Exception) { return ""; }
    }
}
