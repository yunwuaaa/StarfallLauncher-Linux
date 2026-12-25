using Avalonia.Controls;
using Avalonia.Interactivity;
using QuartzLauncher.Desktop.Services;
using QuartzLauncher.Models;
using QuartzLauncher.Platform;
using QuartzLauncher.Services;

namespace QuartzLauncher.Desktop.Views;

/// <summary>
/// 设置页。
///
/// 对应 WPF 版 SettingsPage(231 行 XAML + 800 行代码)。
/// 原版还有 6 套 UI 风格、壁纸轮播、键位方案、账号体系、更新源切换；
/// 这里保留跨平台必需的部分：Java 选择、内存、并发、玩家名、主题。
/// </summary>
public partial class SettingsPage : UserControl
{
    private List<JavaInfo> _detected = new();

    public SettingsPage()
    {
        InitializeComponent();
        Reload();
    }

    public void Reload()
    {
        var data = LauncherHost.Settings.Data;

        PlayerNameBox.Text = data.PlayerName;
        JavaPathBox.Text = data.JavaPath;
        AutoJavaCheck.IsChecked = data.AutoSelectJava;
        AutoMemoryCheck.IsChecked = data.AutoMemory;
        MemoryBox.Text = Math.Clamp(data.MemoryMb, 512, 131072).ToString();
        WorkersBox.Text = Math.Clamp(data.DownloadWorkers, 1, 256).ToString();

        VersionValue.Text = UpdateService.DisplayVersion;
        DataDirValue.Text = LauncherHost.Paths.Root;
        GameDirValue.Text = LauncherHost.Paths.MinecraftDir;
        RecommendedValue.Text = $"{MemoryAdvisor.GetRecommendedMemory()} MB（物理内存 {MemoryAdvisor.GetTotalPhysicalMemoryMb()} MB）";
        SaveStatus.Text = "";

        RefreshAccount();
        _ = ScanJavaAsync();
        _ = RefreshEnvironmentAsync();
    }

    /// <summary>滚到底：截图工具要看「署名与许可」那块（截图只截视口）。</summary>
    internal void ScrollToEnd() => SettingsScroll.ScrollToEnd();

    /// <summary>滚到指定位置，给截图工具取中间段落用。</summary>
    internal void ScrollTo(double y) => SettingsScroll.Offset = new Avalonia.Vector(0, y);

    /// <summary>本轮扫描是否已落地（截图/自动化工具用）。</summary>
    internal bool JavaScanDone { get; private set; }

    private async Task ScanJavaAsync()
    {
        JavaScanDone = false;

        // 已经有上次的结果就别再闪一下「正在检测」，静默后台刷新即可
        if (_detected.Count == 0)
        {
            JavaCombo.ItemsSource = new[] { "正在检测…" };
            JavaCombo.SelectedIndex = 0;
        }

        try
        {
            _detected = await Task.Run(JavaService.DetectAll);

            var labels = _detected
                .Select(j => $"Java {j.MajorVersion}  ·  {j.Path}")
                .ToList();

            if (labels.Count == 0)
            {
                JavaCombo.ItemsSource = new[] { "没有检测到 Java，请手动指定路径" };
                JavaCombo.SelectedIndex = 0;
                return;
            }

            JavaCombo.ItemsSource = labels;

            // 优先选中设置里记录的那个
            var current = _detected.FindIndex(j =>
                string.Equals(j.Path, LauncherHost.Settings.Data.JavaPath, StringComparison.Ordinal));
            if (current >= 0)
            {
                JavaCombo.SelectedIndex = current;
            }
            else
            {
                // 没指定过就用最新的那个：Minecraft 新版对 Java 有硬性下限，选低版本必失败
                var best = _detected
                    .Select((java, index) => (java, index))
                    .OrderByDescending(x => x.java.MajorVersion)
                    .First()
                    .index;
                JavaCombo.SelectedIndex = best;
            }
        }
        finally
        {
            JavaScanDone = true;
        }
    }

    // ------------------------------------------------------------------ 账号

    /// <summary>
    /// 账号卡：移植版只跑离线模式。
    /// 正版登录要 Microsoft 应用注册（client_id / 重定向白名单），没批下来之前不能对外提供入口——
    /// 留一个点了必然失败的按钮，比不提供更糟。
    /// </summary>
    private void RefreshAccount()
    {
        var data = LauncherHost.Settings.Data;
        var name = string.IsNullOrWhiteSpace(data.PlayerName) ? "Steve" : data.PlayerName;
        AccountSummary.Text = $"离线模式：{name}";
    }

    private async void RescanJava_Click(object? sender, RoutedEventArgs e) => await ScanJavaAsync();

    // ------------------------------------------------------------------ 运行环境

    private DependencyReport? _envReport;

