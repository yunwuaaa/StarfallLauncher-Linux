using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using QuartzLauncher.Desktop.Services;
using QuartzLauncher.Platform;
using QuartzLauncher.Services;

namespace QuartzLauncher.Desktop.Views;

/// <summary>
/// 主窗口。
///
/// 和 WPF 版的结构对应关系：
///   MainWindow.xaml(33KB) + MainWindow.xaml.cs(95KB)  → 本文件 + 四个页面
///   WPF 那 95KB 代码里大半是页面切换动画、壁纸、单实例、DWM 特效，属于附加层，本次不搬。
///
/// 关于窗口装饰：这里默认使用**系统原生标题栏**。
/// 移植时特意没有沿用自绘无边框方案——Linux 上的窗口管理器（GNOME / KDE / i3 / sway）行为差异很大，
/// 自绘标题栏会丢掉平铺、阴影、HiDPI 缩放、快捷键贴边这些原生体验。
/// 如果确实想自绘，把 SystemDecorations 改成 None 并打开 ChromePanel 即可，事件已经接好。
/// </summary>
public partial class MainWindow : Window
{
    private readonly HomePage _homePage = new();
    private readonly VersionsPage _versionsPage = new();
    private readonly DownloadsPage _downloadsPage = new();
    private readonly SettingsPage _settingsPage = new();

    /// <summary>给截图/自动化工具用的页面句柄，正式界面不走这里。</summary>
    internal SettingsPage SettingsView => _settingsPage;

    private string _currentPage = "home";

    public MainWindow()
    {
        InitializeComponent();

        VersionText.Text = UpdateService.DisplayVersion;
        UpdateThemeButtonText();
        ThemeService.ThemeChanged += _ => UpdateThemeButtonText();

        // 原生标题栏：隐藏自绘按钮区；页面标题栏只承担「当前位置」提示
        ChromePanel.IsVisible = false;

        PageHost.Content = _homePage;

        DownloadManager.Instance.Tasks.CollectionChanged += OnDownloadTasksChanged;
        Closed += (_, _) =>
        {
            DownloadManager.Instance.Tasks.CollectionChanged -= OnDownloadTasksChanged;
            _downloadsPage.Dispose();
        };
    }

    // ------------------------------------------------------------------ 导航

    private void Nav_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string target } || target == _currentPage) return;
        Navigate(target);
    }

    public void Navigate(string target)
    {
        _currentPage = target;
        PageHost.Content = target switch
        {
            "versions" => _versionsPage,
            "downloads" => _downloadsPage,
            "settings" => _settingsPage,
            _ => _homePage
        };

        PageTitle.Text = target switch
        {
            "versions" => "版本管理",
            "downloads" => "下载中心",
            "settings" => "设置",
            _ => "首页"
        };

        SetActive(NavHome, target == "home");
        SetActive(NavVersions, target == "versions");
        SetActive(NavDownloads, target == "downloads");
        SetActive(NavSettings, target == "settings");

        // 切到版本页时刷新列表，避免看到安装前的旧数据
        if (target == "versions") _ = _versionsPage.RefreshAsync();
        if (target == "settings") _settingsPage.Reload();
    }

    private static void SetActive(Button button, bool active)
    {
        if (active) button.Classes.Add("active");
        else button.Classes.Remove("active");
    }

    // ------------------------------------------------------------------ 下载徽标

    private void OnDownloadTasksChanged(object? sender, NotifyCollectionChangedEventArgs e) => UpdateBadge();

    private void UpdateBadge()
    {
        var active = DownloadManager.Instance.Tasks.Count(t =>
            t.Status is Models.DownloadTaskStatus.Queued or Models.DownloadTaskStatus.Downloading);

        DownloadBadge.IsVisible = active > 0;
        DownloadBadgeText.Text = active.ToString();
    }

    // ------------------------------------------------------------------ 主题

    private void Theme_Click(object? sender, RoutedEventArgs e)
    {
        ThemeService.Toggle();
        UpdateThemeButtonText();
    }

    private void UpdateThemeButtonText()
        => ThemeButtonText.Text = ThemeService.IsDark ? "切换到浅色" : "切换到深色";

    // ------------------------------------------------------------------ 窗口控制
    // 默认走原生标题栏，这四个处理器留作自绘窗口时的入口。

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void Minimize_Click(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object? sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
}
