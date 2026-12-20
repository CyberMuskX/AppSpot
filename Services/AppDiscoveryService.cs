using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using AppSpot.Models;
using Microsoft.Win32;

namespace AppSpot.Services;

public sealed partial class AppDiscoveryService
{
    private static readonly string CacheFilePath = Path.Combine(AppSettings.DataDirectory, "index_cache.json");

    private static readonly string[] ExcludedPathSegments =
    [
        @"\downloads\",
        @"\temp\",
        @"\tmp\",
        @"\$recycle.bin\",
        @"\windows\installer\",
        @"\windows\winsxs\",
        @"\package cache\",
        @"\microsoft\windows\inetcache\",
        @"\crashpad\",
        @"\appdata\local\temp\"
    ];

    private static readonly HashSet<string> RejectedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".msi", ".msix", ".msixbundle", ".appx", ".appxbundle",
        ".cab", ".zip", ".rar", ".7z", ".tar", ".gz",
        ".html", ".htm", ".chm", ".txt", ".md", ".pdf", ".doc", ".docx", ".rtf",
        ".url", ".bat", ".vbs", ".ps1", ".reg", ".log", ".ini"
    };

    private static readonly Regex JunkNameRegex = JunkNameRegexFactory();

    [GeneratedRegex(
        @"(^|\b|[\s_\-.])(unins\d*|uninst|uninstall|setup|install|installer|updater|update|crashpad|crashreporter|bugreport|redist|redistributable|vcredist|dxsetup|msiexec|readme|license|manual|manuals|documentation|changelog|website|homepage|release\s*notes|diagnostics|repair)($|\b|[\s_\-.])|(\s|^)help$|卸载|安装程序|安装向导|更新程序|升级程序|帮助文档|用户手册|使用说明|说明书|官方网站|访问官网|修复工具",
        RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex JunkNameRegexFactory();

    // Curated bilingual aliases so users can search in Chinese, English, abbreviations, or common nicknames.
    private static readonly (string Key, string[] Aliases)[] BuiltinAliasRules =
    [
        ("chrome", ["谷歌浏览器", "google chrome", "google", "浏览器", "gg", "llq"]),
        ("msedge", ["edge", "microsoft edge", "微软浏览器", "浏览器"]),
        ("firefox", ["火狐", "火狐浏览器", "mozilla"]),
        ("wechat", ["微信", "weixin", "wx", "威信", "微兴"]),
        ("weixin", ["微信", "wechat", "wx"]),
        ("qq", ["腾讯qq", "tencent qq", "企鹅"]),
        ("tim", ["腾讯tim", "office qq"]),
        ("dingtalk", ["钉钉", "dingding", "dd"]),
        ("feishu", ["飞书", "lark", "fs"]),
        ("lark", ["飞书", "feishu"]),
        ("wemeet", ["腾讯会议", "tencent meeting", "txhy"]),
        ("zoom", ["zoom会议"]),
        ("code", ["vscode", "visual studio code", "vs code", "vsc"]),
        ("visual studio code", ["vscode", "code", "vsc"]),
        ("cursor", ["cursor ai", "cursor editor", "ai编辑器"]),
        ("devenv", ["visual studio", "vs"]),
        ("idea64", ["intellij idea", "idea"]),
        ("pycharm64", ["pycharm"]),
        ("webstorm64", ["webstorm"]),
        ("notepad", ["记事本", "jsb", "txt"]),
        ("notepad++", ["npp", "记事本"]),
        ("calc", ["计算器", "calculator", "jsq"]),
        ("calculator", ["计算器", "calc", "jsq"]),
        ("mspaint", ["画图", "paint", "ht"]),
        ("paint", ["画图", "mspaint", "ht"]),
        ("snippingtool", ["截图", "截图工具", "screenclip", "jt"]),
        ("screenclippinghost", ["截图", "截图工具"]),
        ("wt", ["windows terminal", "终端", "terminal", "命令行", "zd"]),
        ("windowsterminal", ["终端", "terminal", "wt", "命令行"]),
        ("cmd", ["命令提示符", "命令行", "command prompt"]),
        ("powershell", ["ps", "pwsh", "终端"]),
        ("pwsh", ["powershell", "ps", "终端"]),
        ("explorer", ["文件资源管理器", "资源管理器", "我的电脑", "此电脑", "file explorer"]),
        ("taskmgr", ["任务管理器", "task manager", "rwglq"]),
        ("control", ["控制面板", "control panel", "kzmb"]),
        ("ms-settings", ["设置", "系统设置", "settings", "windows settings"]),
        ("settings", ["设置", "系统设置", "windows设置"]),
        ("regedit", ["注册表", "注册表编辑器", "registry editor"]),
        ("mstsc", ["远程桌面", "remote desktop", "rdp"]),
        ("winword", ["word", "microsoft word", "文档"]),
        ("excel", ["microsoft excel", "表格"]),
        ("powerpnt", ["powerpoint", "ppt", "演示文稿"]),
        ("wps", ["wps office", "金山文档", "word", "excel", "ppt"]),
        ("cloudmusic", ["网易云音乐", "wyyyy", "云音乐", "音乐"]),
        ("qqmusic", ["qq音乐", "音乐"]),
        ("kugou", ["酷狗音乐", "酷狗"]),
        ("jianyingpro", ["剪映", "剪映专业版", "jy", "capcut"]),
        ("剪映", ["jianying", "jy", "剪映专业版", "capcut"]),
        ("baidunetdisk", ["百度网盘", "百度云", "bdwp", "网盘"]),
        ("mcloud", ["中国移动云盘", "移动云盘", "和彩云", "云盘"]),
        ("quark", ["夸克", "夸克网盘", "夸克浏览器"]),
        ("aliyundrive", ["阿里云盘", "alyp", "网盘"]),
        ("bilibili", ["b站", "哔哩哔哩", "bzhan", "blbl"]),
        ("potplayer", ["播放器", "pot", "视频播放器"]),
        ("vlc", ["vlc播放器", "视频"]),
        ("obs64", ["obs", "obs studio", "录屏", "直播"]),
        ("steam", ["游戏平台", "蒸汽平台"]),
        ("localsend", ["局域网传输", "互传", "传文件"]),
        ("winscp", ["ftp", "sftp", "文件传输"]),
        ("clash", ["代理", "梯子", "vpn"]),
        ("v2rayn", ["代理", "vpn"]),
        ("obsidian", ["笔记", "markdown"]),
        ("notion", ["笔记", "知识库"]),
        ("typora", ["markdown", "笔记"]),
        ("xmind", ["思维导图", "导图"]),
        ("7zfm", ["7zip", "7-zip", "压缩", "解压"]),
        ("winrar", ["rar", "压缩", "解压"]),
        ("bandizip", ["压缩", "解压", "bz"]),
        ("everything", ["文件搜索", "搜索文件"]),
        ("postman", ["api", "接口调试"]),
        ("docker desktop", ["docker", "容器"]),
        ("git-bash", ["git bash", "git", "bash"]),
        ("python", ["python3", "py"])
    ];

    public static bool IsJunkOrInstaller(string name, string path)
    {
        if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(path))
            return true;

        var normalizedName = name.Trim();
        var normalizedPath = path.Trim();

        if (normalizedName.Equals("AppSpot", StringComparison.OrdinalIgnoreCase) ||
            normalizedName.StartsWith("AppSpot ", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var lowerPath = normalizedPath.ToLowerInvariant();
        foreach (var seg in ExcludedPathSegments)
        {
            if (lowerPath.Contains(seg, StringComparison.Ordinal))
                return true;
        }

        // Reject installer/archive/doc file extensions (for filesystem paths)
        if (!lowerPath.Contains("shell:appsfolder", StringComparison.Ordinal))
        {
            var ext = Path.GetExtension(lowerPath);
            if (!string.IsNullOrEmpty(ext) && RejectedExtensions.Contains(ext))
                return true;
        }

        if (JunkNameRegex.IsMatch(normalizedName))
            return true;

        var fileStem = Path.GetFileNameWithoutExtension(normalizedPath);
        if (!string.IsNullOrWhiteSpace(fileStem) && JunkNameRegex.IsMatch(fileStem))
            return true;

        return false;
    }

    public List<AppEntry> DiscoverApps(AppSettings settings)
    {
        var rawCandidates = new List<RawCandidate>(256);

        // 1. Start Menu shortcuts (User + All Users)
        var startMenuFolders = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)
        };
        foreach (var dir in startMenuFolders.Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            ScanDirectoryForShortcuts(dir, maxDepth: 4, sourceTag: "开始菜单", rawCandidates);
        }

        // 2. shell:AppsFolder (UWP / Store / MSIX + system apps)
        ScanShellAppsFolder(rawCandidates);

        // 3. Registry App Paths
        ScanRegistryAppPaths(Registry.LocalMachine, rawCandidates);
        ScanRegistryAppPaths(Registry.CurrentUser, rawCandidates);

        // 4. Desktop shortcuts (User + Public) so desktop-only apps are still found cleanly
        var desktopFolders = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
        };
        foreach (var dir in desktopFolders.Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            ScanDirectoryForShortcuts(dir, maxDepth: 0, sourceTag: "桌面应用", rawCandidates);
        }

        // 5. Registry Uninstall entries (captures portable/non-StartMenu installed apps)
        ScanUninstallRegistry(RegistryHive.LocalMachine, RegistryView.Registry64, rawCandidates);
        ScanUninstallRegistry(RegistryHive.LocalMachine, RegistryView.Registry32, rawCandidates);
        ScanUninstallRegistry(RegistryHive.CurrentUser, RegistryView.Default, rawCandidates);

        // 6. User custom folders
        foreach (var customDir in settings.CustomFolders.Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d)))
        {
            ScanCustomFolder(customDir, maxDepth: 2, rawCandidates);
        }

        // 7. Essential built-in Windows tools fallback
        AddSystemBuiltins(rawCandidates);

        // Deduplicate & build enriched AppEntry list
        return DeduplicateAndBuild(rawCandidates, settings);
    }

    public List<AppEntry> LoadCachedIndex(AppSettings settings)
    {
        try
        {
            if (!File.Exists(CacheFilePath))
                return [];

            var json = File.ReadAllText(CacheFilePath);
            var cached = JsonSerializer.Deserialize<List<CachedAppRecord>>(json);
            if (cached is null || cached.Count == 0)
                return [];

            var list = new List<AppEntry>(cached.Count);
            foreach (var rec in cached)
            {
                if (IsJunkOrInstaller(rec.Name, rec.LaunchTarget))
                    continue;

                var entry = new AppEntry
                {
                    Id = rec.Id,
                    Name = rec.Name,
                    Subtitle = rec.Subtitle,
                    LaunchTarget = rec.LaunchTarget,
                    LaunchKind = rec.LaunchKind,
                    WorkingDirectory = rec.WorkingDirectory,
                    Arguments = rec.Arguments,
                    IconSourcePath = rec.IconSourcePath,
                    SourceTag = rec.SourceTag,
                    ExeStem = rec.ExeStem
                };

                foreach (var alias in rec.Aliases)
                    entry.Aliases.Add(alias);

                ApplySettingsAndPrecompute(entry, settings);
                list.Add(entry);
            }

            return list;
        }
        catch
        {
            return [];
        }
    }

    public void SaveCachedIndex(IReadOnlyList<AppEntry> entries)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.DataDirectory);
            var records = entries.Select(e => new CachedAppRecord
            {
                Id = e.Id,
                Name = e.Name,
                Subtitle = e.Subtitle,
                LaunchTarget = e.LaunchTarget,
                LaunchKind = e.LaunchKind,
                WorkingDirectory = e.WorkingDirectory,
                Arguments = e.Arguments,
                IconSourcePath = e.IconSourcePath,
                SourceTag = e.SourceTag,
                ExeStem = e.ExeStem,
                Aliases = [.. e.Aliases]
            }).ToList();

            var json = JsonSerializer.Serialize(records);
            File.WriteAllText(CacheFilePath, json);
        }
        catch
        {
            // Ignore cache write errors.
        }
    }

    private static void ScanDirectoryForShortcuts(string rootDir, int maxDepth, string sourceTag, List<RawCandidate> output)
    {
        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((rootDir, 0));

        while (queue.Count > 0)
        {
            var (dir, depth) = queue.Dequeue();

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(dir, "*.lnk", SearchOption.TopDirectoryOnly);
            }
            catch
            {
                continue;
            }

            foreach (var lnkPath in files)
            {
                var name = Path.GetFileNameWithoutExtension(lnkPath).Trim();
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                var shortcutInfo = NativeInterop.ReadShortcut(lnkPath);
                var target = shortcutInfo?.TargetPath ?? string.Empty;
                var args = shortcutInfo?.Arguments ?? string.Empty;
                var workDir = shortcutInfo?.WorkingDirectory ?? string.Empty;
                var iconLoc = CleanIconLocation(shortcutInfo?.IconLocation);

                // Validate shortcut target
                var effectivePath = !string.IsNullOrWhiteSpace(target) ? target : lnkPath;
                if (IsJunkOrInstaller(name, effectivePath))
                    continue;

                // Skip broken file targets (except shell: or empty target pointing to MSI advertised shortcuts)
                if (!string.IsNullOrWhiteSpace(target) &&
                    !target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) &&
                    !File.Exists(target) &&
                    !Directory.Exists(target))
                {
                    continue;
                }

                // Skip shortcuts pointing straight to directories unless it's a known utility
                if (!string.IsNullOrWhiteSpace(target) && Directory.Exists(target) && !File.Exists(target))
                    continue;

                var iconPath = !string.IsNullOrWhiteSpace(iconLoc) && File.Exists(iconLoc)
                    ? iconLoc
                    : (!string.IsNullOrWhiteSpace(target) && File.Exists(target) ? target : lnkPath);

                output.Add(new RawCandidate
                {
                    Name = name,
                    LaunchTarget = lnkPath,
                    ResolvedExePath = File.Exists(target) ? target : string.Empty,
                    LaunchKind = LaunchKind.Shortcut,
                    WorkingDirectory = workDir,
                    Arguments = args,
                    IconSourcePath = iconPath,
                    SourceTag = sourceTag,
                    Priority = sourceTag == "开始菜单" ? 100 : 80
                });
            }

            if (depth < maxDepth)
            {
                try
                {
                    foreach (var sub in Directory.EnumerateDirectories(dir))
                    {
                        var folderName = Path.GetFileName(sub);
                        if (folderName.Equals("AppSpot 同步应用", StringComparison.OrdinalIgnoreCase))
                            continue;
                        queue.Enqueue((sub, depth + 1));
                    }
                }
                catch
                {
                    // Skip inaccessible directories.
                }
            }
        }
    }

    private static void ScanShellAppsFolder(List<RawCandidate> output)
    {
        NativeInterop.RunOnStaThread(() =>
        {
            object? shellObj = null;
            object? folderObj = null;
            object? itemsObj = null;
            try
            {
                var shellType = Type.GetTypeFromProgID("Shell.Application");
                if (shellType is null)
                    return;

                shellObj = Activator.CreateInstance(shellType);
                if (shellObj is null)
                    return;

                dynamic shell = shellObj;
                folderObj = shell.NameSpace("shell:AppsFolder");
                if (folderObj is null)
                    return;

                dynamic folder = folderObj;
                itemsObj = folder.Items();
                if (itemsObj is null)
                    return;

                dynamic items = itemsObj;
                foreach (dynamic item in items)
                {
                    try
                    {
                        string name = item.Name ?? string.Empty;
                        string path = item.Path ?? string.Empty;

                        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(path))
                            continue;

                        if (IsJunkOrInstaller(name, path))
                            continue;

                        bool isFilePath = path.Length >= 3 && path[1] == ':' && path[2] == '\\';
                        if (isFilePath)
                        {
                            if (!File.Exists(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                                continue;

                            output.Add(new RawCandidate
                            {
                                Name = name.Trim(),
                                LaunchTarget = path,
                                ResolvedExePath = path,
                                LaunchKind = LaunchKind.Executable,
                                WorkingDirectory = Path.GetDirectoryName(path) ?? string.Empty,
                                IconSourcePath = path,
                                SourceTag = "系统应用",
                                Priority = 92
                            });
                        }
                        else
                        {
                            // UWP / Store / MSIX AUMID (e.g., Anysphere.Cursor, Microsoft.WindowsCalculator_8wekyb3d8bbwe!App)
                            output.Add(new RawCandidate
                            {
                                Name = name.Trim(),
                                LaunchTarget = path,
                                ResolvedExePath = string.Empty,
                                LaunchKind = LaunchKind.AppsFolderAumid,
                                IconSourcePath = $"shell:AppsFolder\\{path}",
                                SourceTag = "系统/商店应用",
                                Priority = 95
                            });
                        }
                    }
                    finally
                    {
                        if (item is not null && Marshal.IsComObject(item))
                            Marshal.FinalReleaseComObject(item);
                    }
                }
            }
            catch
            {
                // Best-effort COM enumeration.
            }
            finally
            {
                if (itemsObj is not null && Marshal.IsComObject(itemsObj))
                    Marshal.FinalReleaseComObject(itemsObj);
                if (folderObj is not null && Marshal.IsComObject(folderObj))
                    Marshal.FinalReleaseComObject(folderObj);
                if (shellObj is not null && Marshal.IsComObject(shellObj))
                    Marshal.FinalReleaseComObject(shellObj);
            }
        });
    }

    private static void ScanRegistryAppPaths(RegistryKey hive, List<RawCandidate> output)
    {
        try
        {
            using var root = hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths");
            if (root is null)
                return;

            foreach (var subName in root.GetSubKeyNames())
            {
                try
                {
                    using var sub = root.OpenSubKey(subName);
                    var rawPath = sub?.GetValue(null) as string;
                    var cleanPath = UnquotePath(rawPath);
                    if (string.IsNullOrWhiteSpace(cleanPath) || !File.Exists(cleanPath))
                        continue;

                    if (!cleanPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var displayName = Path.GetFileNameWithoutExtension(cleanPath);
                    if (IsJunkOrInstaller(displayName, cleanPath))
                        continue;

                    output.Add(new RawCandidate
                    {
                        Name = displayName,
                        LaunchTarget = cleanPath,
                        ResolvedExePath = cleanPath,
                        LaunchKind = LaunchKind.Executable,
                        WorkingDirectory = Path.GetDirectoryName(cleanPath) ?? string.Empty,
                        IconSourcePath = cleanPath,
                        SourceTag = "注册表应用",
                        Priority = 60
                    });
                }
                catch
                {
                    // Skip individual malformed subkeys.
                }
            }
        }
        catch
        {
            // Ignore inaccessible hive.
        }
    }

    private static void ScanUninstallRegistry(RegistryHive hive, RegistryView view, List<RawCandidate> output)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var uninstall = baseKey.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
            if (uninstall is null)
                return;

            foreach (var subName in uninstall.GetSubKeyNames())
            {
                try
                {
                    using var sub = uninstall.OpenSubKey(subName);
                    if (sub is null)
                        continue;

                    if (sub.GetValue("SystemComponent") is int sc && sc == 1)
                        continue;

                    var displayName = (sub.GetValue("DisplayName") as string)?.Trim();
                    if (string.IsNullOrWhiteSpace(displayName))
                        continue;

                    if (IsJunkOrInstaller(displayName, string.Empty))
                        continue;

                    var exePath = ResolveExeFromUninstallKey(sub, displayName);
                    if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                        continue;

                    if (IsJunkOrInstaller(displayName, exePath))
                        continue;

                    output.Add(new RawCandidate
                    {
                        Name = displayName,
                        LaunchTarget = exePath,
                        ResolvedExePath = exePath,
                        LaunchKind = LaunchKind.Executable,
                        WorkingDirectory = Path.GetDirectoryName(exePath) ?? string.Empty,
                        IconSourcePath = exePath,
                        SourceTag = "已安装应用",
                        Priority = 55
                    });
                }
                catch
                {
                    // Skip invalid key.
                }
            }
        }
        catch
        {
            // Ignore inaccessible hive.
        }
    }

    private static string? ResolveExeFromUninstallKey(RegistryKey sub, string displayName)
    {
        var displayIcon = CleanIconLocation(sub.GetValue("DisplayIcon") as string);
        if (!string.IsNullOrWhiteSpace(displayIcon) &&
            displayIcon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
            File.Exists(displayIcon) &&
            !IsJunkOrInstaller(Path.GetFileNameWithoutExtension(displayIcon), displayIcon))
        {
            return displayIcon;
        }

        var installLoc = UnquotePath(sub.GetValue("InstallLocation") as string);
        if (string.IsNullOrWhiteSpace(installLoc) || !Directory.Exists(installLoc))
            return null;

        // Avoid scanning massive root directories like C:\Program Files
        var trimmed = installLoc.TrimEnd('\\');
        if (trimmed.Equals(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            var exes = Directory.EnumerateFiles(installLoc, "*.exe", SearchOption.TopDirectoryOnly)
                .Where(f => !IsJunkOrInstaller(Path.GetFileNameWithoutExtension(f), f))
                .ToList();

            if (exes.Count == 1)
                return exes[0];

            var nameLower = PinyinHelper.NormalizeCompact(displayName);
            foreach (var exe in exes)
            {
                var stem = PinyinHelper.NormalizeCompact(Path.GetFileNameWithoutExtension(exe));
                if (stem.Length >= 3 && (nameLower.Contains(stem, StringComparison.Ordinal) || stem.Contains(nameLower, StringComparison.Ordinal)))
                    return exe;
            }
        }
        catch
        {
            // Skip inaccessible folders.
        }

        return null;
    }

    private static void ScanCustomFolder(string rootDir, int maxDepth, List<RawCandidate> output)
    {
        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((rootDir, 0));

        while (queue.Count > 0)
        {
            var (dir, depth) = queue.Dequeue();

            try
            {
                foreach (var file in Directory.EnumerateFiles(dir))
                {
                    var ext = Path.GetExtension(file);
                    if (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
                    {
                        var name = Path.GetFileNameWithoutExtension(file);
                        var info = NativeInterop.ReadShortcut(file);
                        var target = info?.TargetPath ?? string.Empty;
                        if (IsJunkOrInstaller(name, string.IsNullOrWhiteSpace(target) ? file : target))
                            continue;

                        output.Add(new RawCandidate
                        {
                            Name = name,
                            LaunchTarget = file,
                            ResolvedExePath = File.Exists(target) ? target : string.Empty,
                            LaunchKind = LaunchKind.Shortcut,
                            WorkingDirectory = info?.WorkingDirectory ?? string.Empty,
                            Arguments = info?.Arguments ?? string.Empty,
                            IconSourcePath = File.Exists(target) ? target : file,
                            SourceTag = "自定义目录",
                            Priority = 85
                        });
                    }
                    else if (ext.Equals(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        var name = Path.GetFileNameWithoutExtension(file);
                        if (IsJunkOrInstaller(name, file))
                            continue;

                        output.Add(new RawCandidate
                        {
                            Name = name,
                            LaunchTarget = file,
                            ResolvedExePath = file,
                            LaunchKind = LaunchKind.Executable,
                            WorkingDirectory = Path.GetDirectoryName(file) ?? string.Empty,
                            IconSourcePath = file,
                            SourceTag = "自定义目录",
                            Priority = 75
                        });
                    }
                }
            }
            catch
            {
                // Ignore directory errors.
            }

            if (depth < maxDepth)
            {
                try
                {
                    foreach (var sub in Directory.EnumerateDirectories(dir))
                        queue.Enqueue((sub, depth + 1));
                }
                catch
                {
                    // Ignore directory errors.
                }
            }
        }
    }

    private static void AddSystemBuiltins(List<RawCandidate> output)
    {
        var sys32 = Environment.SystemDirectory;
        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        var builtins = new (string Name, string Path, string Source)[]
        {
            ("记事本 (Notepad)", Path.Combine(sys32, "notepad.exe"), "系统工具"),
            ("画图 (Paint)", Path.Combine(sys32, "mspaint.exe"), "系统工具"),
            ("命令提示符 (CMD)", Path.Combine(sys32, "cmd.exe"), "系统工具"),
            ("任务管理器", Path.Combine(sys32, "Taskmgr.exe"), "系统工具"),
            ("控制面板", Path.Combine(sys32, "control.exe"), "系统工具"),
            ("远程桌面连接", Path.Combine(sys32, "mstsc.exe"), "系统工具"),
            ("注册表编辑器", Path.Combine(winDir, "regedit.exe"), "系统工具"),
            ("文件资源管理器", Path.Combine(winDir, "explorer.exe"), "系统工具"),
            ("Windows PowerShell", Path.Combine(sys32, @"WindowsPowerShell\v1.0\powershell.exe"), "系统工具")
        };

        foreach (var (name, path, source) in builtins)
        {
            if (File.Exists(path))
            {
                output.Add(new RawCandidate
                {
                    Name = name,
                    LaunchTarget = path,
                    ResolvedExePath = path,
                    LaunchKind = LaunchKind.Executable,
                    WorkingDirectory = Path.GetDirectoryName(path) ?? string.Empty,
                    IconSourcePath = path,
                    SourceTag = source,
                    Priority = 50
                });
            }
        }
    }

    private static List<AppEntry> DeduplicateAndBuild(List<RawCandidate> rawCandidates, AppSettings settings)
    {
        // Sort highest priority first so better sources (Start Menu / AppsFolder) win over raw Registry exe names
        rawCandidates.Sort((a, b) => b.Priority.CompareTo(a.Priority));

        var byTargetKey = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
        var byNormalizedName = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);

        foreach (var cand in rawCandidates)
        {
            var targetKey = !string.IsNullOrWhiteSpace(cand.ResolvedExePath)
                ? NormalizePathKey(cand.ResolvedExePath)
                : NormalizePathKey(cand.LaunchTarget);

            var nameKey = PinyinHelper.NormalizeCompact(cand.Name);
            if (string.IsNullOrWhiteSpace(targetKey) || string.IsNullOrWhiteSpace(nameKey))
                continue;

            AppEntry? existing = null;
            if (byTargetKey.TryGetValue(targetKey, out var foundByTarget))
                existing = foundByTarget;
            else if (byNormalizedName.TryGetValue(nameKey, out var foundByName))
                existing = foundByName;

            if (existing is not null)
            {
                // Merge alias and additional exe stem from secondary source
                if (!existing.Name.Equals(cand.Name, StringComparison.OrdinalIgnoreCase))
                    existing.Aliases.Add(cand.Name);

                var candStem = !string.IsNullOrWhiteSpace(cand.ResolvedExePath)
                    ? Path.GetFileNameWithoutExtension(cand.ResolvedExePath)
                    : string.Empty;
                if (!string.IsNullOrWhiteSpace(candStem))
                    existing.Aliases.Add(candStem);

                if (string.IsNullOrWhiteSpace(existing.IconSourcePath) && !string.IsNullOrWhiteSpace(cand.IconSourcePath))
                    existing.IconSourcePath = cand.IconSourcePath;

                continue;
            }

            var exeStem = cand.LaunchKind == LaunchKind.AppsFolderAumid
                ? ExtractAumidStem(cand.LaunchTarget)
                : Path.GetFileNameWithoutExtension(
                    !string.IsNullOrWhiteSpace(cand.ResolvedExePath) ? cand.ResolvedExePath : cand.LaunchTarget);

            var subtitle = cand.LaunchKind == LaunchKind.AppsFolderAumid
                ? $"{cand.SourceTag} · {cand.LaunchTarget}"
                : (!string.IsNullOrWhiteSpace(cand.ResolvedExePath)
                    ? $"{cand.SourceTag} · {cand.ResolvedExePath}"
                    : $"{cand.SourceTag} · {cand.LaunchTarget}");

            var entry = new AppEntry
            {
                Id = targetKey,
                Name = cand.Name,
                Subtitle = subtitle,
                LaunchTarget = cand.LaunchTarget,
                LaunchKind = cand.LaunchKind,
                WorkingDirectory = cand.WorkingDirectory,
                Arguments = cand.Arguments,
                IconSourcePath = cand.IconSourcePath,
                SourceTag = cand.SourceTag,
                ExeStem = exeStem
            };

            if (!string.IsNullOrWhiteSpace(exeStem) && !exeStem.Equals(entry.Name, StringComparison.OrdinalIgnoreCase))
                entry.Aliases.Add(exeStem);

            EnrichBuiltinAliases(entry);

            byTargetKey[targetKey] = entry;
            byNormalizedName[nameKey] = entry;
        }

        var results = byTargetKey.Values.ToList();
        foreach (var entry in results)
            ApplySettingsAndPrecompute(entry, settings);

        return results;
    }

    public static void ApplySettingsAndPrecompute(AppEntry entry, AppSettings settings)
    {
        entry.IsPinned = settings.PinnedIds.Contains(entry.Id);
        entry.IsHidden = settings.HiddenIds.Contains(entry.Id);

        if (settings.UsageStats.TryGetValue(entry.Id, out var stats))
        {
            entry.LaunchCount = stats.Count;
            entry.LastLaunchedUtc = stats.LastUsedUtc;
        }

        PrecomputeSearchKeys(entry);
    }

    public static void PrecomputeSearchKeys(AppEntry entry)
    {
        entry.NameLower = entry.Name.ToLowerInvariant();
        entry.NameCompact = PinyinHelper.NormalizeCompact(entry.Name);
        entry.PinyinFull = PinyinHelper.GetPinyinFull(entry.Name);
        entry.PinyinInitials = PinyinHelper.GetPinyinInitials(entry.Name);
        entry.WordInitials = PinyinHelper.GetWordInitials(entry.Name);

        entry.SearchTerms.Clear();
        AddSearchTerm(entry.SearchTerms, entry.Name);

        if (!string.IsNullOrWhiteSpace(entry.ExeStem))
            AddSearchTerm(entry.SearchTerms, entry.ExeStem);

        foreach (var alias in entry.Aliases)
            AddSearchTerm(entry.SearchTerms, alias);
    }

    private static void AddSearchTerm(List<SearchTermKey> terms, string raw)
    {
        var text = raw.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(text))
            return;

        var compact = PinyinHelper.NormalizeCompact(text);
        var pyFull = PinyinHelper.GetPinyinFull(text);
        var pyInit = PinyinHelper.GetPinyinInitials(text);
        var wordInit = PinyinHelper.GetWordInitials(text);
        terms.Add(new SearchTermKey(text, compact, pyFull, pyInit, wordInit));
    }

    private static void EnrichBuiltinAliases(AppEntry entry)
    {
        var nameLower = entry.Name.ToLowerInvariant();
        var stemLower = entry.ExeStem.ToLowerInvariant();
        var targetLower = entry.LaunchTarget.ToLowerInvariant();

        foreach (var (key, aliases) in BuiltinAliasRules)
        {
            if (nameLower.Contains(key, StringComparison.Ordinal) ||
                stemLower.Contains(key, StringComparison.Ordinal) ||
                targetLower.Contains(key, StringComparison.Ordinal))
            {
                foreach (var alias in aliases)
                    entry.Aliases.Add(alias);
            }
        }
    }

    private static string ExtractAumidStem(string aumid)
    {
        var bang = aumid.IndexOf('!');
        var left = bang > 0 ? aumid[..bang] : aumid;
        var underscore = left.IndexOf('_');
        if (underscore > 0)
            left = left[..underscore];

        var lastDot = left.LastIndexOf('.');
        return lastDot >= 0 && lastDot + 1 < left.Length ? left[(lastDot + 1)..] : left;
    }

    private static string NormalizePathKey(string path)
    {
        try
        {
            if (path.Length >= 3 && path[1] == ':' && path[2] == '\\')
                return Path.GetFullPath(path).ToLowerInvariant();
        }
        catch
        {
            // Fallback to trimmed lowercase.
        }

        return path.Trim().ToLowerInvariant();
    }

    private static string CleanIconLocation(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        var val = Environment.ExpandEnvironmentVariables(raw.Trim());
        var comma = val.LastIndexOf(',');
        if (comma > 0 && int.TryParse(val[(comma + 1)..].Trim(), out _))
            val = val[..comma];

        return UnquotePath(val);
    }

    private static string UnquotePath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        var trimmed = Environment.ExpandEnvironmentVariables(raw.Trim());
        if (trimmed.StartsWith('"'))
        {
            var endQuote = trimmed.IndexOf('"', 1);
            if (endQuote > 1)
                return trimmed[1..endQuote];
        }
        return trimmed.Trim('"');
    }

    private sealed class RawCandidate
    {
        public string Name { get; init; } = string.Empty;
        public string LaunchTarget { get; init; } = string.Empty;
        public string ResolvedExePath { get; init; } = string.Empty;
        public LaunchKind LaunchKind { get; init; }
        public string WorkingDirectory { get; init; } = string.Empty;
        public string Arguments { get; init; } = string.Empty;
        public string IconSourcePath { get; init; } = string.Empty;
        public string SourceTag { get; init; } = string.Empty;
        public int Priority { get; init; }
    }

    private sealed class CachedAppRecord
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Subtitle { get; set; } = string.Empty;
        public string LaunchTarget { get; set; } = string.Empty;
        public LaunchKind LaunchKind { get; set; }
        public string WorkingDirectory { get; set; } = string.Empty;
        public string Arguments { get; set; } = string.Empty;
        public string IconSourcePath { get; set; } = string.Empty;
        public string SourceTag { get; set; } = string.Empty;
        public string ExeStem { get; set; } = string.Empty;
        public List<string> Aliases { get; set; } = [];
    }
}
