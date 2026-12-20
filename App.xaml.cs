using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using AppSpot.Models;
using AppSpot.Services;
using Microsoft.Win32;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using Forms = System.Windows.Forms;

namespace AppSpot;

public partial class App : Application
{
    private const int HotkeyId = 9001;
    private const string MutexName = "Local\\AppSpot_SingleInstance_Mutex";
    private const string WakeEventName = "Local\\AppSpot_ShowWindow_Event";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _wakeEvent;
    private RegisteredWaitHandle? _registeredWakeWait;

    private AppSettings _settings = new();
    private readonly AppDiscoveryService _discovery = new();
    private List<AppEntry> _apps = [];
    private MainWindow? _mainWindow;
    private SettingsWindow? _settingsWindow;
    private Forms.NotifyIcon? _trayIcon;
    private Drawing.Icon? _trayDrawingIcon;
    private IntPtr _hotkeyHwnd;
    private bool _isRefreshing;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Any(a => a.Equals("--self-test", StringComparison.OrdinalIgnoreCase)))
        {
            NativeInterop.AttachParentConsoleIfAvailable();
            int exitCode = RunSelfTests();
            Shutdown(exitCode);
            return;
        }

        // Single-instance check
        _instanceMutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            try
            {
                using var wake = EventWaitHandle.OpenExisting(WakeEventName);
                wake.Set();
            }
            catch
            {
                // Ignore if primary instance is shutting down.
            }
            Shutdown(0);
            return;
        }

        _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName);
        _registeredWakeWait = ThreadPool.RegisterWaitForSingleObject(
            _wakeEvent,
            (_, _) => Dispatcher.BeginInvoke(() => _mainWindow?.ShowAndFocus()),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);

        _settings = AppSettings.Load();
        _apps = _discovery.LoadCachedIndex(_settings);

        _mainWindow = new MainWindow(_settings, RefreshAppsAsync, OpenSettingsWindow);
        _mainWindow.EnsureHandleCreatedForHotkeys(WndProc);
        _hotkeyHwnd = new WindowInteropHelper(_mainWindow).Handle;
        _mainWindow.UpdateApps(_apps, isIndexing: true);

        SetupTrayIcon();
        RegisterConfiguredHotkey();

        SystemEvents.UserPreferenceChanged += SystemEvents_UserPreferenceChanged;

        // Ensure Start Menu shortcut exists for easy discovery from Windows Start Menu
        var exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
        if (!string.IsNullOrEmpty(exePath) && !File.Exists(NativeInterop.GetAppStartMenuShortcutPath()))
        {
            _ = Task.Run(() => NativeInterop.EnsureAppStartMenuShortcut(exePath));
        }

        // Show immediately if explicitly requested via --show, or on very first run
        bool showOnLaunch = e.Args.Any(a => a.Equals("--show", StringComparison.OrdinalIgnoreCase)) || _apps.Count == 0;
        if (showOnLaunch)
            _mainWindow.ShowAndFocus();

        await RefreshAppsAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= SystemEvents_UserPreferenceChanged;

        if (_hotkeyHwnd != IntPtr.Zero)
            NativeInterop.UnregisterHotKey(_hotkeyHwnd, HotkeyId);

        _registeredWakeWait?.Unregister(null);
        _wakeEvent?.Dispose();
        _instanceMutex?.Dispose();

        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        _trayDrawingIcon?.Dispose();

        base.OnExit(e);
    }

    private void SystemEvents_UserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color)
        {
            Dispatcher.BeginInvoke(() => _mainWindow?.ApplyTheme());
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeInterop.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            _mainWindow?.ToggleVisibility();
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void RegisterConfiguredHotkey()
    {
        if (_hotkeyHwnd == IntPtr.Zero || _mainWindow is null)
            return;

        NativeInterop.UnregisterHotKey(_hotkeyHwnd, HotkeyId);

        var (mods, vk) = NativeInterop.ParseHotkeyPreset(_settings.HotkeyPreset);
        if (NativeInterop.RegisterHotKey(_hotkeyHwnd, HotkeyId, mods, vk))
        {
            _mainWindow.SetHotkeyWarning(string.Empty);
            return;
        }

        // Automatic fallback if Alt+Space is already claimed by another launcher
        if (_settings.HotkeyPreset != "Alt+Q")
        {
            var (fbMods, fbVk) = NativeInterop.ParseHotkeyPreset("Alt+Q");
            if (NativeInterop.RegisterHotKey(_hotkeyHwnd, HotkeyId, fbMods, fbVk))
            {
                var orig = _settings.HotkeyPreset;
                _settings.HotkeyPreset = "Alt+Q";
                _settings.Save();
                _mainWindow.SetHotkeyWarning($"{orig} 已被占用，已自动切换为 Alt+Q");
                return;
            }
        }

        _mainWindow.SetHotkeyWarning($"快捷键 {_settings.HotkeyPreset} 注册失败，可在设置中更换");
    }

    private async Task RefreshAppsAsync()
    {
        if (_isRefreshing)
            return;

        _isRefreshing = true;
        _mainWindow?.UpdateApps(_apps, isIndexing: true);

        try
        {
            var fresh = await Task.Run(() =>
            {
                var discovered = _discovery.DiscoverApps(_settings);
                _discovery.SaveCachedIndex(discovered);
                return discovered;
            });

            _apps = fresh;
            _mainWindow?.UpdateApps(_apps, isIndexing: false);
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private void OpenSettingsWindow()
    {
        if (_mainWindow is null)
            return;

        if (_settingsWindow is not null && _settingsWindow.IsVisible)
        {
            _settingsWindow.Activate();
            return;
        }

        _mainWindow.SetSuppressAutoHide(true);
        _settingsWindow = new SettingsWindow(
            _settings,
            RefreshAppsAsync,
            RegisterConfiguredHotkey,
            () => _mainWindow.PositionWindow(),
            () =>
            {
                _settings.HiddenIds.Clear();
                _settings.Save();
                foreach (var app in _apps)
                    app.IsHidden = false;
                _mainWindow.UpdateApps(_apps, _isRefreshing);
            });

        _settingsWindow.Closed += (_, _) =>
        {
            _settingsWindow = null;
            _mainWindow.SetSuppressAutoHide(false);
        };
        _settingsWindow.Show();
    }

    private void SetupTrayIcon()
    {
        _trayDrawingIcon = CreateTrayIcon();
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("打开应用搜索", null, (_, _) => Dispatcher.BeginInvoke(() => _mainWindow?.ShowAndFocus()));
        menu.Items.Add("刷新应用索引", null, (_, _) => Dispatcher.BeginInvoke(() => _ = RefreshAppsAsync()));
        menu.Items.Add("同步桌面快捷方式到开始菜单", null, (_, _) =>
        {
            _ = Task.Run(() =>
            {
                int count = NativeInterop.SyncDesktopShortcutsToStartMenu();
                Dispatcher.BeginInvoke(() =>
                {
                    _ = RefreshAppsAsync();
                    _trayIcon?.ShowBalloonTip(2500, "AppSpot", $"已同步 {count} 个桌面快捷方式到开始菜单。", Forms.ToolTipIcon.Info);
                });
            });
        });
        menu.Items.Add("设置...", null, (_, _) => Dispatcher.BeginInvoke(OpenSettingsWindow));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出 AppSpot", null, (_, _) => Dispatcher.BeginInvoke(() => Shutdown(0)));

        _trayIcon = new Forms.NotifyIcon
        {
            Icon = _trayDrawingIcon,
            Text = $"AppSpot 智能应用搜索 ({_settings.HotkeyPreset})",
            ContextMenuStrip = menu,
            Visible = true
        };

        _trayIcon.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left)
                Dispatcher.BeginInvoke(() => _mainWindow?.ToggleVisibility());
        };
    }

    private static Drawing.Icon CreateTrayIcon()
    {
        using var bmp = new Drawing.Bitmap(32, 32);
        using (var g = Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Drawing.Color.Transparent);

            using var bgBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(0, 120, 212));
            using var path = new Drawing2D.GraphicsPath();
            int r = 7;
            path.AddArc(1, 1, r * 2, r * 2, 180, 90);
            path.AddArc(31 - r * 2, 1, r * 2, r * 2, 270, 90);
            path.AddArc(31 - r * 2, 31 - r * 2, r * 2, r * 2, 0, 90);
            path.AddArc(1, 31 - r * 2, r * 2, r * 2, 90, 90);
            path.CloseFigure();
            g.FillPath(bgBrush, path);

            using var pen = new Drawing.Pen(Drawing.Color.White, 2.6f)
            {
                StartCap = Drawing2D.LineCap.Round,
                EndCap = Drawing2D.LineCap.Round
            };
            g.DrawEllipse(pen, 8, 8, 12, 12);
            g.DrawLine(pen, 18.5f, 18.5f, 24, 24);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Drawing.Icon.FromHandle(hIcon);
            return (Drawing.Icon)temp.Clone();
        }
        finally
        {
            NativeInterop.DestroyIcon(hIcon);
        }
    }

    private int RunSelfTests()
    {
        var log = new StringBuilder();
        int passed = 0;
        int failed = 0;

        void Assert(bool condition, string name, string detail = "")
        {
            if (condition)
            {
                passed++;
                log.AppendLine($"[PASS] {name}" + (string.IsNullOrEmpty(detail) ? "" : $" — {detail}"));
            }
            else
            {
                failed++;
                log.AppendLine($"[FAIL] {name}" + (string.IsNullOrEmpty(detail) ? "" : $" — {detail}"));
            }
        }

        log.AppendLine("=== AppSpot Self-Test Report ===");
        log.AppendLine($"Time: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        log.AppendLine();

        // 1. Pinyin & Initials
        Assert(PinyinHelper.GetPinyinFull("微信") == "weixin", "PinyinFull(微信)", PinyinHelper.GetPinyinFull("微信"));
        Assert(PinyinHelper.GetPinyinInitials("微信") == "wx", "PinyinInitials(微信)", PinyinHelper.GetPinyinInitials("微信"));
        Assert(PinyinHelper.GetPinyinFull("剪映专业版") == "jianyingzhuanyeban", "PinyinFull(剪映专业版)", PinyinHelper.GetPinyinFull("剪映专业版"));
        Assert(PinyinHelper.GetPinyinInitials("剪映专业版") == "jyzyb", "PinyinInitials(剪映专业版)", PinyinHelper.GetPinyinInitials("剪映专业版"));
        Assert(PinyinHelper.GetPinyinFull("百度网盘") == "baiduwangpan", "PinyinFull(百度网盘)", PinyinHelper.GetPinyinFull("百度网盘"));
        Assert(PinyinHelper.GetPinyinInitials("百度网盘") == "bdwp", "PinyinInitials(百度网盘)", PinyinHelper.GetPinyinInitials("百度网盘"));
        Assert(PinyinHelper.GetPinyinFull("中国移动云盘") == "zhongguoyidongyunpan", "PinyinFull(中国移动云盘)", PinyinHelper.GetPinyinFull("中国移动云盘"));
        Assert(PinyinHelper.GetPinyinInitials("腾讯会议") == "txhy", "PinyinInitials(腾讯会议)", PinyinHelper.GetPinyinInitials("腾讯会议"));
        Assert(PinyinHelper.GetWordInitials("Visual Studio Code") == "vsc", "WordInitials(Visual Studio Code)", PinyinHelper.GetWordInitials("Visual Studio Code"));

        // 2. Fuzzy Search & Typo Tolerance
        var syntheticApps = new List<AppEntry>
        {
            BuildSyntheticApp("微信", "WeChat", ["weixin", "wx"]),
            BuildSyntheticApp("Google Chrome", "chrome", ["谷歌浏览器", "浏览器"]),
            BuildSyntheticApp("Visual Studio Code", "Code", ["vscode", "vsc"]),
            BuildSyntheticApp("剪映专业版", "JianyingPro", ["剪映", "jy"]),
            BuildSyntheticApp("百度网盘", "BaiduNetdisk", ["bdwp", "百度云"]),
            BuildSyntheticApp("计算器", "calc", ["Calculator", "jsq"]),
            BuildSyntheticApp("记事本 (Notepad)", "notepad", ["jsb"])
        };

        void AssertTopMatch(string query, string expectedName)
        {
            var res = FuzzySearchEngine.Search(syntheticApps, query, 5);
            var top = res.FirstOrDefault()?.Name ?? "<none>";
            Assert(top == expectedName, $"Search('{query}') -> '{expectedName}'", $"top='{top}' score={res.FirstOrDefault()?.Score ?? 0}");
        }

        AssertTopMatch("WECHAT", "微信");
        AssertTopMatch("wecaht", "微信");
        AssertTopMatch("wecht", "微信");
        AssertTopMatch("wx", "微信");
        AssertTopMatch("微兴", "微信");
        AssertTopMatch("维信", "微信");
        AssertTopMatch("chorme", "Google Chrome");
        AssertTopMatch("chrme", "Google Chrome");
        AssertTopMatch("谷歌", "Google Chrome");
        AssertTopMatch("vsc", "Visual Studio Code");
        AssertTopMatch("vscdoe", "Visual Studio Code");
        AssertTopMatch("VSCode", "Visual Studio Code");
        AssertTopMatch("jy", "剪映专业版");
        AssertTopMatch("剪印", "剪映专业版");
        AssertTopMatch("bdwp", "百度网盘");
        AssertTopMatch("jsq", "计算器");

        var unrelated = FuzzySearchEngine.Search(syntheticApps, "zzzzqqqqxxxx", 5);
        Assert(unrelated.Count == 0, "Unrelated query returns 0 results", $"count={unrelated.Count}");

        // 3. Anti-Installer / Anti-Junk Filter
        Assert(AppDiscoveryService.IsJunkOrInstaller("WeChatSetup", @"C:\Users\DemoUser\Downloads\WeChatSetup.exe"), "Filter Downloads installer .exe");
        Assert(AppDiscoveryService.IsJunkOrInstaller("Python", @"C:\Users\DemoUser\Downloads\python-3.13.msi"), "Filter Downloads .msi");
        Assert(AppDiscoveryService.IsJunkOrInstaller("卸载示例浏览器", @"C:\Users\DemoUser\AppData\Local\DemoBrowser\uninstall.exe"), "Filter Chinese uninstall");
        Assert(AppDiscoveryService.IsJunkOrInstaller("卸载网盘", @"C:\Apps\CloudDrive\uninst.exe"), "Filter uninst.exe");
        Assert(AppDiscoveryService.IsJunkOrInstaller("Python 3.13 Manuals (64-bit)", @"C:\Python313\Doc\html\index.html"), "Filter Manuals .html");
        Assert(AppDiscoveryService.IsJunkOrInstaller("Nsight Redistributable", @"C:\ProgramData\NVIDIA\setup.exe"), "Filter Redistributable");
        Assert(!AppDiscoveryService.IsJunkOrInstaller("Cursor", "Anysphere.Cursor"), "Allow Cursor AUMID");
        Assert(!AppDiscoveryService.IsJunkOrInstaller("LocalSend", @"C:\Users\DemoUser\AppData\Local\Programs\LocalSend\localsend_app.exe"), "Allow LocalSend");

        // 4. Live Windows 11 Discovery Smoke Test
        var testSettings = new AppSettings();
        var liveApps = _discovery.DiscoverApps(testSettings);
        Assert(liveApps.Count >= 20, "Live Windows 11 app discovery >= 20 apps", $"discovered={liveApps.Count}");

        var downloadsLeaks = liveApps.Where(a => a.LaunchTarget.Contains(@"\Downloads\", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert(downloadsLeaks.Count == 0, "Zero Downloads items in live index", $"leaks={downloadsLeaks.Count}");

        var uninstallLeaks = liveApps.Where(a =>
            a.Name.Contains("卸载", StringComparison.OrdinalIgnoreCase) ||
            System.Text.RegularExpressions.Regex.IsMatch(a.Name, @"\buninstall\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).ToList();
        Assert(uninstallLeaks.Count == 0, "Zero uninstall items in live index", $"leaks={uninstallLeaks.Count}" + (uninstallLeaks.Count > 0 ? $" ({string.Join(", ", uninstallLeaks.Select(x => x.Name))})" : ""));

        log.AppendLine();
        log.AppendLine("Sample live discovered apps (first 20):");
        foreach (var app in liveApps.Take(20))
            log.AppendLine($"  - {app.Name} [{app.SourceTag}] -> {app.LaunchTarget}");

        log.AppendLine();
        log.AppendLine($"Summary: {passed} passed, {failed} failed.");

        var reportText = log.ToString();
        Console.WriteLine(reportText);

        try
        {
            var reportPath = Path.Combine(AppContext.BaseDirectory, "selftest_report.txt");
            File.WriteAllText(reportPath, reportText, Encoding.UTF8);
        }
        catch
        {
            // Ignore write error.
        }

        return failed == 0 ? 0 : 1;
    }

    private static AppEntry BuildSyntheticApp(string name, string exeStem, string[] aliases)
    {
        var entry = new AppEntry
        {
            Id = exeStem.ToLowerInvariant(),
            Name = name,
            ExeStem = exeStem,
            LaunchTarget = $@"C:\Apps\{exeStem}.exe",
            LaunchKind = LaunchKind.Executable
        };
        entry.Aliases.Add(exeStem);
        foreach (var a in aliases)
            entry.Aliases.Add(a);
        AppDiscoveryService.PrecomputeSearchKeys(entry);
        return entry;
    }
}
