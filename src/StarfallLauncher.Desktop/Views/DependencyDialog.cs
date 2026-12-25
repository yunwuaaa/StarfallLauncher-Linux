using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using QuartzLauncher.Desktop.Services;
using QuartzLauncher.Platform;

namespace QuartzLauncher.Desktop.Views;

/// <summary>
/// 系统依赖检查对话框。
///
/// 用代码搭界面而不是 XAML：这个窗口是启动路径上的第一个 UI，
/// 一旦 XAML 编译出问题就是「软件打不开」而不是「某个页面难看」，不值得为省几行代码去冒这个险。
/// </summary>
public static class DependencyDialog
{
    private static readonly IBrush OkBrush = new SolidColorBrush(Color.Parse("#42D392"));
    private static readonly IBrush BadBrush = new SolidColorBrush(Color.Parse("#E06A6A"));
    private static readonly IBrush DimBrush = new SolidColorBrush(Color.Parse("#8899AA"));
    private static readonly IBrush BoxBrush = new SolidColorBrush(Color.Parse("#1A808080"));

    /// <summary>
    /// 缺东西才弹；一切就绪时什么都不做，别在用户面前刷存在感。
    /// </summary>
    public static async Task ShowIfMissingAsync(Window owner)
    {
        if (Environment.GetEnvironmentVariable("STARFALL_SKIP_DEP_CHECK") == "1") return;

        DependencyReport report;
        try
        {
            report = await Task.Run(SystemDependencies.Check);
        }
        catch
        {
            return; // 自检自己崩了就算了，不能挡住启动
        }

        if (!report.HasMissing) return;

        await ShowAsync(owner, report);
    }

    private static async Task ShowAsync(Window owner, DependencyReport report)
    {
        var manager = SystemDependencies.DetectPackageManager();
        var packages = report.MissingPackages(manager);
        var command = SystemDependencies.BuildInstallCommand(manager, packages);

        var dialog = new Window
        {
            Title = "运行环境检查",
            Width = 680,
            Height = 660,
            MinWidth = 580,
            Background = new SolidColorBrush(Color.Parse(ThemeService.IsDark ? "#161C26" : "#FFFFFF")),
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };

        var root = new StackPanel { Margin = new Thickness(22), Spacing = 14 };

        root.Children.Add(new TextBlock
        {
            Text = report.BlocksLauncher ? "还缺几样系统库" : "进游戏前还差几样",
            FontSize = 19,
            FontWeight = FontWeight.Bold
        });

        root.Children.Add(new TextBlock
        {
            Text = report.BlocksLauncher
                ? "启动器是自包含的，但界面本身要用到下面这些系统库。先把它们装上，否则打不开。"
                : "启动器可以正常打开。下面标「进游戏需要」的项缺失时，游戏会崩在图形或音频初始化，报错信息通常指不到根因。",
            TextWrapping = TextWrapping.Wrap,
            Foreground = DimBrush
        });

        // 缺失清单
        var list = new StackPanel { Spacing = 6 };
        foreach (var item in report.Items)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };

            row.Children.Add(new TextBlock
            {
                Text = item.Found ? "✓" : "✗",
                Foreground = item.Found ? OkBrush : BadBrush,
                FontWeight = FontWeight.Bold,
                Width = 16
            });

            var nameBlock = new TextBlock
            {
                Text = item.DisplayName,
                Width = 150
            };
            // 已就绪的项压暗；缺失项保持默认前景色，让它显眼
            if (item.Found) nameBlock.Foreground = DimBrush;
            row.Children.Add(nameBlock);

            var purpose = item.Scope == DependencyScope.Game
                ? item.Purpose + "（进游戏需要）"
                : item.Purpose;
            row.Children.Add(new TextBlock
            {
                Text = purpose,
                Foreground = DimBrush,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            });

