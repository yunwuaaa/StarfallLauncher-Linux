using Avalonia;

namespace QuartzLauncher.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
        => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    /// <summary>
    /// 供截图工具复用的构建入口。
    /// 注意：这里不设置任何 Windows 专属选项（原来的 WPF 版本有 DPI 感知清单、单实例互斥体、DWM 特效）。
    /// </summary>
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
