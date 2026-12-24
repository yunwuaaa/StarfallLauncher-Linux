using System.Text.Json;
using System.Diagnostics;
using System.Text;
using QuartzLauncher;
using QuartzLauncher.Models;
using QuartzLauncher.Platform;
using QuartzLauncher.Services;

namespace StarfallLauncher.Cli;

/// <summary>
/// 无界面验证工具。
///
/// 存在的意义：界面移植是最容易出问题的一层，而「能不能把游戏拉起来」只取决于
/// Core + Java + 参数拼装。先用这个工具在 Linux 上跑通，再去动 UI，
/// 出了问题也能立刻分清是 Core 的锅还是界面的锅。
/// </summary>
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintHelp();
            return 0;
        }

        LauncherHost.Initialize(AppPaths.Default());
        LauncherHost.Paths.Ensure();

        try
        {
            return args[0].ToLowerInvariant() switch
            {
                "doctor" => await DoctorAsync(),
                "java" => Java(args),
                "versions" => Versions(),
                "instances" => Instances(),
                "manifest" => await ManifestAsync(args),
                "install" => await InstallAsync(args),
                "install-java" => await InstallJavaAsync(args),
                "create" => Create(args),
                "set" => Set(args),
                "delete" => Delete(args),
                "account" => Account(),
                "login" => await LoginAsync(args),
                "logout" => Logout(),
                "launch" => await LaunchAsync(args),
                _ => Unknown(args[0])
            };
        }
        catch (Exception ex)
        {
            Fail(ex.Message);
            if (Environment.GetEnvironmentVariable("STARFALL_DEBUG") == "1")
                Console.Error.WriteLine(ex);
            return 1;
        }
    }

    // ------------------------------------------------------------------ 诊断

    private static Task<int> DoctorAsync()
    {
        Header("环境诊断");

        Row("操作系统", $"{Environment.OSVersion.VersionString} / {PlatformInfo.MinecraftOsName}");
        Row("架构", $"{PlatformInfo.MinecraftArch} ({(Environment.Is64BitProcess ? "64 位进程" : "32 位进程")})");
        Row("运行时", $".NET {Environment.Version}");
        Row("数据目录", LauncherHost.Paths.Root);
        Row("游戏目录", LauncherHost.Paths.MinecraftDir);
        Row("缓存目录", LauncherHost.Paths.CacheDir);
        Row("管理员权限", SystemIntegration.IsElevated ? "是" : "否");

        var total = MemoryAdvisor.GetTotalPhysicalMemoryMb();
        var available = MemoryAdvisor.GetAvailablePhysicalMemoryMb();
        Row("物理内存", $"总计 {total} MB / 可用 {available} MB");
        Row("建议分配", $"{MemoryAdvisor.GetRecommendedMemory()} MB");

        Console.WriteLine();
        Console.WriteLine("Java：" + (JavaService.DetectAll().Count == 0 ? "未找到" : ""));
        foreach (var java in JavaService.DetectAll())
            Row($"  Java {java.MajorVersion}", java.Path);

        Console.WriteLine();
        Console.WriteLine("关键运行库检查：");
        foreach (var lib in new[] { "libGL.so.1", "libX11.so.6", "libXrandr.so.2", "libXcursor.so.1", "libopenal.so.1" })
            Row($"  {lib}", LocateLibrary(lib) ?? "缺失（启动游戏可能失败）");

        return Task.FromResult(0);
    }

    /// <summary>用 ldconfig 查系统共享库，比 File.Exists 更可靠（库可能在任何搜索路径里）。</summary>
    private static string? LocateLibrary(string name)
    {
        if (PlatformInfo.IsWindows) return null;
        var output = SystemIntegration.RunCapture("ldconfig", "-p");
        foreach (var line in output.Split('\n'))
        {
            if (line.Contains(name, StringComparison.Ordinal))
                return line.Trim();
        }
        return null;
    }

    // ------------------------------------------------------------------ Java

    private static int Java(string[] args)
    {
        Header("Java 探测");

        if (args.Length > 1 && args[1] == "--scan")
        {
            var result = JavaService.ScanAllDrivesAsync(new Progress<JavaScanProgress>(
                p => Console.Write($"\r{p.Message}  ({p.Fraction:P0})".PadRight(60)))).GetAwaiter().GetResult();
            Console.WriteLine();
        }

        var list = JavaService.DetectAll();
        if (list.Count == 0)
        {
            Warn("没有找到任何 Java。可以执行 `starfall-cli install-java <版本>`，或手动装一个 JDK。");
            return 0;
        }

        foreach (var java in list)
        {
            Row($"Java {java.MajorVersion}", java.Version);
            Row("  路径", java.Path);
        }

        Console.WriteLine();
        Row("Minecraft 1.21.4 需要", $"Java {JavaService.RequiredMajorVersion("1.21.4")}");
        Row("Minecraft 1.20.1 需要", $"Java {JavaService.RequiredMajorVersion("1.20.1")}");
        Row("Minecraft 1.16.5 需要", $"Java {JavaService.RequiredMajorVersion("1.16.5")}");
        return 0;
    }

    // ------------------------------------------------------------------ 版本 / 实例

    private static int Versions()
    {
        Header("本地版本");
        var dir = LauncherHost.Paths.VersionsDir;
        if (!Directory.Exists(dir))
        {
            Warn("还没有安装任何版本。用 `starfall-cli install 1.21.4` 装一个。");
            return 0;
        }

        foreach (var versionDir in Directory.GetDirectories(dir).OrderBy(d => d))
        {
            var id = Path.GetFileName(versionDir);
            var jar = Path.Combine(versionDir, $"{id}.jar");
            var json = Path.Combine(versionDir, $"{id}.json");
            var state = File.Exists(jar) && File.Exists(json) ? "完整" : "缺文件";
            Row(id, GetDirectorySizeMb(versionDir) + " MB  ·  " + state);
        }
        return 0;
    }

    private static int Instances()
    {
        Header("实例列表");
        var store = new InstanceStore(LauncherHost.Paths.InstancesDir);
        var list = store.List();
        if (list.Count == 0)
        {
            Warn("还没有实例。用 `starfall-cli create 我的世界 1.21.4` 建一个。");
            return 0;
        }

        foreach (var instance in list)
        {
            Row(instance.Id, instance.Label);
            Row("  版本", instance.VersionId);
            Row("  加载器", instance.Loader);
            Row("  内存", instance.MemoryMb > 0 ? instance.MemoryMb + " MB" : "自动");
        }
        return 0;
    }

    private static async Task<int> ManifestAsync(string[] args)
    {
        Header("版本清单");
        var refresh = args.Contains("--refresh");
        var service = NewMinecraftService();
        var manifest = await service.ManifestAsync(refresh);
        var latest = manifest.TryGetProperty("latest", out var l) ? l : default;
        if (latest.ValueKind == JsonValueKind.Object)
        {
            Row("最新正式版", latest.GetProperty("release").GetString() ?? "?");
            Row("最新快照", latest.GetProperty("snapshot").GetString() ?? "?");
        }

        var versions = service.AvailableVersions();
        Console.WriteLine();
        Row("可用版本数", versions.Count.ToString());
        Row("最近 8 个", string.Join(", ", versions.Take(8).Select(v => v["id"])));
        return 0;
    }

    // ------------------------------------------------------------------ 安装 / 创建 / 启动

    private static async Task<int> InstallAsync(string[] args)
    {
        if (args.Length < 2)
        {
            Fail("用法: starfall-cli install <版本号>   例如 install 1.21.4");
            return 1;
        }

        var versionId = args[1];
        Header($"安装 Minecraft {versionId}");
        var service = NewMinecraftService();

        var lastPercent = -1;
        await service.InstallVersionAsync(versionId, (stage, done, total) =>
        {
            var percent = total == 0 ? 0 : (int)(done * 100.0 / total);
            if (percent == lastPercent && done != total) return;
            lastPercent = percent;
            Console.Write($"\r{stage}  {done}/{total}  {percent}%".PadRight(70));
        });
        Console.WriteLine();
        Ok("安装完成");
        return 0;
    }

    /// <summary>
    /// 下载并安装指定大版本的 Temurin JDK。
    /// 这条路径会真正走一遍：Adoptium 平台查询 → 多线程下载 → SHA-256 校验 → tar.gz 解压 → 补 +x。
    /// </summary>
    private static async Task<int> InstallJavaAsync(string[] args)
    {
        if (args.Length < 2 || !int.TryParse(args[1], out var major))
        {
            Fail("用法: starfall-cli install-java <主版本>   例如 install-java 21");
            return 1;
        }

        Header($"安装 Temurin JDK {major}");
        var option = await JavaService.GetDownloadOptionAsync(major);
        if (option == null)
        {
            Fail($"Adoptium 上没有 Java {major} 的可用构建");
            return 1;
        }

        Row("版本", option.Version);
        Row("文件", option.FileName);
        Row("大小", $"{option.Size / 1024 / 1024} MB");
        Row("地址", option.DownloadUrl);

        var item = JavaService.CreateDownloadItem(option);
        var last = -1;
        await DownloadService.DownloadManyAsync([item], LauncherHost.Settings.Data.DownloadWorkers,
            (stage, done, total) =>
            {
                var percent = total == 0 ? 0 : (int)(done * 100.0 / total);
                if (percent == last) return;
                last = percent;
                Console.Write($"\r{stage}  {percent}%".PadRight(60));
            });
        Console.WriteLine();

        var info = await JavaService.InstallDownloadedAsync(option);
        Ok($"已安装 Java {info.MajorVersion}");
        Row("路径", info.Path);
        return 0;
    }

    private static int Create(string[] args)
    {
        if (args.Length < 3)
        {
            Fail("用法: starfall-cli create <名称> <版本号>   例如 create 生存 1.21.4");
            return 1;
        }

        var name = args[1];
        var mcVersion = args[2];
        var id = Slugify(name);

        var store = new InstanceStore(LauncherHost.Paths.InstancesDir);
        if (store.List().Any(i => i.Id == id))
        {
            Fail($"实例 {id} 已存在");
            return 1;
        }

        var instance = new Instance
        {
            Id = id,
            Name = name,
            VersionId = mcVersion,
            McVersion = mcVersion,
            Loader = "vanilla",
            MemoryMb = 0
        };
        var root = store.Create(instance);
        Ok($"已创建实例 {id}");
        Row("目录", root);
        Row("下一步", $"starfall-cli launch {id}");
        return 0;
    }

    private static Instance? Resolve(string key, InstanceStore store)
    {
        // 允许用 id 或实例名指定，省得用户去翻目录名
        return store.List().FirstOrDefault(i =>
                   string.Equals(i.Id, key, StringComparison.OrdinalIgnoreCase))
               ?? store.List().FirstOrDefault(i =>
                   string.Equals(i.Name, key, StringComparison.OrdinalIgnoreCase));
    }

    private static int Set(string[] args)
    {
        if (args.Length < 2)
        {
            Fail("用法: starfall-cli set <实例> [--memory 4096] [--java /path/to/java] [--jvm \"-XX:+UseG1GC\"]");
            return 1;
        }

        var store = new InstanceStore(LauncherHost.Paths.InstancesDir);
        var instance = Resolve(args[1], store);
        if (instance == null)
        {
            Fail($"找不到实例 {args[1]}");
            return 1;
        }

        Header($"修改实例 {instance.Name}");

        for (var i = 2; i < args.Length; i++)
        {
            var value = i + 1 < args.Length ? args[i + 1] : "";
            switch (args[i])
            {
                case "--memory":
                    if (!int.TryParse(value, out var memory))
                    {
                        Fail("--memory 需要整数（MB）");
                        return 1;
                    }
                    instance.MemoryMb = Math.Clamp(memory, 0, 131072);
                    i++;
                    break;
                case "--java":
                    instance.JavaPath = value;
                    i++;
                    break;
                case "--jvm":
                    instance.JvmArguments = value;
                    i++;
                    break;
                case "--dir":
                    instance.CustomGameDir = value;
                    i++;
                    break;
            }
        }

        InstanceStore.WriteMetadata(
            Path.Combine(LauncherHost.Paths.InstancesDir, instance.Id), instance);

        Row("内存", instance.MemoryMb > 0 ? $"{instance.MemoryMb} MB" : "跟随全局");
        Row("Java", string.IsNullOrWhiteSpace(instance.JavaPath) ? "按版本要求自动选" : instance.JavaPath);
        Row("额外 JVM 参数", string.IsNullOrWhiteSpace(instance.JvmArguments) ? "无" : instance.JvmArguments);
        Row("游戏目录", string.IsNullOrWhiteSpace(instance.CustomGameDir) ? "实例目录" : instance.CustomGameDir);
        Ok("已保存");
        return 0;
    }

    private static int Delete(string[] args)
    {
        if (args.Length < 2)
        {
            Fail("用法: starfall-cli delete <实例>");
            return 1;
        }

        var store = new InstanceStore(LauncherHost.Paths.InstancesDir);
        var instance = Resolve(args[1], store);
        if (instance == null)
        {
            Fail($"找不到实例 {args[1]}");
            return 1;
        }

        Header($"删除实例 {instance.Name}");
        Row("实例目录", Path.Combine(LauncherHost.Paths.InstancesDir, instance.Id));
        Row("版本", instance.VersionId);

        try
        {
            InstanceDeletionService.Delete(LauncherHost.Paths, LauncherHost.Settings.Data, instance);
        }
        catch (Exception ex)
        {
            Fail("删除失败：" + ex.Message);
            return 1;
        }

        var stillThere = Directory.Exists(Path.Combine(LauncherHost.Paths.InstancesDir, instance.Id));
        if (stillThere)
        {
            Fail("删除后目录仍然存在");
            return 1;
        }

        Ok("已删除");
        var remaining = new InstanceStore(LauncherHost.Paths.InstancesDir).List().Count;
        Row("剩余实例", remaining.ToString());
        return 0;
    }

    // ------------------------------------------------------------------ 账号

    private static int Account()
    {
        Header("当前账号");
        var data = LauncherHost.Settings.Data;

        if (data.AuthMode == AuthModes.Microsoft && !string.IsNullOrEmpty(data.AuthUuid))
        {
            Row("模式", "正版");
            Row("玩家", string.IsNullOrEmpty(data.AuthPlayerName) ? data.PlayerName : data.AuthPlayerName);
            Row("UUID", data.AuthUuid);
        }
        else
        {
            Row("模式", "离线");
            Row("玩家", data.PlayerName);
        }

        var accounts = MicrosoftAuthService.GetAccounts();
        if (accounts.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine("已登录的正版账户：");
            foreach (var item in accounts)
            {
                var mark = item.Id == data.ActiveMicrosoftAccountId ? "*" : " ";
                Row($"  {mark} {item.PlayerName}", item.Uuid);
            }
        }

        return 0;
    }

    /// <summary>
    /// 正版登录。走回环回调，端口由内核分配——所以不占特权端口，Linux 普通用户也能用。
    /// 没有图形界面时也能跑：链接会打印出来，在任何浏览器里打开都行（回调回到本机端口）。
    /// </summary>
    private static async Task<int> LoginAsync(string[] args)
    {
        Header("正版登录");

        var minutes = 5;
        var index = Array.IndexOf(args, "--timeout");
        if (index >= 0 && index + 1 < args.Length && int.TryParse(args[index + 1], out var parsed))
            minutes = Math.Clamp(parsed, 1, 30);

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(minutes));
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        try
        {
            var profile = await MicrosoftAuthService.LoginWithBrowserAsync(url =>
            {
                Console.WriteLine("请在浏览器中打开下面的地址完成授权（已尝试自动打开）：");
                Console.WriteLine();
                Console.WriteLine("  " + url);
                Console.WriteLine();
                Console.WriteLine($"回调地址：http://localhost（本机监听，无需管理员权限）。{minutes} 分钟内有效。");
                Console.WriteLine();
            }, cts.Token);

            Console.WriteLine();
            Row("登录成功", profile.Name);
            Row("UUID", profile.Uuid);
            Row("已保存", LauncherHost.Paths.Root);
            return 0;
        }
        catch (OperationCanceledException)
        {
            Fail("登录已取消");
            return 1;
        }
    }

    private static int Logout()
    {
        Header("退出正版登录");
        var data = LauncherHost.Settings.Data;
        var current = data.ActiveMicrosoftAccountId;

        if (!string.IsNullOrEmpty(current))
            MicrosoftAuthService.RemoveAccount(current);

        data = LauncherHost.Settings.Data;
        if (data.AuthMode == AuthModes.Microsoft)
        {
            data.AuthMode = AuthModes.Offline;
            data.AuthUuid = "";
            data.AuthAccessToken = "";
            data.AuthPlayerName = "";
            LauncherHost.Settings.Save();
        }

        Row("当前模式", "离线");
        Row("玩家", data.PlayerName);
        return 0;
    }

    private static async Task<int> LaunchAsync(string[] args)
    {
        if (args.Length < 2)
        {
            Fail("用法: starfall-cli launch <实例ID或名称> [--dry-run]");
            return 1;
        }

        var key = args[1];
        var dryRun = args.Contains("--dry-run");

        var store = new InstanceStore(LauncherHost.Paths.InstancesDir);
        var instance = store.List().FirstOrDefault(i =>
            string.Equals(i.Id, key, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(i.Name, key, StringComparison.OrdinalIgnoreCase));

        if (instance == null)
        {
            Fail($"找不到实例 {key}，先运行 `starfall-cli instances` 看看有哪些");
            return 1;
        }

        Header($"启动 {instance.Label}");
        var service = NewMinecraftService();

        // 1) 依赖文件是否齐
        var missing = await service.PrepareLaunchAsync(instance);
        if (missing.Count > 0)
        {
            Warn($"缺少 {missing.Count} 个文件，先补齐（首次启动会下载数百 MB）");
            var last = -1;
            await DownloadService.DownloadManyAsync(missing, LauncherHost.Settings.Data.DownloadWorkers,
                (stage, done, total) =>
                {
                    var percent = total == 0 ? 0 : (int)(done * 100.0 / total);
                    if (percent == last) return;
                    last = percent;
                    Console.Write($"\r{stage}  {done}/{total}  {percent}%".PadRight(70));
                });
            Console.WriteLine();
        }

        // 2) 拼命令
        var (java, cmdArgs, cwd, offline) = service.BuildCommand(instance);
        Row("Java", java);
        Row("工作目录", cwd);
        Row("会话模式", offline ? "离线" : "正版");
        Row("参数数量", cmdArgs.Count.ToString());

        if (dryRun)
        {
            Console.WriteLine();
            Console.WriteLine("干跑模式，完整命令如下：");
            Console.WriteLine();
            Console.WriteLine(Quote(java) + " " + string.Join(" ", cmdArgs.Select(Quote)));
            return 0;
        }

        // 3) 真启动
        Console.WriteLine();
        Ok("正在启动游戏，日志会实时输出（Ctrl+C 结束）");
        Console.WriteLine(new string('-', 70));

        var psi = new ProcessStartInfo(java)
        {
            WorkingDirectory = cwd,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in cmdArgs) psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi) ?? throw new Exception("无法创建游戏进程");
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
            SystemIntegration.KillProcessTree(process.Id);
        };

        var stdout = PumpAsync(process.StandardOutput, cts.Token);
        var stderr = PumpAsync(process.StandardError, cts.Token);
        await Task.WhenAll(stdout, stderr);
        process.WaitForExit();

        Console.WriteLine(new string('-', 70));
        Row("退出码", process.ExitCode.ToString());
        return process.ExitCode;
    }

    private static async Task PumpAsync(StreamReader reader, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(token);
                if (line == null) break;
                Console.WriteLine("  " + line);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    // ------------------------------------------------------------------ 小工具

    private static MinecraftService NewMinecraftService() => new(LauncherHost.Paths, LauncherHost.Settings);

    private static string Slugify(string name)
    {
        var sb = new StringBuilder();
        foreach (var ch in name.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(ch);
            else if (ch is ' ' or '-' or '_') sb.Append('-');
        }
        var slug = sb.ToString().Trim('-');
        return string.IsNullOrEmpty(slug) ? "instance-" + Guid.NewGuid().ToString("N")[..6] : slug;
    }

    private static string Quote(string value)
        => value.Contains(' ') || value.Contains('\t') ? $"\"{value}\"" : value;

    private static long GetDirectorySizeMb(string dir)
    {
        try
        {
            return new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) / 1024 / 1024;
        }
        catch
        {
            return 0;
        }
    }

    private static void Header(string title)
    {
        Console.WriteLine();
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine($"== {title} ".PadRight(70, '='));
        Console.ResetColor();
        Console.WriteLine();
    }

    private static void Row(string key, string value)
    {
        Console.ForegroundColor = ConsoleColor.DarkGray;
        Console.Write($"{key,-24}");
        Console.ResetColor();
        Console.WriteLine(value);
    }

    private static void Ok(string message)
    {
        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine("✓ " + message);
        Console.ResetColor();
    }

    private static void Warn(string message)
    {
        Console.ForegroundColor = ConsoleColor.Yellow;
        Console.WriteLine("! " + message);
        Console.ResetColor();
    }

    private static void Fail(string message)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.Error.WriteLine("✗ " + message);
        Console.ResetColor();
    }

    private static int Unknown(string command)
    {
        Fail($"未知命令: {command}");
        PrintHelp();
        return 2;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
            星落 LaunCher · 命令行版（跨平台内核验证工具）

            用法: starfall-cli <命令> [参数]

              doctor                    检查系统环境、Java、图形运行库
              java [--scan]             列出可用 Java，--scan 走完整扫描流程
              versions                  列出已安装的游戏版本
              instances                 列出实例
              manifest [--refresh]      查看 Mojang 版本清单
              install <版本号>          下载并安装指定版本
              install-java <主版本>     下载并安装 Temurin JDK（如 21）
              create <名称> <版本号>    创建实例
              set <实例> [--memory MB] [--java 路径] [--jvm "参数"] [--dir 目录]
                                        修改实例级设置（0/留空 = 跟随全局）
              delete <实例>             删除实例（版本文件无其他实例引用时一并删除）
              account                   查看当前使用的账号
              login [--timeout 分钟]    发起正版登录（打印授权链接，无界面也能用）
              logout                    退出正版，切回离线
              launch <实例> [--dry-run] 启动实例，--dry-run 只打印命令不执行

            环境变量:
              STARFALL_DEBUG=1          出错时打印完整堆栈
            """);
    }
}
