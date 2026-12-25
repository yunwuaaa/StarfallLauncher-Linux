using System.Diagnostics;
using System.Runtime.InteropServices;

namespace QuartzLauncher.Platform;

/// <summary>Linux 上的包管理器家族。决定用哪条命令装依赖。</summary>
public enum PackageManager
{
    None,
    Apt,
    Dnf,
    Pacman,
    Zypper
}

public static class PackageManagerNames
{
    public static string ToDisplayName(this PackageManager manager) => manager switch
    {
        PackageManager.Apt => "apt（Debian / Ubuntu 系）",
        PackageManager.Dnf => "dnf / yum（Fedora / RHEL 系）",
        PackageManager.Pacman => "pacman（Arch 系）",
        PackageManager.Zypper => "zypper（openSUSE）",
        _ => "未识别"
    };
}

/// <summary>
/// 依赖的作用范围。
/// 依据是从运行中的单文件进程 /proc/PID/maps 里实际加载的 .so 统计出来的：
/// 启动器自己只用到 X11、GL、fontconfig/freetype、ICU、OpenSSL；
/// Xrandr / Xcursor / Xi / OpenAL 是 Minecraft 客户端的 GLFW 和 OpenAL 才加载。
/// </summary>
public enum DependencyScope
{
    /// <summary>启动器界面本身就要用，缺了直接打不开。</summary>
    Launcher,

    /// <summary>启动器能开，但进游戏会崩在这上面。</summary>
    Game
}

/// <summary>一项系统依赖的检测结果。</summary>
public sealed class DependencyItem
{
    public string Key { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string Purpose { get; init; } = "";
    public bool Required { get; init; } = true;
    public DependencyScope Scope { get; init; } = DependencyScope.Launcher;
    public bool Found { get; set; }
    public string Detail { get; set; } = "";

    /// <summary>各包管理器里的包名；空串表示该系不需要单独装。</summary>
    public string AptPackage { get; init; } = "";
    public string DnfPackage { get; init; } = "";
    public string PacmanPackage { get; init; } = "";
    public string ZypperPackage { get; init; } = "";

    public string PackageFor(PackageManager manager) => manager switch
    {
        PackageManager.Apt => AptPackage,
        PackageManager.Dnf => DnfPackage,
        PackageManager.Pacman => PacmanPackage,
        PackageManager.Zypper => ZypperPackage,
        _ => ""
    };
}

/// <summary>一次自检的完整结果。</summary>
public sealed class DependencyReport
{
    public List<DependencyItem> Items { get; } = new();

    public bool HasMissing => Items.Any(i => !i.Found);

    public IReadOnlyList<DependencyItem> Missing => Items.Where(i => !i.Found).ToList();

    /// <summary>缺了启动器就开不起来的项。</summary>
    public IReadOnlyList<DependencyItem> MissingForLauncher =>
        Items.Where(i => !i.Found && i.Scope == DependencyScope.Launcher).ToList();

    /// <summary>启动器能开、但进游戏会崩的项。</summary>
    public IReadOnlyList<DependencyItem> MissingForGame =>
        Items.Where(i => !i.Found && i.Scope == DependencyScope.Game).ToList();

    public bool BlocksLauncher => MissingForLauncher.Count > 0;