    /// <summary>
    /// 检查系统库。放在设置页常驻显示，首启弹窗关掉之后用户还能在这里找到入口。
    /// 检测要跑 ldconfig / fc-match，几百毫秒，必须离开 UI 线程。
    /// </summary>
    private async Task RefreshEnvironmentAsync()
    {
        EnvSummary.Text = "正在检查…";
        EnvDetail.Text = "";
        EnvStatus.Text = "";
        EnvCommand.IsVisible = false;
        EnvFixButton.IsVisible = false;

        DependencyReport report;
        try
        {
            report = await Task.Run(SystemDependencies.Check);
        }
        catch (Exception ex)
        {
            EnvSummary.Text = "检查失败：" + ex.Message;
            return;
        }

        _envReport = report;

        if (!report.HasMissing)
        {
            EnvSummary.Text = $"全部就绪（{report.Items.Count} 项检查通过）";
            return;
        }

        var forLauncher = report.MissingForLauncher;
        var forGame = report.MissingForGame;

        if (forLauncher.Count > 0)
        {
            EnvSummary.Text = $"缺少 {forLauncher.Count} 项，启动器无法正常运行："
                              + string.Join("、", forLauncher.Select(m => m.DisplayName));
            EnvDetail.Text = "这些库启动器界面本身就要用。";
        }
        else
        {
            EnvSummary.Text = $"启动器可以正常运行；进游戏还缺 {forGame.Count} 项："
                              + string.Join("、", forGame.Select(m => m.DisplayName));
            EnvDetail.Text = "这些是 Minecraft 客户端才加载的库，缺了游戏会崩在图形或音频初始化。";
        }

        var manager = SystemDependencies.DetectPackageManager();
        var packages = report.MissingPackages(manager);

        if (packages.Count == 0)
        {
            EnvDetail.Text += " 未能识别你的发行版，请用系统包管理器手动安装。";
            return;
        }

        EnvCommand.Text = SystemDependencies.BuildInstallCommand(manager, packages);
        EnvCommand.IsVisible = true;
        EnvFixButton.IsVisible = true;
        EnvFixButton.IsEnabled = true;
    }

    private async void RecheckEnv_Click(object? sender, RoutedEventArgs e)
        => await RefreshEnvironmentAsync();

    private async void FixEnv_Click(object? sender, RoutedEventArgs e)
    {
        var report = _envReport;
        if (report == null) return;

        var manager = SystemDependencies.DetectPackageManager();
        var packages = report.MissingPackages(manager);
        if (packages.Count == 0) return;

        EnvFixButton.IsEnabled = false;
        EnvRecheckButton.IsEnabled = false;
        EnvStatus.Text = "正在安装，可能弹出系统授权框…";

        var result = await SystemDependencies.InstallAsync(manager, packages, line =>
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            var text = line.Length > 140 ? line[..140] + "…" : line;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => EnvStatus.Text = text);
        });

        EnvFixButton.IsEnabled = true;
        EnvRecheckButton.IsEnabled = true;

        if (result.Success)
        {
            EnvStatus.Text = "安装完成，正在重新检查…";
            await RefreshEnvironmentAsync();
        }
        else
        {
            EnvStatus.Text = "未能自动安装：" + result.Message + "。可以复制上面的命令到终端手动执行。";
        }
    }

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        var data = LauncherHost.Settings.Data;

        data.PlayerName = string.IsNullOrWhiteSpace(PlayerNameBox.Text) ? "Steve" : PlayerNameBox.Text.Trim();
        data.JavaPath = JavaPathBox.Text?.Trim() ?? "";
        data.AutoSelectJava = AutoJavaCheck.IsChecked == true;
        data.AutoMemory = AutoMemoryCheck.IsChecked == true;
        data.MemoryMb = Math.Clamp(ParseInt(MemoryBox.Text, 4096), 512, 131072);
        data.DownloadWorkers = Math.Clamp(ParseInt(WorkersBox.Text, 64), 1, 256);

        // 自动选择时，把下拉框里选中的那个写进配置，避免「显示 Java 21、实际用 Java 11」
        if (string.IsNullOrWhiteSpace(data.JavaPath) && JavaCombo.SelectedIndex >= 0
            && JavaCombo.SelectedIndex < _detected.Count)
        {
            data.JavaPath = _detected[JavaCombo.SelectedIndex].Path;
        }

        LauncherHost.Settings.Save();
        SaveStatus.Text = "已保存 · " + DateTime.Now.ToString("HH:mm:ss");
    }

    /// <summary>文本框读整数：留空或写了非法内容就用兜底值，不让保存流程因为输入炸掉。</summary>
    private static int ParseInt(string? text, int fallback)
        => int.TryParse((text ?? "").Trim(), out var value) ? value : fallback;

    private void LightTheme_Click(object? sender, RoutedEventArgs e) => SwitchTheme(false);

    private void DarkTheme_Click(object? sender, RoutedEventArgs e) => SwitchTheme(true);

    private static void SwitchTheme(bool dark)
    {
        ThemeService.Apply(dark);
        var data = LauncherHost.Settings.Data;
        data.ThemeMode = dark ? "dark" : "light";
        LauncherHost.Settings.Save();
    }

    private void OpenDataDir_Click(object? sender, RoutedEventArgs e)
        => SystemIntegration.OpenFolder(LauncherHost.Paths.Root);

    private void OpenLogDir_Click(object? sender, RoutedEventArgs e)
    {
        var dir = Path.Combine(LauncherHost.Paths.Root, "logs");
        Directory.CreateDirectory(dir);
        SystemIntegration.OpenFolder(dir);
    }
}
