using QuartzLauncher.Models;
using QuartzLauncher.Services;

namespace QuartzLauncher;

/// <summary>
/// 进程级单例入口。
///
/// 原代码里服务层直接引用 WPF 的 <c>App.Paths</c> / <c>App.Settings</c>，
/// 这会把整个 Services 绑死在 WPF 的 Application 类上。抽 Core 后换成本类：
/// 由界面层（或命令行）在启动时赋值，服务层只读。
/// </summary>
public static class LauncherHost
{
    /// <summary>数据目录布局。</summary>
    public static AppPaths Paths { get; set; } = AppPaths.Default();

    /// <summary>设置读写。</summary>
    public static SettingsService Settings { get; set; } = SettingsService.Load(Paths);

    /// <summary>
    /// 皮肤同步钩子。原实现调 <c>AccountService.Current?.QueueSkinSync()</c>，
    /// 而 AccountService 属于界面层模块，Core 里只留一个可空委托。
    /// </summary>
    public static Action? RequestSkinSync { get; set; }

    /// <summary>用给定目录重建 Paths / Settings，命令行与测试用。</summary>
    public static void Initialize(AppPaths paths)
    {
        Paths = paths;
        Settings = SettingsService.Load(paths);
    }
}