    public List<string> MissingPackages(PackageManager manager)
    {
        var set = new List<string>();
        foreach (var item in Missing)
        {
            var name = item.PackageFor(manager);
            if (!string.IsNullOrWhiteSpace(name) && !set.Contains(name)) set.Add(name);
        }
        return set;
    }
}

/// <summary>安装执行结果。</summary>
public sealed record InstallResult(bool Success, string Message);

/// <summary>
/// 系统依赖自检与安装。
///
/// 为什么需要它：发布包是自包含的，.NET 运行时已经带上，但
/// Minecraft 客户端和 Avalonia 自己会在**运行时** dlopen 一批系统库
/// （libGL、libX11、libopenal、libssl、libicu……）。
/// 这些库不在包内，`ldd` 也看不出来（是 dlopen 才加载的），
/// 缺了的表现是启动即崩溃、或者进游戏黑屏，而错误信息完全指不到根因。
///
/// 这里把「装完就能用」这件事显式化：先探测，缺什么就说清楚，用户同意后代跑一次包管理器。
/// 只装固定白名单里的包名，不接受外部传入的任意命令。
/// </summary>
public static class SystemDependencies
{
    // 检测表。Sonames 是 dlopen 时用到的名字（含版本号的是实际文件名）。
    private static readonly DependencySpec[] Specs =
    {
        new("x11", "X11 显示服务", "窗口系统基础库", true,
            new[] { "libX11.so.6" },
            "libx11-6", "libX11", "libx11", "libX11-6"),

        new("gl", "OpenGL", "界面与游戏渲染", true,
            new[] { "libGL.so.1", "libEGL.so.1" },
            "libgl1", "mesa-libGL", "mesa", "Mesa-libGL1"),

        new("xrandr", "Xrandr", "分辨率与刷新率查询", true,
            new[] { "libXrandr.so.2" },
            "libxrandr2", "libXrandr", "libxrandr", "libXrandr2"),

        new("xcursor", "Xcursor", "鼠标指针加载", true,
            new[] { "libXcursor.so.1" },
            "libxcursor1", "libXcursor", "libxcursor", "libXcursor1"),

        new("xi", "XInput2", "鼠标与手柄输入", true,
            new[] { "libXi.so.6" },
            "libxi6", "libXi", "libxi", "libXi6"),

        new("openal", "OpenAL", "游戏音频输出", true,
            new[] { "libopenal.so.1" },
            "libopenal1", "openal-soft", "openal", "openal-soft"),

        new("freetype", "FreeType", "字体光栅化", true,
            new[] { "libfreetype.so.6" },
            "libfreetype6", "freetype", "freetype2", "freetype2"),

        new("ssl", "OpenSSL", ".NET 运行时的 HTTPS 与证书", true,
            new[] { "libssl.so.3", "libssl.so.1.1" },
            "libssl3", "openssl-libs", "openssl", "libopenssl3"),

        new("icu", "ICU", "Unicode 与区域设置（.NET 依赖）", true,
            new[] { "libicuuc.so" },
            "libicu", "libicu", "icu", "libicu"),

        new("cjkfont", "中文字体", "界面与游戏内中文显示", true,
            Array.Empty<string>(), // 走 fc-match 检测，不是 soname
            "fonts-noto-cjk", "google-noto-sans-cjk-fonts", "noto-fonts-cjk", "noto-sans-sc-fonts"),
    };

    private sealed record DependencySpec(
        string Key, string DisplayName, string Purpose, bool Required,
        string[] Sonames,
        string Apt, string Dnf, string Pacman, string Zypper);

    /// <summary>这几个只有游戏客户端会加载，启动器界面用不到。</summary>
    private static DependencyScope ScopeOf(string key) =>
        key is "xrandr" or "xcursor" or "xi" or "openal"
            ? DependencyScope.Game
            : DependencyScope.Launcher;

    private static string[]? _ldconfigCache;

