using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using AppSpot.Models;
using AppSpot.Services;
using Forms = System.Windows.Forms;

namespace AppSpot;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<AppEntry> _results = [];
    private IReadOnlyList<AppEntry> _allApps = [];
    private AppSettings _settings;
    private bool _suppressAutoHide;
    private bool _isIndexing;
    private string _hotkeyWarning = string.Empty;

    private readonly Func<Task> _refreshAction;
    private readonly Action _openSettingsAction;

    public MainWindow(AppSettings settings, Func<Task> refreshAction, Action openSettingsAction)
    {
        InitializeComponent();
        _settings = settings;
        _refreshAction = refreshAction;
        _openSettingsAction = openSettingsAction;

        ResultsList.ItemsSource = _results;
        ApplyTheme();
        UpdatePositionToggleLabel();
    }

    public void EnsureHandleCreatedForHotkeys(HwndSourceHook hook)
    {
        var helper = new WindowInteropHelper(this);
        var hwnd = helper.EnsureHandle();
        HwndSource.FromHwnd(hwnd)?.AddHook(hook);
    }

    public void SetSuppressAutoHide(bool suppress) => _suppressAutoHide = suppress;

    public void SetHotkeyWarning(string warning)
    {
        _hotkeyWarning = warning;
        UpdateStatusBar();
    }

    public void UpdateApps(IReadOnlyList<AppEntry> apps, bool isIndexing)
    {
        _allApps = apps;
        _isIndexing = isIndexing;
        RefreshSearchResults();
        UpdateStatusBar();
    }

    public void ApplyTheme()
    {
        bool isDark = NativeInterop.IsSystemDarkTheme();
        var accent = NativeInterop.GetSystemAccentColor(isDark);

        bool backdropApplied = false;
        if (new WindowInteropHelper(this).Handle != IntPtr.Zero)
            backdropApplied = NativeInterop.ApplyWin11WindowStyle(this, isDark, preferAcrylic: true);

        if (isDark)
        {
            Resources["CardSurfaceBrush"] = new SolidColorBrush(backdropApplied
                ? Color.FromArgb(204, 30, 30, 32)
                : Color.FromRgb(32, 32, 34));
            Resources["CardBorderBrush"] = new SolidColorBrush(Color.FromArgb(48, 255, 255, 255));
            Resources["SearchBgBrush"] = new SolidColorBrush(Color.FromArgb(140, 46, 46, 50));
            Resources["PrimaryTextBrush"] = new SolidColorBrush(Color.FromRgb(245, 245, 245));
            Resources["SecondaryTextBrush"] = new SolidColorBrush(Color.FromRgb(176, 180, 188));
            Resources["HoverBgBrush"] = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255));
            Resources["SelectedBgBrush"] = new SolidColorBrush(Color.FromArgb(46, accent.R, accent.G, accent.B));
            Resources["AccentBrush"] = new SolidColorBrush(accent);
            Resources["BadgeBgBrush"] = new SolidColorBrush(Color.FromArgb(40, accent.R, accent.G, accent.B));
            Resources["BadgeFgBrush"] = new SolidColorBrush(Color.FromRgb(138, 214, 255));
            Resources["DividerBrush"] = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));
            Resources["FooterBgBrush"] = new SolidColorBrush(Color.FromArgb(95, 24, 24, 26));
        }
        else
        {
            Resources["CardSurfaceBrush"] = new SolidColorBrush(backdropApplied
                ? Color.FromArgb(212, 248, 250, 252)
                : Color.FromRgb(248, 250, 252));
            Resources["CardBorderBrush"] = new SolidColorBrush(Color.FromArgb(38, 0, 0, 0));
            Resources["SearchBgBrush"] = new SolidColorBrush(Color.FromArgb(185, 255, 255, 255));
            Resources["PrimaryTextBrush"] = new SolidColorBrush(Color.FromRgb(26, 26, 28));
            Resources["SecondaryTextBrush"] = new SolidColorBrush(Color.FromRgb(99, 104, 113));
            Resources["HoverBgBrush"] = new SolidColorBrush(Color.FromArgb(16, 0, 0, 0));
            Resources["SelectedBgBrush"] = new SolidColorBrush(Color.FromArgb(30, accent.R, accent.G, accent.B));
            Resources["AccentBrush"] = new SolidColorBrush(accent);
            Resources["BadgeBgBrush"] = new SolidColorBrush(Color.FromArgb(24, accent.R, accent.G, accent.B));
            Resources["BadgeFgBrush"] = new SolidColorBrush(accent);
            Resources["DividerBrush"] = new SolidColorBrush(Color.FromArgb(24, 0, 0, 0));
            Resources["FooterBgBrush"] = new SolidColorBrush(Color.FromArgb(110, 255, 255, 255));
        }
    }

    public void ShowAndFocus()
    {
        ApplyTheme();
        UpdatePositionToggleLabel();
        RefreshSearchResults();
        PositionWindow();

        if (!IsVisible)
            Show();

        Activate();
        Topmost = true;

        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            Keyboard.Focus(SearchBox);
        });
    }

    public void ToggleVisibility()
    {
        if (IsVisible && IsActive)
            HideLauncher();
        else
            ShowAndFocus();
    }

    public void HideLauncher()
    {
        if (IsVisible)
            Hide();
    }

    public void PositionWindow()
    {
        // Use the screen containing the mouse cursor
        var cursorPos = Forms.Control.MousePosition;
        var screen = Forms.Screen.FromPoint(cursorPos);
        var wa = screen.WorkingArea;

        // Convert physical pixels to WPF DIPs
        var source = PresentationSource.FromVisual(this);
        double dpiX = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1.0;
        double dpiY = source?.CompositionTarget?.TransformFromDevice.M22 ?? 1.0;

        double waLeft = wa.Left * dpiX;
        double waTop = wa.Top * dpiY;
        double waWidth = wa.Width * dpiX;
        double waHeight = wa.Height * dpiY;

        Left = waLeft + (waWidth - Width) / 2.0;

        if (_settings.PositionMode == "NearStartMenu")
        {
            UpdateLayout();
            double actualH = ActualHeight > 0 ? ActualHeight : 440;
            Top = Math.Max(waTop + 16, waTop + waHeight - actualH - 14);
        }
        else
        {
            Top = waTop + Math.Max(48, waHeight * 0.16);
        }
    }

    private void RefreshSearchResults()
    {
        var query = SearchBox.Text;
        PlaceholderText.Visibility = string.IsNullOrEmpty(query) ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.Visibility = string.IsNullOrEmpty(query) ? Visibility.Collapsed : Visibility.Visible;

        var matched = FuzzySearchEngine.Search(_allApps, query, maxResults: 12);

        _results.Clear();
        foreach (var item in matched)
        {
            IconService.PopulateIconAsync(item);
            _results.Add(item);
        }

        if (_results.Count > 0)
        {
            ResultsList.Visibility = Visibility.Visible;
            EmptyStatePanel.Visibility = Visibility.Collapsed;
            ResultsList.SelectedIndex = 0;
            ResultsList.ScrollIntoView(_results[0]);
        }
        else
        {
            ResultsList.Visibility = Visibility.Collapsed;
            EmptyStatePanel.Visibility = Visibility.Visible;
        }

        if (IsVisible && _settings.PositionMode == "NearStartMenu")
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, PositionWindow);
        }
    }

    private void UpdateStatusBar()
    {
        int visibleCount = _allApps.Count(a => !a.IsHidden);
        var status = _isIndexing
            ? $"已加载 {visibleCount} 个应用，后台更新索引中..."
            : $"已索引 {visibleCount} 个应用（已过滤安装包/卸载程序） · 快捷键 {_settings.HotkeyPreset}";

        if (!string.IsNullOrWhiteSpace(_hotkeyWarning))
            status = $"{_hotkeyWarning} · {status}";

        StatusText.Text = status;
    }

    private void UpdatePositionToggleLabel()
    {
        PositionToggleText.Text = _settings.PositionMode == "NearStartMenu"
            ? "位置: 贴近开始菜单"
            : "位置: 居中";
    }

    private void LaunchSelected(bool runAsAdmin = false)
    {
        if (ResultsList.SelectedItem is not AppEntry entry)
            return;

        HideLauncher();
        bool ok = AppLauncherService.Launch(entry, _settings, runAsAdmin);
        if (!ok)
        {
            MessageBox.Show($"无法启动 \"{entry.Name}\"。\n目标: {entry.LaunchTarget}",
                "AppSpot", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        RefreshSearchResults();
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        SearchBox.Focus();
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        _openSettingsAction();
    }

    private void PositionToggleButton_Click(object sender, RoutedEventArgs e)
    {
        _settings.PositionMode = _settings.PositionMode == "NearStartMenu" ? "Center" : "NearStartMenu";
        _settings.Save();
        UpdatePositionToggleLabel();
        PositionWindow();
        SearchBox.Focus();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (!string.IsNullOrEmpty(SearchBox.Text))
            {
                SearchBox.Clear();
                e.Handled = true;
            }
            else
            {
                HideLauncher();
                e.Handled = true;
            }
            return;
        }

        if (e.Key == Key.Down)
        {
            if (_results.Count > 0)
            {
                int next = ResultsList.SelectedIndex < _results.Count - 1 ? ResultsList.SelectedIndex + 1 : 0;
                ResultsList.SelectedIndex = next;
                ResultsList.ScrollIntoView(_results[next]);
            }
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Up)
        {
            if (_results.Count > 0)
            {
                int prev = ResultsList.SelectedIndex > 0 ? ResultsList.SelectedIndex - 1 : _results.Count - 1;
                ResultsList.SelectedIndex = prev;
                ResultsList.ScrollIntoView(_results[prev]);
            }
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter)
        {
            bool runAsAdmin = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
            LaunchSelected(runAsAdmin);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F5)
        {
            _ = _refreshAction();
            e.Handled = true;
        }
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        if (_suppressAutoHide)
            return;

        HideLauncher();
    }

    private void ResultsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && ResultsList.SelectedItem is AppEntry)
            LaunchSelected();
    }

    private void ResultsList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(ResultsList, e.OriginalSource as DependencyObject) is ListBoxItem item &&
            item.DataContext is AppEntry entry)
        {
            ResultsList.SelectedItem = entry;
            LaunchSelected();
        }
    }

    private void ResultsList_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        _suppressAutoHide = true;
        if (ResultsList.SelectedItem is AppEntry entry)
        {
            MenuPinItem.Header = entry.IsPinned ? "取消顶部固定" : "固定到顶部";
        }
        else
        {
            e.Handled = true;
            _suppressAutoHide = false;
        }
    }

    private void ResultsList_ContextMenuClosing(object sender, ContextMenuEventArgs e)
    {
        _suppressAutoHide = false;
    }

    private void MenuOpen_Click(object sender, RoutedEventArgs e) => LaunchSelected(runAsAdmin: false);

    private void MenuRunAdmin_Click(object sender, RoutedEventArgs e) => LaunchSelected(runAsAdmin: true);

    private void MenuOpenLocation_Click(object sender, RoutedEventArgs e)
    {
        if (ResultsList.SelectedItem is AppEntry entry)
            AppLauncherService.OpenFileLocation(entry);
    }

    private void MenuTogglePin_Click(object sender, RoutedEventArgs e)
    {
        if (ResultsList.SelectedItem is not AppEntry entry)
            return;

        entry.IsPinned = !entry.IsPinned;
        if (entry.IsPinned)
            _settings.PinnedIds.Add(entry.Id);
        else
            _settings.PinnedIds.Remove(entry.Id);

        _settings.Save();
        RefreshSearchResults();
    }

    private void MenuSyncStartMenu_Click(object sender, RoutedEventArgs e)
    {
        if (ResultsList.SelectedItem is not AppEntry entry)
            return;

        bool ok = NativeInterop.SyncAppToStartMenu(entry);
        StatusText.Text = ok
            ? $"已将 \"{entry.Name}\" 同步到开始菜单（AppSpot 同步应用）"
            : $"同步 \"{entry.Name}\" 到开始菜单失败";
    }

    private void MenuHide_Click(object sender, RoutedEventArgs e)
    {
        if (ResultsList.SelectedItem is not AppEntry entry)
            return;

        entry.IsHidden = true;
        _settings.HiddenIds.Add(entry.Id);
        _settings.Save();
        RefreshSearchResults();
        UpdateStatusBar();
    }
}
