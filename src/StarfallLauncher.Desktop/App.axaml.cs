using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using QuartzLauncher.Models;
using QuartzLauncher.Platform;
using QuartzLauncher.Services;
using QuartzLauncher.Desktop.Services;

namespace QuartzLauncher.Desktop;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // 1) 数据目录：Linux 走 XDG，Windows 保持绿色版行为
        LauncherHost.Initialize(AppPaths.Default());
        LauncherHost.Paths.Ensure();

        // 2) 把 Core 的 UI 调度接到 Avalonia 的 Dispatcher。
        //    下载进度、属性变更这些后台线程回调，全靠这一步切回 UI 线程。
        UiDispatcher.Bind(
            action => Dispatcher.UIThread.Post(action),
            action => Dispatcher.UIThread.Invoke(action));

        // 3) 皮肤同步钩子在开源版是空实现，这里留接口
        LauncherHost.RequestSkinSync = () => { };

        // 4) 主题
        ThemeService.Apply(LauncherHost.Settings.Data.ThemeMode == "dark");

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new Views.MainWindow();
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
