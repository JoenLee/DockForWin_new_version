using System;
using System.IO;

namespace DockForWindows.Services;

internal static class AppPaths
{
    internal static string ContentRoot { get; } = ResolveContentRoot();

    private static string ResolveContentRoot()
    {
        // In single-file self-extracting builds (PublishSingleFile + IncludeNativeLibrariesForSelfExtract),
        // AppContext.BaseDirectory points to %TEMP%\.net\DockForWindows\<hash>\ while Assets/ and Package/
        // sit alongside DockForWindows.exe (Environment.ProcessPath). In dotnet/test runs, AppContext.BaseDirectory
        // holds Assets/. Probe both and prefer the directory that actually contains Assets/.
        string? procDir = null;
        try
        {
            string? proc = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(proc) &&
                !Path.GetFileNameWithoutExtension(proc).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                procDir = Path.GetDirectoryName(proc);
        }
        catch { }

        if (!string.IsNullOrEmpty(procDir) && Directory.Exists(Path.Combine(procDir, "Assets")))
            return procDir;
        if (Directory.Exists(Path.Combine(AppContext.BaseDirectory, "Assets")))
            return AppContext.BaseDirectory;
        return !string.IsNullOrEmpty(procDir) ? procDir : AppContext.BaseDirectory;
    }

    internal static string? FindContentFile(params string[] segments)
    {
        string first = Combine(ContentRoot, segments);
        if (File.Exists(first)) return first;
        if (!string.Equals(ContentRoot, AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase))
        {
            string second = Combine(AppContext.BaseDirectory, segments);
            if (File.Exists(second)) return second;
        }
        return null;
    }

    internal static string? FindContentDirectory(params string[] segments)
    {
        string first = Combine(ContentRoot, segments);
        if (Directory.Exists(first)) return first;
        if (!string.Equals(ContentRoot, AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase))
        {
            string second = Combine(AppContext.BaseDirectory, segments);
            if (Directory.Exists(second)) return second;
        }
        return null;
    }

    private static string Combine(string root, string[] segments)
    {
        string path = root;
        for (int i = 0; i < segments.Length; i++)
            path = Path.Combine(path, segments[i]);
        return path;
    }
}
