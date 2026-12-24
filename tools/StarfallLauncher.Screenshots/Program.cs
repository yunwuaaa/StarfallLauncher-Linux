using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using QuartzLauncher;
using QuartzLauncher.Desktop;
using QuartzLauncher.Desktop.Services;
using QuartzLauncher.Desktop.Views;
using QuartzLauncher.Models;
using QuartzLauncher.Platform;

namespace StarfallLauncher.Screenshots;

/// <summary>
/// 无头渲染截图。
///
/// 用途有两个：
///   1) 在没有显示器的环境（CI / 云主机）里验证界面确实能画出来，而不是「编译过了就算完」；
///   2) 给移植结果留一份可视证据，方便和 Windows 版逐页对照。
///
/// 原理：Avalonia.Headless 平台 + Skia 离屏渲染，把窗口帧直接存成 PNG。
/// 这不是截图工具，是自动化测试手段，不随发布产物分发。
/// </summary>
internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        var outDir = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "shots");
        Directory.CreateDirectory(outDir);

        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont()
            .SetupWithoutStarting();

        // SetupWithoutStarting 不一定走完 desktop lifetime，这里补一次初始化，幂等
        LauncherHost.Initialize(AppPaths.Default());
        LauncherHost.Paths.Ensure();
        UiDispatcher.Bind(
            action => Dispatcher.UIThread.Post(action),
            action => Dispatcher.UIThread.Invoke(action));
        ThemeService.Apply(false);

        SeedDemoInstances();

        var window = new MainWindow { Width = 1120, Height = 720 };
        window.Show();
        Pump();

        Capture(window, Path.Combine(outDir, "01-home-light.png"));

        window.Navigate("versions");
        Pump();
        Capture(window, Path.Combine(outDir, "02-versions-light.png"));

        window.Navigate("downloads");
        Pump();
        Capture(window, Path.Combine(outDir, "03-downloads-light.png"));

        window.Navigate("settings");
        Pump();
        WaitFor(() => window.SettingsView.JavaScanDone);
        Capture(window, Path.Combine(outDir, "04-settings-light.png"));

        // 设置页中间：账号之后是游戏设置（内存、并发）
        window.SettingsView.ScrollTo(330);
        Pump();
        Capture(window, Path.Combine(outDir, "08-settings-mid.png"));

        // 设置页滚到底，看署名与许可
        window.SettingsView.ScrollToEnd();
        Pump();
        Capture(window, Path.Combine(outDir, "07-about-light.png"));

        // 深色主题
        ThemeService.Apply(true);
        window.Navigate("home");
        Pump();
        Capture(window, Path.Combine(outDir, "05-home-dark.png"));

        window.Navigate("settings");
        Pump();
        WaitFor(() => window.SettingsView.JavaScanDone);
        Capture(window, Path.Combine(outDir, "06-settings-dark.png"));

        Console.WriteLine($"screenshots -> {outDir}");
    }

    /// <summary>
    /// 造几个示例实例，否则截出来永远是「还没有任何实例」的空状态，
    /// 看不出卡片布局到底对不对。只在实例目录为空时执行。
    /// </summary>
    private static void SeedDemoInstances()
    {
        var store = new InstanceStore(LauncherHost.Paths.InstancesDir);
        if (store.List().Count > 0) return;

        var seeds = new[]
        {
            new Instance { Id = "survival", Name = "生存整合", VersionId = "1.21.4", McVersion = "1.21.4", Loader = "vanilla" },
            new Instance { Id = "creative", Name = "创造建筑", VersionId = "1.21.4", McVersion = "1.21.4", Loader = "vanilla" },
            new Instance { Id = "modtest", Name = "模组测试", VersionId = "1.21.4", McVersion = "1.21.4", Loader = "fabric", LoaderVersion = "0.16.9" }
        };

        foreach (var seed in seeds) store.Create(seed);
        Console.WriteLine($"seeded {seeds.Length} demo instances");
    }

    /// <summary>把布局、绑定、渲染队列全部跑干净，否则截到的是空白帧。</summary>
    private static void Pump()
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    /// <summary>
    /// 等后台任务（比如探测本机 Java）落地：Pump 只跑 UI 队列，
    /// Task.Run 里的真实 IO 需要真的过时间，所以这里边泵边睡。
    /// </summary>
    private static void WaitFor(Func<bool> condition, int timeoutMs = 10000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            Pump();
            if (condition()) return;
            Thread.Sleep(60);
        }
        Console.WriteLine("wait timeout");
    }

    private static void Capture(MainWindow window, string path)
    {
        var frame = window.CaptureRenderedFrame();
        if (frame == null)
        {
            Console.WriteLine("capture failed: " + path);
            return;
        }
        frame.Save(path);
        Console.WriteLine("saved " + Path.GetFileName(path));
    }
}