    /// <summary>跑一次完整自检。检测本身不做任何修改，纯读。</summary>
    public static DependencyReport Check()
    {
        var report = new DependencyReport();

        foreach (var spec in Specs)
        {
            var item = new DependencyItem
            {
                Key = spec.Key,
                DisplayName = spec.DisplayName,
                Purpose = spec.Purpose,
                Required = spec.Required,
                Scope = ScopeOf(spec.Key),
                AptPackage = spec.Apt,
                DnfPackage = spec.Dnf,
                PacmanPackage = spec.Pacman,
                ZypperPackage = spec.Zypper
            };

            if (spec.Key == "cjkfont")
            {
                var (found, detail) = CheckCjkFont();
                item.Found = found;
                item.Detail = detail;
            }
            else
            {
                var hit = spec.Sonames.FirstOrDefault(IsLibraryAvailable);
                item.Found = hit != null;
                item.Detail = hit != null ? hit : "未找到 " + string.Join(" 或 ", spec.Sonames);
            }

            report.Items.Add(item);
        }

        // 自测开关：STARFALL_FAKE_MISSING=openal,cjkfont 把这些项强制标记为缺失，
        // 用来验证弹窗和一键安装流程。不设该变量时检测结果不受任何影响。
        var fake = Environment.GetEnvironmentVariable("STARFALL_FAKE_MISSING");
        if (!string.IsNullOrWhiteSpace(fake))
        {
            foreach (var key in fake.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var item = report.Items.FirstOrDefault(i => i.Key == key);
                if (item == null) continue;
                item.Found = false;
                item.Detail = "（自测：强制标记为缺失）";
            }
        }

        return report;
    }

