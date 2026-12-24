using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using QuartzLauncher.Platform;
using QuartzLauncher.Services;

namespace QuartzLauncher.Desktop.Views;

/// <summary>
/// 版本管理：查看本地已装版本、安装新版本。
///
/// 对应 WPF 版 VersionsPage.xaml + VersionsPage.xaml.cs(1200+ 行)。
/// 原版还有加载器选择（Fabric/Forge/NeoForge/OptiFine）、版本修复、导出整合包，
/// 这些依赖 LoaderService / ModpackInstaller，Core 里都已保留，接上新界面即可。
/// </summary>
public partial class VersionsPage : UserControl
{
    private readonly MinecraftService _minecraft;
    private bool _installing;

    public VersionsPage()
    {
        InitializeComponent();
        _minecraft = new MinecraftService(LauncherHost.Paths, LauncherHost.Settings);
        _ = RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        VersionList.Children.Clear();

        var dir = LauncherHost.Paths.VersionsDir;
        if (!Directory.Exists(dir))
        {
            VersionSummary.Text = "还没有安装任何版本";
            return;
        }

        var dirs = Directory.GetDirectories(dir).OrderBy(d => d).ToList();
        var complete = 0;

        foreach (var versionDir in dirs)
        {
            var id = Path.GetFileName(versionDir);
            var hasJar = File.Exists(Path.Combine(versionDir, $"{id}.jar"));
            var hasJson = File.Exists(Path.Combine(versionDir, $"{id}.json"));
            var size = DirectorySizeMb(versionDir);
            var ok = hasJar && hasJson;
            if (ok) complete++;

            var title = new TextBlock { Text = id };
            title.Classes.Add("versionId");

            var info = new TextBlock
            {
                Text = $"{size} MB · {(ok ? "文件完整" : "缺少 " + (hasJar ? "json" : "jar"))}"
            };
            info.Classes.Add("muted");

            var left = new StackPanel { Spacing = 3 };
            left.Children.Add(title);
            left.Children.Add(info);

            var openButton = new Button { Content = "打开目录", Classes = { "ghost" } };
            var capturedDir = versionDir;
            openButton.Click += (_, _) => SystemIntegration.OpenFolder(capturedDir);

            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto")
            };
            row.Children.Add(left);
            Grid.SetColumn(openButton, 1);
            openButton.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(openButton);

            var border = new Border { Child = row };
            border.Classes.Add("versionRow");
            VersionList.Children.Add(border);
        }

        VersionSummary.Text = dirs.Count == 0
            ? "还没有安装任何版本，用上面的输入框装一个"
            : $"共 {dirs.Count} 个版本，其中 {complete} 个文件完整 · {LauncherHost.Paths.VersionsDir}";
        await Task.CompletedTask;
    }

    private async void Refresh_Click(object? sender, RoutedEventArgs e) => await RefreshAsync();

    private async void Install_Click(object? sender, RoutedEventArgs e)
    {
        if (_installing) return;

        var versionId = VersionInput.Text?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(versionId))
        {
            InstallStatus.Text = "先填一个版本号";
            InstallProgressPanel.IsVisible = true;
            return;
        }

        _installing = true;
        InstallButton.IsEnabled = false;
        InstallButton.Content = "安装中…";
        InstallProgressPanel.IsVisible = true;
        InstallProgress.IsIndeterminate = false;
        InstallProgress.Value = 0;
        InstallStatus.Text = "正在获取版本清单…";

        try
        {
            await _minecraft.InstallVersionAsync(versionId, (stage, done, total) =>
            {
                // 回调在下载线程上，切回 UI 线程
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    InstallStatus.Text = $"{stage}  {done}/{total}";
                    if (total > 0) InstallProgress.Value = (double)done / total;
                });
            });

            InstallStatus.Text = $"Minecraft {versionId} 安装完成";
            InstallProgress.Value = 1;
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            InstallStatus.Text = "安装失败：" + ex.Message;
        }
        finally
        {
            _installing = false;
            InstallButton.IsEnabled = true;
            InstallButton.Content = "下载并安装";
        }
    }

    private static long DirectorySizeMb(string dir)
    {
        try
        {
            return new DirectoryInfo(dir)
                .EnumerateFiles("*", SearchOption.AllDirectories)
                .Sum(f => f.Length) / 1024 / 1024;
        }
        catch
        {
            return 0;
        }
    }
}
