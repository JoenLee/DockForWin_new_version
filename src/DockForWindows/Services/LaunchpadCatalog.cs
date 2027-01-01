using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using DockForWindows.Models;

namespace DockForWindows.Services;

internal sealed record LaunchpadApp(PinnedItem Pin, string Category);

internal static class LaunchpadCatalog
{
    internal static readonly (string Key, string Chinese, string English, string[] Terms)[] Categories =
    {
        ("microsoft", "微软应用", "Microsoft apps", Array.Empty<string>()),
        ("systemapps", "系统应用", "System apps", Array.Empty<string>()),
        ("office", "办公效率", "Productivity", new[] { "word", "excel", "onenote", "powerpoint", "office", "access", "notion", "wps", "outlook", "pdf", "onenote", "出版", "笔记" }),
        ("developer", "开发工具", "Development", new[] { "visual studio", "vscode", "dev-c++", "keil", "stm32", "codeblocks", "code::blocks", "powershell", "terminal", "python", "intellij", "pycharm", "opencode", "docker", "github", "git bash", "终端", "开发" }),
        ("web", "浏览与网络", "Web & network", new[] { "chrome", "msedge", "microsoft edge", "firefox", "brave", "opera", "browser", "easyconnect", "vpn", "浏览器" }),
        ("social", "社交通讯", "Communication", new[] { "wechat", "weixin", "微信", "tencent.qq", "qq", "teams", "telegram", "slack", "discord", "zoom", "钉钉", "飞书" }),
        ("media", "影音娱乐", "Media", new[] { "music", "spotify", "vlc", "video", "bilibili", "photoshop", "coreldraw", "blackmagic", "steam", "itunes", "audio", "player", "音乐", "哔哩", "视频", "游戏" }),
        ("system", "系统工具", "Utilities", new[] { "system32", "windows.", "microsoft.windows", "calculator", "settings", "task manager", "winrar", "7-zip", "控制面板", "设置", "计算器", "管理器", "工具" })
    };