    /// <summary>
    /// 判断一个 soname 能否被加载。
    /// 先试真正的 dlopen（最准，等效于程序运行时的行为），
    /// 失败再查 ldconfig 缓存——有些库 dlopen 会因为缺依赖的依赖而失败，
    /// 但它在系统里确实存在，那种情况不该报「未安装」。
    /// </summary>
    private static bool IsLibraryAvailable(string soname)
    {
        try
        {
            if (NativeLibrary.TryLoad(soname, out var handle))
            {
                NativeLibrary.Free(handle);
                return true;
            }
        }
        catch
        {
            // 忽略：回退到 ldconfig
        }

        _ldconfigCache ??= RunCapture("ldconfig", new[] { "-p" })
            ?.Split('\n', StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();

        return _ldconfigCache.Any(line => line.Contains(soname, StringComparison.Ordinal));
    }

    private static readonly string[] CjkHints =
    {
        "CJK", "WenQuanYi", "Source Han", "Droid Sans Fallback", "Noto Sans SC",
        "Noto Serif SC", "AR PL", "SimSun", "Microsoft YaHei", "Sarasa"
    };

    private static (bool Found, string Detail) CheckCjkFont()
    {
        var output = RunCapture("fc-match", new[] { "-f", "%{family}", "sans-serif:lang=zh-cn" });
        if (string.IsNullOrWhiteSpace(output))
            return (false, "未找到 fontconfig 或没有匹配的中文字体");

        foreach (var hint in CjkHints)
        {
            if (output.Contains(hint, StringComparison.OrdinalIgnoreCase))
                return (true, output.Trim());
        }

        return (false, $"当前中文字体回退到：{output.Trim()}");
    }

    /// <summary>按 /etc/os-release 判断包管理器，再退一步看命令是否存在。</summary>
    public static PackageManager DetectPackageManager()
    {
        var id = "";
        var like = "";
        try
        {
            const string osRelease = "/etc/os-release";
            if (File.Exists(osRelease))
            {
                foreach (var line in File.ReadAllLines(osRelease))
                {
                    if (line.StartsWith("ID=", StringComparison.Ordinal))
                        id = line[3..].Trim().Trim('"').ToLowerInvariant();
                    else if (line.StartsWith("ID_LIKE=", StringComparison.Ordinal))
                        like = line[8..].Trim().Trim('"').ToLowerInvariant();
                }
            }
        }
        catch
        {
            // 读不到就靠命令探测
        }

        var haystack = id + " " + like;

        if (ContainsAny(haystack, "debian", "ubuntu", "deepin", "uos", "kylin", "linuxmint", "pop", "elementary", "raspbian"))
            return PackageManager.Apt;
        if (ContainsAny(haystack, "fedora", "rhel", "centos", "rocky", "almalinux", "openeuler", "anolis"))
            return PackageManager.Dnf;
        if (ContainsAny(haystack, "arch", "manjaro", "endeavouros", "garuda"))
            return PackageManager.Pacman;
        if (ContainsAny(haystack, "opensuse", "suse", "sles"))
            return PackageManager.Zypper;

        // os-release 认不出来（自定义发行版、容器）时，看命令在不在
        if (CommandExists("apt-get")) return PackageManager.Apt;
        if (CommandExists("dnf")) return PackageManager.Dnf;
        if (CommandExists("yum")) return PackageManager.Dnf;
        if (CommandExists("pacman")) return PackageManager.Pacman;
        if (CommandExists("zypper")) return PackageManager.Zypper;

        return PackageManager.None;
    }

    private static bool ContainsAny(string haystack, params string[] needles)
        => needles.Any(n => haystack.Contains(n, StringComparison.Ordinal));

    public static string BuildInstallCommand(PackageManager manager, IReadOnlyList<string> packages)
    {
        if (packages.Count == 0) return "";
        var list = string.Join(" ", packages);

        return manager switch
        {
            PackageManager.Apt => $"sudo apt install {list}",
            PackageManager.Dnf => $"sudo dnf install {list}",
            PackageManager.Pacman => $"sudo pacman -S {list}",
            PackageManager.Zypper => $"sudo zypper install {list}",
            _ => ""
        };
    }

    // ------------------------------------------------------------------ 安装

    /// <summary>当前进程是否已经是 root。</summary>
    private static bool IsRoot => Environment.UserName == "root" || GetEuid() == 0;

    [DllImport("libc", EntryPoint = "geteuid")]
    private static extern uint GetEuid();

    /// <summary>
    /// 执行安装。
    ///
    /// 提权顺序：已是 root 就直接跑；否则优先 pkexec（图形授权框，不会把终端抢走）；
    /// pkexec 不存在再试 sudo -n（免密环境）；都不行就返回失败并附带手动命令，
    /// 由界面提示用户自己复制执行。不会去猜密码，也不会静默降级成无权限执行。
    /// </summary>
    public static async Task<InstallResult> InstallAsync(
        PackageManager manager,
        IReadOnlyList<string> packages,
        Action<string>? onLine = null,
        CancellationToken cancellationToken = default)
    {
        if (packages.Count == 0)
            return new InstallResult(false, "没有需要安装的包");

        if (manager == PackageManager.None)
            return new InstallResult(false, "未识别的包管理器，请手动安装：" +
                string.Join(" ", packages));

        var (fileName, args) = BuildInstallInvocation(manager, packages);

        string? launcher = null;
        var launcherArgs = new List<string>();

        if (IsRoot)
        {
            launcher = fileName;
            launcherArgs.AddRange(args);
        }
        else if (CommandExists("pkexec"))
        {
            launcher = "pkexec";
            launcherArgs.Add(fileName);
            launcherArgs.AddRange(args);
        }
        else if (CommandExists("sudo"))
        {
            // -n：不交互。能免密就跑，不能就立刻失败，绝不挂在等密码上
            launcher = "sudo";
            launcherArgs.Add("-n");
            launcherArgs.Add(fileName);
            launcherArgs.AddRange(args);
        }
        else
        {
            return new InstallResult(false,
                "既没有 pkexec 也没有 sudo，无法自动安装。请以 root 执行：" +
                BuildInstallCommand(manager, packages));
        }

        var result = await RunAsync(launcher, launcherArgs, onLine, cancellationToken);

        // apt 在全新系统上索引可能是空的，install 会报 unable to locate package。
        // 这种情况补一次 update 再装，仍然失败才向上报。
        // 注意只认「索引里找不到包」这一类错误：授权被拒、没网之类的重试也是白跑。
        if (!result.Success && manager == PackageManager.Apt && launcher != null && LooksLikeStaleIndex(result.Message))
        {
            onLine?.Invoke("软件包索引可能过期，先执行 apt update 重试…");
            // 把 install … 换成 update：保留提权前缀，替换掉后半段
            var updateOnly = new List<string>();
            if (launcher == "pkexec") updateOnly.Add("apt-get");
            else if (launcher == "sudo") { updateOnly.Add("-n"); updateOnly.Add("apt-get"); }
            updateOnly.Add("update");

            var updateResult = await RunAsync(launcher, updateOnly, onLine, cancellationToken);
            if (updateResult.Success)
                result = await RunAsync(launcher, launcherArgs, onLine, cancellationToken);
        }

        return result;
    }

    private static (string FileName, List<string> Args) BuildInstallInvocation(
        PackageManager manager, IReadOnlyList<string> packages)
    {
        var args = new List<string>();
        string fileName;

        switch (manager)
        {
            case PackageManager.Apt:
                fileName = "apt-get";
                args.Add("install");
                args.Add("-y");
                break;
            case PackageManager.Dnf:
                fileName = "dnf";
                args.Add("install");
                args.Add("-y");
                break;
            case PackageManager.Pacman:
                fileName = "pacman";
                args.Add("-S");
                args.Add("--noconfirm");
                args.Add("--needed");
                break;
            case PackageManager.Zypper:
                fileName = "zypper";
                args.Add("--non-interactive");
                args.Add("install");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(manager));
        }

        args.AddRange(packages);
        return (fileName, args);
    }