            list.Children.Add(row);
        }

        root.Children.Add(new ScrollViewer
        {
            Content = list,
            Height = 268,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
        });

        // 命令
        if (!string.IsNullOrEmpty(command))
        {
            root.Children.Add(new TextBlock
            {
                Text = "将执行的命令（只会安装上面列出的包，不做别的事）：",
                Foreground = DimBrush,
                FontSize = 12
            });

            root.Children.Add(new Border
            {
                Background = BoxBrush,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 10),
                Child = new SelectableTextBlock
                {
                    Text = command,
                    FontFamily = new FontFamily("monospace"),
                    FontSize = 12.5,
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }
        else
        {
            root.Children.Add(new TextBlock
            {
                Text = "没能识别你的发行版，请按上表用系统包管理器手动安装。",
                Foreground = DimBrush,
                TextWrapping = TextWrapping.Wrap
            });
        }

        var statusText = new TextBlock
        {
            Text = manager == PackageManager.None
                ? "自动安装不可用：无法确定包管理器。"
                : "需要管理员授权。点「自动安装」后会弹出系统授权框。",
            Foreground = DimBrush,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12.5,
            MinHeight = 34
        };
        root.Children.Add(statusText);

        // 按钮
        var installButton = new Button
        {
            Content = "自动安装",
            Classes = { "primary" },
            IsEnabled = packages.Count > 0 && manager != PackageManager.None,
            Padding = new Thickness(18, 9),
            HorizontalContentAlignment = HorizontalAlignment.Center
        };

        var copyButton = new Button
        {
            Content = "复制命令",
            IsEnabled = !string.IsNullOrEmpty(command),
            Padding = new Thickness(18, 9),
            HorizontalContentAlignment = HorizontalAlignment.Center
        };

        var laterButton = new Button
        {
            Content = "稍后再说",
            Padding = new Thickness(18, 9),
            HorizontalContentAlignment = HorizontalAlignment.Center
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        buttons.Children.Add(copyButton);
        buttons.Children.Add(laterButton);
        buttons.Children.Add(installButton);
        root.Children.Add(buttons);

        dialog.Content = root;

        copyButton.Click += async (_, _) =>
        {
            var clipboard = TopLevel.GetTopLevel(dialog)?.Clipboard;
            if (clipboard == null) return;
            await clipboard.SetTextAsync(command);
            copyButton.Content = "已复制";
        };

        laterButton.Click += (_, _) => dialog.Close();

        installButton.Click += async (_, _) =>
        {
            installButton.IsEnabled = false;
            copyButton.IsEnabled = false;
            laterButton.IsEnabled = false;

            statusText.Text = "正在安装…";
            var result = await SystemDependencies.InstallAsync(manager, packages, line =>
            {
                // 只回显最后一行，避免刷屏；安装线程不是 UI 线程，必须切回去
                if (string.IsNullOrWhiteSpace(line)) return;
                var text = line.Length > 160 ? line[..160] + "…" : line;
                Dispatcher.UIThread.Post(() => statusText.Text = text);
            });

            if (result.Success)
            {
                var recheck = await Task.Run(SystemDependencies.Check);
                if (!recheck.HasMissing)
                {
                    statusText.Text = "安装完成，依赖已就绪。重新启动即可正常进入游戏。";
                    statusText.Foreground = OkBrush;
                    laterButton.Content = "关闭";
                    laterButton.IsEnabled = true;
                    copyButton.IsEnabled = false;
                    installButton.IsVisible = false;
                    return;
                }

                var still = string.Join("、", recheck.Missing.Select(m => m.DisplayName));
                statusText.Text = $"安装完成了，但还缺：{still}。可能需要先更新软件源，或手动处理。";
                statusText.Foreground = BadBrush;
            }
            else
            {
                statusText.Text = "没能自动完成：" + result.Message
                                + "\n可以点「复制命令」到终端里手动执行。";
                statusText.Foreground = BadBrush;
            }

            installButton.IsEnabled = true;
            copyButton.IsEnabled = true;
            laterButton.IsEnabled = true;
        };

        await dialog.ShowDialog(owner);
    }
}
