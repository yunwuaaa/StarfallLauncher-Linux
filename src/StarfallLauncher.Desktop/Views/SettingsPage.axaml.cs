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

    private bool _suppressAccountSwitch;
    private CancellationTokenSource? _loginCts;

    private void RefreshAccount()
    {
        var data = LauncherHost.Settings.Data;
        var accounts = MicrosoftAuthService.GetAccounts();
        var online = data.AuthMode == AuthModes.Microsoft && !string.IsNullOrEmpty(data.AuthUuid);

        AccountSummary.Text = online
            ? $"正版已登录：{data.AuthPlayerName}　UUID {data.AuthUuid}"
            : $"离线模式：{data.PlayerName}　（离线登录无法进入开启了正版验证的服务器）";

        LogoutButton.IsVisible = online;
        MicrosoftLoginButton.Content = online ? "换个账号登录" : "使用 Microsoft 账号登录";

        // 多账号时才需要下拉框；只有一个账号时直接用
        _suppressAccountSwitch = true;
        try
        {
            if (accounts.Count > 1)
            {
                AccountCombo.ItemsSource = accounts
                    .Select(a => a.PlayerName + (a.Id == data.ActiveMicrosoftAccountId ? "　（当前）" : ""))
                    .ToList();
                var current = 0;
                for (var i = 0; i < accounts.Count; i++)
                {
                    if (accounts[i].Id != data.ActiveMicrosoftAccountId) continue;
                    current = i;
                    break;
                }
                AccountCombo.SelectedIndex = current;
                AccountCombo.IsVisible = true;
            }
            else
            {
                AccountCombo.ItemsSource = null;
                AccountCombo.IsVisible = false;
            }
        }
        finally
        {
            _suppressAccountSwitch = false;
        }
    }

    private async void LoginMicrosoft_Click(object? sender, RoutedEventArgs e)
    {
        // 同一个按钮兼职「取消」：登录要等用户在浏览器里操作，没有退出口只能干等 5 分钟
        if (_loginCts != null)
        {
            _loginCts.Cancel();
            return;
        }

        _loginCts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        MicrosoftLoginButton.Content = "取消登录";
        LoginStatus.IsVisible = true;
        LoginStatus.Text = "正在准备授权链接…";

        try
        {
            // 链接先显示出来：桌面环境没装浏览器、或 xdg-open 不可用时，用户可以手动复制到任意浏览器
            var profile = await MicrosoftAuthService.LoginWithBrowserAsync(
                url => LoginStatus.Text = "浏览器没自动打开的话，复制下面的地址手动访问：\n" + url,
                _loginCts.Token);

            LoginStatus.Text = $"登录成功：{profile.Name}";
            PlayerNameBox.Text = profile.Name;
        }
        catch (OperationCanceledException)
        {
            LoginStatus.Text = "已取消登录。";
        }
        catch (Exception ex)
        {
            LoginStatus.Text = "登录失败：" + ex.Message;
        }
        finally
        {
            _loginCts?.Dispose();
            _loginCts = null;
            MicrosoftLoginButton.IsEnabled = true;
            RefreshAccount();
        }
    }

    private void Logout_Click(object? sender, RoutedEventArgs e)
    {
        var data = LauncherHost.Settings.Data;
        if (!string.IsNullOrEmpty(data.ActiveMicrosoftAccountId))
            MicrosoftAuthService.RemoveAccount(data.ActiveMicrosoftAccountId);

        data = LauncherHost.Settings.Data;
        if (data.AuthMode == AuthModes.Microsoft)
        {
            // 只把「当前生效的账号」清掉，其它账号还留着重登用
            data.AuthMode = AuthModes.Offline;
            data.AuthUuid = "";
            data.AuthAccessToken = "";
            data.AuthPlayerName = "";
            LauncherHost.Settings.Save();
        }

        LoginStatus.IsVisible = true;
        LoginStatus.Text = "已退出正版，切回离线模式。";
        RefreshAccount();
    }

    private void AccountCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressAccountSwitch || AccountCombo.SelectedIndex < 0) return;

        var accounts = MicrosoftAuthService.GetAccounts();
        if (AccountCombo.SelectedIndex >= accounts.Count) return;

        try
        {
            MicrosoftAuthService.UseAccount(accounts[AccountCombo.SelectedIndex].Id);
            LoginStatus.IsVisible = true;
            LoginStatus.Text = $"已切换到 {accounts[AccountCombo.SelectedIndex].PlayerName}";
        }
        catch (Exception ex)
        {
            LoginStatus.IsVisible = true;
            LoginStatus.Text = "切换失败：" + ex.Message;
        }

        RefreshAccount();
    }

    private async void RescanJava_Click(object? sender, RoutedEventArgs e) => await ScanJavaAsync();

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