    /// <summary>apt 报「索引里没有这个包」时才值得先 update 再试一次。</summary>
    private static bool LooksLikeStaleIndex(string message)
    {
        if (string.IsNullOrEmpty(message)) return false;
        return message.Contains("Unable to locate", StringComparison.OrdinalIgnoreCase)
            || message.Contains("has no installation candidate", StringComparison.OrdinalIgnoreCase)
            || message.Contains("no packages found", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<InstallResult> RunAsync(
        string fileName, IReadOnlyList<string> args, Action<string>? onLine, CancellationToken token)
    {
        try
        {
            var psi = new ProcessStartInfo(fileName)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            psi.Environment["DEBIAN_FRONTEND"] = "noninteractive";
            foreach (var arg in args) psi.ArgumentList.Add(arg);

            using var process = Process.Start(psi);
            if (process == null) return new InstallResult(false, "无法启动安装进程");

            var lastError = "";

            process.OutputDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data)) onLine?.Invoke(e.Data);
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (string.IsNullOrWhiteSpace(e.Data)) return;
                lastError = e.Data;
                onLine?.Invoke(e.Data);
            };

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            await process.WaitForExitAsync(token);

            if (process.ExitCode == 0) return new InstallResult(true, "安装完成");

            // pkexec 被用户取消时退出码 126/127，sudo -n 无权限是 1
            var message = process.ExitCode switch
            {
                126 or 127 => "提权没有完成：" + (string.IsNullOrEmpty(lastError) ? "授权框被取消或不可用" : lastError),
                1 when fileName == "sudo" => "sudo 需要密码，自动安装不可用",
                _ => string.IsNullOrEmpty(lastError) ? $"退出码 {process.ExitCode}" : lastError
            };
            return new InstallResult(false, message);
        }
        catch (OperationCanceledException)
        {
            return new InstallResult(false, "已取消");
        }
        catch (Exception ex)
        {
            return new InstallResult(false, ex.Message);
        }
    }

    // ------------------------------------------------------------------ 进程工具

    private static bool CommandExists(string command)
    {
        try
        {
            var psi = new ProcessStartInfo("which")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            psi.ArgumentList.Add(command);
            using var process = Process.Start(psi);
            if (process == null) return false;
            process.StandardOutput.ReadToEnd();
            process.WaitForExit(2000);
            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static string? RunCapture(string fileName, IReadOnlyList<string> args)
    {
        try
        {
            var psi = new ProcessStartInfo(fileName)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            foreach (var arg in args) psi.ArgumentList.Add(arg);

            using var process = Process.Start(psi);
            if (process == null) return null;
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(4000);
            return output;
        }
        catch
        {
            return null;
        }
    }
}
