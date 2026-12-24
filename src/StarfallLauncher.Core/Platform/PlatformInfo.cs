using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace QuartzLauncher.Platform;

/// <summary>
/// 平台判定的唯一出口。
/// 移植原则：业务代码不直接写 "java.exe" / "cmd.exe" / 注册表 / DllImport，
/// 一律经由这里，新增平台时只改这一层。
/// </summary>
public static class PlatformInfo
{
    // SupportedOSPlatformGuard 让 CA1416 分析器能看懂下面这些分支：
    // 只要调用点处在 if (PlatformInfo.IsWindows) 里，就不会再报「平台不兼容」警告。
    [SupportedOSPlatformGuard("windows")]
    public static bool IsWindows => OperatingSystem.IsWindows();

    [SupportedOSPlatformGuard("linux")]
    public static bool IsLinux => OperatingSystem.IsLinux();

    [SupportedOSPlatformGuard("macos")]
    public static bool IsMacOS => OperatingSystem.IsMacOS();

    /// <summary>Java 可执行文件名：Windows 是 java.exe，类 Unix 是 java。</summary>
    public static string JavaExecutableName => IsWindows ? "java.exe" : "java";

    /// <summary>javaw 只在 Windows 上存在，Linux 没有无控制台变体。</summary>
    public static string? JavaWindowlessExecutableName => IsWindows ? "javaw.exe" : null;

    /// <summary>classpath 分隔符，原版 JSON 的 ${classpath_separator} 需要它。</summary>
    public static char ClasspathSeparator => IsWindows ? ';' : ':';

    /// <summary>Mojang version JSON 里 os.name 的取值。</summary>
    public static string MinecraftOsName => IsWindows ? "windows" : IsMacOS ? "osx" : "linux";

    /// <summary>Mojang/Adoptium 的架构标识。</summary>
    public static string MinecraftArch => RuntimeInformation.ProcessArchitecture switch
    {
        Architecture.X86 => "x86",
        Architecture.X64 => "x86_64",
        Architecture.Arm => "arm",
        Architecture.Arm64 => "arm64",
        _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()
    };

    /// <summary>用户配置目录：Windows 跟随安装目录，Linux 走 XDG。</summary>
    public static string UserConfigRoot => IsWindows
        ? Path.Combine(AppContext.BaseDirectory, "Launcher")
        : Path.Combine(XdgDataHome, "starfalllauncher");

    public static string UserCacheRoot => IsWindows
        ? Path.Combine(AppContext.BaseDirectory, "Launcher", "cache")
        : Path.Combine(XdgCacheHome, "starfalllauncher");

    public static string XdgDataHome => FirstNonEmpty(
        Environment.GetEnvironmentVariable("XDG_DATA_HOME"),
        Path.Combine(HomeDir, ".local", "share"));

    public static string XdgCacheHome => FirstNonEmpty(
        Environment.GetEnvironmentVariable("XDG_CACHE_HOME"),
        Path.Combine(HomeDir, ".cache"));

    public static string XdgConfigHome => FirstNonEmpty(
        Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"),
        Path.Combine(HomeDir, ".config"));

    public static string HomeDir => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static string FirstNonEmpty(params string?[] candidates)
        => candidates.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c))!;
}
