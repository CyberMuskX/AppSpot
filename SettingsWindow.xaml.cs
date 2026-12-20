using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using AppSpot.Models;
using AppSpot.Services;
using Forms = System.Windows.Forms;

namespace AppSpot;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Func<Task> _refreshAction;
    private readonly Action _rebindHotkeyAction;
    private readonly Action _repositionAction;
    private readonly Action _restoreHiddenAction;
    private bool _initializing = true;

    public SettingsWindow(
        AppSettings settings,
        Func<Task> refreshAction,
        Action rebindHotkeyAction,
        Action repositionAction,
        Action restoreHiddenAction)
    {
        InitializeComponent();
        _settings = settings;
        _refreshAction = refreshAction;
        _rebindHotkeyAction = rebindHotkeyAction;
        _repositionAction = repositionAction;
        _restoreHiddenAction = restoreHiddenAction;

        LoadState();
        SourceInitialized += (_, _) => ApplyTheme();
        _initializing = false;
    }

    private void ApplyTheme()
    {
        bool isDark = NativeInterop.IsSystemDarkTheme();
        NativeInterop.ApplyWin11WindowStyle(this, isDark, preferAcrylic: false);

        if (isDark)
        {
            Resources["WinBg"] = new SolidColorBrush(Color.FromRgb(28, 28, 30));
            Resources["CardBg"] = new SolidColorBrush(Color.FromRgb(40, 40, 44));
            Resources["CardBorder"] = new SolidColorBrush(Color.FromRgb(64, 64, 70));
            Resources["TextPrimary"] = new SolidColorBrush(Color.FromRgb(245, 245, 245));
            Resources["TextMuted"] = new SolidColorBrush(Color.FromRgb(176, 180, 188));
        }
        else
        {
            Resources["WinBg"] = new SolidColorBrush(Color.FromRgb(245, 247, 250));
            Resources["CardBg"] = new SolidColorBrush(Color.FromRgb(255, 255, 255));
            Resources["CardBorder"] = new SolidColorBrush(Color.FromRgb(226, 230, 237));
            Resources["TextPrimary"] = new SolidColorBrush(Color.FromRgb(26, 26, 26));
            Resources["TextMuted"] = new SolidColorBrush(Color.FromRgb(99, 104, 113));
        }
    }

    private void LoadState()
    {
        foreach (ComboBoxItem item in HotkeyCombo.Items)
        {
            if (Equals(item.Tag, _settings.HotkeyPreset))
            {
                HotkeyCombo.SelectedItem = item;
                break;
            }
        }
        if (HotkeyCombo.SelectedItem is null)
            HotkeyCombo.SelectedIndex = 0;

        foreach (ComboBoxItem item in PositionCombo.Items)
        {
            if (Equals(item.Tag, _settings.PositionMode))
            {
                PositionCombo.SelectedItem = item;
                break;
            }
        }
        if (PositionCombo.SelectedItem is null)
            PositionCombo.SelectedIndex = 0;

        AutoStartCheck.IsChecked = _settings.AutoStartWithWindows;

        FoldersList.Items.Clear();
        foreach (var dir in _settings.CustomFolders)
            FoldersList.Items.Add(dir);
    }

    private void HotkeyCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing)
            return;

        if (HotkeyCombo.SelectedItem is ComboBoxItem item && item.Tag is string preset)
        {
            _settings.HotkeyPreset = preset;
            _settings.Save();
            _rebindHotkeyAction();
            FeedbackText.Text = $"已更新快捷键为 {preset}。";
        }
    }

    private void PositionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing)
            return;

        if (PositionCombo.SelectedItem is ComboBoxItem item && item.Tag is string mode)
        {
            _settings.PositionMode = mode;
            _settings.Save();
            _repositionAction();
            FeedbackText.Text = mode == "NearStartMenu" ? "已切换为贴近开始菜单位置。" : "已切换为屏幕中上方位置。";
        }
    }

    private void AutoStartCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializing)
            return;

        bool enable = AutoStartCheck.IsChecked == true;
        _settings.AutoStartWithWindows = enable;
        _settings.Save();

        var exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
        if (!string.IsNullOrEmpty(exePath))
            NativeInterop.SetAutoStart(enable, exePath);

        FeedbackText.Text = enable ? "已开启开机自动启动。" : "已关闭开机自动启动。";
    }

    private void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = "选择包含应用或绿色软件的文件夹",
            UseDescriptionForTitle = true
        };

        if (dialog.ShowDialog() == Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
        {
            if (!_settings.CustomFolders.Contains(dialog.SelectedPath, StringComparer.OrdinalIgnoreCase))
            {
                _settings.CustomFolders.Add(dialog.SelectedPath);
                _settings.Save();
                FoldersList.Items.Add(dialog.SelectedPath);
                _ = _refreshAction();
                FeedbackText.Text = $"已添加目录并刷新索引：{dialog.SelectedPath}";
            }
        }
    }

    private void RemoveFolder_Click(object sender, RoutedEventArgs e)
    {
        if (FoldersList.SelectedItem is not string path)
            return;

        _settings.CustomFolders.RemoveAll(p => p.Equals(path, StringComparison.OrdinalIgnoreCase));
        _settings.Save();
        FoldersList.Items.Remove(path);
        _ = _refreshAction();
        FeedbackText.Text = $"已移除目录并刷新索引：{path}";
    }

    private async void RefreshIndex_Click(object sender, RoutedEventArgs e)
    {
        FeedbackText.Text = "正在重新扫描应用列表...";
        await _refreshAction();
        FeedbackText.Text = "应用索引已刷新完成。";
    }

    private void CreateAppShortcut_Click(object sender, RoutedEventArgs e)
    {
        var exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
        if (string.IsNullOrEmpty(exePath))
            return;

        bool ok = NativeInterop.EnsureAppStartMenuShortcut(exePath);
        FeedbackText.Text = ok
            ? $"已在开始菜单创建快捷方式：{NativeInterop.GetAppStartMenuShortcutPath()}"
            : "创建开始菜单快捷方式失败。";
    }

    private async void SyncDesktop_Click(object sender, RoutedEventArgs e)
    {
        int count = await Task.Run(NativeInterop.SyncDesktopShortcutsToStartMenu);
        await _refreshAction();
        FeedbackText.Text = $"已将 {count} 个桌面应用快捷方式同步到开始菜单（不会删除桌面原文件），您现在可以放心清理桌面图标。";
    }

    private void RestoreHidden_Click(object sender, RoutedEventArgs e)
    {
        _restoreHiddenAction();
        FeedbackText.Text = "已恢复所有之前隐藏的应用条目。";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