    // Called on the application's shell STA. FolderItem.Path is the parsing identifier,
    // which can be a filesystem path, a shell namespace item or a desktop/packaged AUMID.
    internal static List<LaunchpadApp> Read(CancellationToken cancellation)
    {
        object? shell = null, folder = null, items = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true)!);
            folder = ((dynamic)shell!).NameSpace("shell:AppsFolder");
            if (folder is null) throw new InvalidOperationException("shell:AppsFolder");
            items = ((dynamic)folder).Items();
            int count = (int)((dynamic)items).Count;
            var apps = new Dictionary<string, LaunchpadApp>(StringComparer.OrdinalIgnoreCase);
            var seenByName = new Dictionary<string, (string Target, int Priority)>(StringComparer.OrdinalIgnoreCase);
            var deadStartMenuNames = FindDeadStartMenuShortcutNames(cancellation);
            for (int i = 0; i < count; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                object? item = null;
                try
                {
                    item = ((dynamic)items).Item(i);
                    if (item is null) continue;
                    string name = ((string?)((dynamic)item).Name ?? "").Trim();
                    string path = (string?)((dynamic)item).Path ?? "";
                    if (name.Length == 0 || path.Length == 0) continue;
                    if (!IsVisibleApp(name, path)) continue;
                    bool file = Path.IsPathFullyQualified(path);
                    if (file && !File.Exists(path)) continue;
                    int priority = path.Contains('!') ? 3 : file ? 2 : 1;
                    // Skip broken Start Menu ghost shortcuts whose target .exe has been uninstalled.
                    if (priority == 1 && !path.StartsWith("::{", StringComparison.Ordinal) && deadStartMenuNames.Contains(name))
                        continue;
                    string target = file ? path : path.StartsWith("::{", StringComparison.Ordinal) ? "shell:" + path : "shell:AppsFolder\\" + path;
                    if (seenByName.TryGetValue(name, out var existing))
                    {
                        if (priority <= existing.Priority) continue;
                        apps.Remove(existing.Target);
                    }
                    seenByName[name] = (target, priority);
                    var pin = new PinnedItem { Id = target, Name = name, Target = target, AppUserModelId = file || path.StartsWith("::{") ? "" : path };
                    apps[target] = new LaunchpadApp(pin, Classify(name, path));
                }
                catch (COMException) { /* A package can disappear during enumeration. */ }
                finally { Release(item); }
            }
            return apps.Values.OrderBy(a => a.Pin.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        finally { Release(items); Release(folder); Release(shell); }
    }

    private static HashSet<string> FindDeadStartMenuShortcutNames(CancellationToken cancellation)
    {
        var dead = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var validByName = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        object? wshell = null;
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null) return dead;
            wshell = Activator.CreateInstance(type);
            if (wshell is null) return dead;

            string[] roots =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs)
            };
            foreach (string root in roots)
            {
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
                IEnumerable<string> links;
                try { links = Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories); }
                catch { continue; }
                foreach (string link in links)
                {
                    cancellation.ThrowIfCancellationRequested();
                    string baseName = Path.GetFileNameWithoutExtension(link).Trim();
                    if (baseName.Length == 0) continue;
                    object? shortcut = null;
                    try
                    {
                        shortcut = ((dynamic)wshell).CreateShortcut(link);
                        string targetPath = ((string?)((dynamic)shortcut).TargetPath ?? "").Trim();
                        bool isValid = targetPath.Length == 0 || File.Exists(targetPath) || Directory.Exists(targetPath);
                        if (isValid) validByName[baseName] = true;
                        else validByName.TryAdd(baseName, false);
                    }
                    catch { }
                    finally { Release(shortcut); }
                }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }
        finally { Release(wshell); }

        foreach (var (name, valid) in validByName)
            if (!valid) dead.Add(name);
        return dead;
    }

    private static void Release(object? value)
    {
        if (value is not null && Marshal.IsComObject(value)) Marshal.FinalReleaseComObject(value);
    }

    internal static string Classify(string name, string path)
    {
        if (IsSystemApp(name, path)) return "systemapps";
        if (path.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("microsoft", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Microsoft ", StringComparison.OrdinalIgnoreCase)) return "microsoft";
        string haystack = name + " " + path;
        foreach (var category in Categories)
            if (category.Terms.Any(term => haystack.Contains(term, StringComparison.OrdinalIgnoreCase))) return category.Key;
        return "";
    }

    internal static bool IsVisibleApp(string name, string path)
    {
        if (IsSystemApp(name, path)) return true;
        if (path.StartsWith("::{", StringComparison.Ordinal) ||
            path.StartsWith("{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("{D65231B0-B2F1-4857-A4CE-A8E7C6EA7D27}", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("{F38BF404-1D43-42F2-9305-67DE0B28FC23}", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return false;

        // Only keep real executables for filesystem or KnownFolder paths (drop folders, .chm, .txt, .pdf, .url, .cpl, .msc, scripts).
        if (Path.IsPathFullyQualified(path) || (path.StartsWith('{') && path.Contains('\\')))
        {
            string ext = Path.GetExtension(path);
            if (!string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase)) return false;
        }
        if (path.Contains(@"\Windows Kits\", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".msc", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".cpl", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".chm", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".url", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) return false;

        string[] exactExcluded =
        {
            "服务", "组件服务", "事件查看器", "注册表编辑器", "磁盘管理", "计算机管理", "任务计划程序",
            "性能监视器", "资源监视器", "Windows 工具", "Windows 备份", "运行", "入门", "获取帮助",
            "快速助手", "反馈中心", "单击以执行", "程序坞设置", "电子保修卡", "自动保存", "备份",
            "Services", "Event Viewer", "Registry Editor", "Computer Management", "Application Verifier",
            "Feedback Hub", "Autosave", "Backup", "More...", "License", "Release Notes", "Tutorials",
            "User Files Folder", "Skydive", "Node.js", "NVIDIA App", "NVIDIA Control Panel",
            "AMD Software", "Audio Console", "Nahimic", "Nahimic Companion", "WSL", "WSL Settings",
            "Blend for Visual Studio", "Windows Software Development Kit", "Windows Media Player Legacy",
            "Game Bar", "Family"
        };
        if (exactExcluded.Any(item => string.Equals(name, item, StringComparison.OrdinalIgnoreCase))) return false;

        string[] nameExcluded =
        {
            "command prompt", "developer powershell", "powershell ise", "package manager", "license manager",
            "app manager", "ni launcher", "datasocket", "database compare", "spreadsheet compare",
            "duplexing wizard", "configuration utility", "speed test", "read-only mode", "design assistant",
            "property mapping", "share config", "cbp2make", "(launcher)", "gpuview", "performance analyzer",
            "performance recorder", "app cert kit", "install additional", "visual studio installer",
            "application verifier", "control panel", "documentation", "user manual", "release notes",
            "readme", "tutorials", "support center", "website", "odbc", "wizard", "monitor", "plugin", "add-in",
            "监视器", "附加模块", "插件", "向导", "调度器", "样式库管理器", "项目编辑器", "语言首选项",
            "重置实用程序", "示例数据", "中文手册", "新功能", "问题反馈", "官网", "网站", "帮助"
        };
        if (nameExcluded.Any(term => name.Contains(term, StringComparison.OrdinalIgnoreCase))) return false;
        if (name.EndsWith(" Help", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Sample ", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Tools for ", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Overview of ", StringComparison.OrdinalIgnoreCase)) return false;

        string fileName = path.Contains('\\') ? Path.GetFileName(path) : path;
        string value = name + " " + fileName;
        string[] pathOrNameExcluded =
        {
            "uninstall", "uninstaller", "unins000", "卸载", "驱动", "driver", "firmware", "固件",
            "runtime", "redistributable", "update service", "更新服务", "setup", "安装程序", "安装向导",
            "diagnostic", "诊断工具", "help viewer", "帮助查看器", "feedback hub", "反馈中心",
            "repair", "修复工具", "修复或卸载", "background service", "后台服务",
            "Microsoft.Windows.AdministrativeTools", "Microsoft.Windows.Shell.RunDialog",
            "AddInMgr.exe", "InventorReset.exe"
        };
        return !pathOrNameExcluded.Any(term => value.Contains(term, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsSystemApp(string name, string path)
    {
        string[] names = { "task manager", "任务管理器", "device manager", "设备管理器", "control panel", "控制面板",
            "settings", "设置", "calculator", "计算器", "file explorer", "文件资源管理器", "windows terminal", "终端" };
        return names.Any(term => string.Equals(name, term, StringComparison.OrdinalIgnoreCase));
    }

    internal static bool Matches(LaunchpadApp app, string query)
    {
        var compare = CultureInfo.CurrentCulture.CompareInfo;
        const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreWidth | CompareOptions.IgnoreNonSpace;
        return compare.IndexOf(app.Pin.Name, query, options) >= 0 || compare.IndexOf(app.Pin.Target, query, options) >= 0;
    }
}
