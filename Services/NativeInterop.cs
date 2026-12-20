using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using AppSpot.Models;
using Microsoft.Win32;

namespace AppSpot.Services;

public static class NativeInterop
{
    public const int WM_HOTKEY = 0x0312;

    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_NOREPEAT = 0x4000;

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

    private const int DWMWCP_ROUND = 2;
    private const int DWMSBT_MAINWINDOW = 2;      // Mica
    private const int DWMSBT_TRANSIENTWINDOW = 3; // Acrylic

    private const int ATTACH_PARENT_PROCESS = -1;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int dwProcessId);

    [DllImport("gdi32.dll")]
    public static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    public static extern bool DestroyIcon(IntPtr hIcon);

    public static void AttachParentConsoleIfAvailable()
    {
        AttachConsole(ATTACH_PARENT_PROCESS);
    }

    public static bool ApplyWin11WindowStyle(Window window, bool isDark, bool preferAcrylic = true)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
            return false;

        int darkValue = isDark ? 1 : 0;
        _ = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkValue, sizeof(int));

        int cornerPref = DWMWCP_ROUND;
        _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

        int backdrop = preferAcrylic ? DWMSBT_TRANSIENTWINDOW : DWMSBT_MAINWINDOW;
        int hr = DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
        if (hr != 0 && preferAcrylic)
        {
            backdrop = DWMSBT_MAINWINDOW;
            hr = DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
        }

        return hr == 0;
    }

    public static bool IsSystemDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int value)
                return value == 0;
        }
        catch
        {
            // Ignore registry errors.
        }

        return false;
    }

    public static Color GetSystemAccentColor(bool isDark)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (key?.GetValue("AccentColor") is int raw)
            {
                uint u = unchecked((uint)raw);
                byte r = (byte)(u & 0xFF);
                byte g = (byte)((u >> 8) & 0xFF);
                byte b = (byte)((u >> 16) & 0xFF);
                return Color.FromRgb(r, g, b);
            }
        }
        catch
        {
            // Ignore registry errors.
        }

        return isDark ? Color.FromRgb(96, 205, 255) : Color.FromRgb(0, 120, 212);
    }

    public static (uint Modifiers, uint Vk) ParseHotkeyPreset(string preset)
    {
        return preset switch
        {
            "Ctrl+Space" => (MOD_CONTROL | MOD_NOREPEAT, 0x20),
            "Alt+Q" => (MOD_ALT | MOD_NOREPEAT, 0x51),
            "Ctrl+Shift+Space" => (MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, 0x20),
            _ => (MOD_ALT | MOD_NOREPEAT, 0x20)
        };
    }

    public static void SetAutoStart(bool enable, string exePath)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (key is null)
                return;

            if (enable)
                key.SetValue("AppSpot", $"\"{exePath}\"");
            else
                key.DeleteValue("AppSpot", throwOnMissingValue: false);
        }
        catch
        {
            // Ignore registry errors.
        }
    }

    public static bool CreateShortcut(
        string lnkPath,
        string targetPath,
        string? arguments = null,
        string? workingDir = null,
        string? description = null,
        string? iconLocation = null)
    {
        var ok = false;
        RunOnStaThread(() =>
        {
            object? shellObj = null;
            object? shortcutObj = null;
            try
            {
                var dir = Path.GetDirectoryName(lnkPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                var shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType is null)
                    return;

                shellObj = Activator.CreateInstance(shellType);
                if (shellObj is null)
                    return;

                dynamic shell = shellObj;
                shortcutObj = shell.CreateShortcut(lnkPath);
                dynamic shortcut = shortcutObj;
                shortcut.TargetPath = targetPath;
                if (!string.IsNullOrWhiteSpace(arguments))
                    shortcut.Arguments = arguments;
                if (!string.IsNullOrWhiteSpace(workingDir) && Directory.Exists(workingDir))
                    shortcut.WorkingDirectory = workingDir;
                if (!string.IsNullOrWhiteSpace(description))
                    shortcut.Description = description;
                if (!string.IsNullOrWhiteSpace(iconLocation))
                    shortcut.IconLocation = iconLocation;
                shortcut.Save();
                ok = File.Exists(lnkPath);
            }
            catch
            {
                ok = false;
            }
            finally
            {
                if (shortcutObj is not null && Marshal.IsComObject(shortcutObj))
                    Marshal.FinalReleaseComObject(shortcutObj);
                if (shellObj is not null && Marshal.IsComObject(shellObj))
                    Marshal.FinalReleaseComObject(shellObj);
            }
        });
        return ok;
    }

    public static (string TargetPath, string Arguments, string WorkingDirectory, string IconLocation)? ReadShortcut(string lnkPath)
    {
        (string TargetPath, string Arguments, string WorkingDirectory, string IconLocation)? result = null;
        RunOnStaThread(() =>
        {
            object? shellObj = null;
            object? shortcutObj = null;
            try
            {
                var shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType is null)
                    return;

                shellObj = Activator.CreateInstance(shellType);
                if (shellObj is null)
                    return;

                dynamic shell = shellObj;
                shortcutObj = shell.CreateShortcut(lnkPath);
                dynamic shortcut = shortcutObj;

                string target = shortcut.TargetPath ?? string.Empty;
                string args = shortcut.Arguments ?? string.Empty;
                string workDir = shortcut.WorkingDirectory ?? string.Empty;
                string iconLoc = shortcut.IconLocation ?? string.Empty;

                result = (target, args, workDir, iconLoc);
            }
            catch
            {
                result = null;
            }
            finally
            {
                if (shortcutObj is not null && Marshal.IsComObject(shortcutObj))
                    Marshal.FinalReleaseComObject(shortcutObj);
                if (shellObj is not null && Marshal.IsComObject(shellObj))
                    Marshal.FinalReleaseComObject(shellObj);
            }
        });
        return result;
    }

    public static string GetAppStartMenuShortcutPath()
    {
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        return Path.Combine(programs, "AppSpot 智能应用搜索.lnk");
    }

    public static bool EnsureAppStartMenuShortcut(string exePath)
    {
        var lnkPath = GetAppStartMenuShortcutPath();
        return CreateShortcut(
            lnkPath,
            exePath,
            arguments: null,
            workingDir: Path.GetDirectoryName(exePath),
            description: "AppSpot 智能应用搜索（支持拼音、首字母与容错搜索）",
            iconLocation: $"{exePath},0");
    }

    public static string GetSyncedStartMenuFolder()
    {
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        return Path.Combine(programs, "AppSpot 同步应用");
    }

    public static bool SyncAppToStartMenu(AppEntry app)
    {
        var safeName = SanitizeFileName(app.Name);
        if (string.IsNullOrWhiteSpace(safeName))
            return false;

        var destFolder = GetSyncedStartMenuFolder();
        Directory.CreateDirectory(destFolder);
        var destLnk = Path.Combine(destFolder, $"{safeName}.lnk");

        if (app.LaunchKind == LaunchKind.Shortcut && File.Exists(app.LaunchTarget) &&
            app.LaunchTarget.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(app.LaunchTarget, destLnk, overwrite: true);
            return File.Exists(destLnk);
        }

        if (app.LaunchKind == LaunchKind.AppsFolderAumid)
        {
            var explorerPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            return CreateShortcut(
                destLnk,
                explorerPath,
                arguments: $"shell:AppsFolder\\{app.LaunchTarget}",
                workingDir: null,
                description: app.Name,
                iconLocation: File.Exists(app.IconSourcePath) ? $"{app.IconSourcePath},0" : null);
        }

        return CreateShortcut(
            destLnk,
            app.LaunchTarget,
            arguments: string.IsNullOrWhiteSpace(app.Arguments) ? null : app.Arguments,
            workingDir: string.IsNullOrWhiteSpace(app.WorkingDirectory)
                ? Path.GetDirectoryName(app.LaunchTarget)
                : app.WorkingDirectory,
            description: app.Name,
            iconLocation: File.Exists(app.IconSourcePath) ? $"{app.IconSourcePath},0" : null);
    }

    public static int SyncDesktopShortcutsToStartMenu()
    {
        var destFolder = GetSyncedStartMenuFolder();
        Directory.CreateDirectory(destFolder);
        int syncedCount = 0;

        var desktopFolders = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
        };

        foreach (var desktop in desktopFolders.Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(desktop, "*.lnk", SearchOption.TopDirectoryOnly);
            }
            catch
            {
                continue;
            }

            foreach (var lnk in files)
            {
                var name = Path.GetFileNameWithoutExtension(lnk);
                var info = ReadShortcut(lnk);
                var target = info?.TargetPath ?? string.Empty;

                if (AppDiscoveryService.IsJunkOrInstaller(name, string.IsNullOrWhiteSpace(target) ? lnk : target))
                    continue;

                if (!string.IsNullOrWhiteSpace(target) && !File.Exists(target) && !Directory.Exists(target))
                    continue;

                var dest = Path.Combine(destFolder, Path.GetFileName(lnk));
                try
                {
                    File.Copy(lnk, dest, overwrite: true);
                    syncedCount++;
                }
                catch
                {
                    // Skip locked/unreadable files.
                }
            }
        }

        return syncedCount;
    }

    public static void RunOnStaThread(Action action)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            action();
            return;
        }

        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        thread.Join();

        if (captured is not null)
            throw captured;
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        return new string(chars).Trim();
    }
}
