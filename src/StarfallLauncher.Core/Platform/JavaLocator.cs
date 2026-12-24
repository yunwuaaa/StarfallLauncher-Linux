using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Runtime.Versioning;
using QuartzLauncher.Models;

namespace QuartzLauncher.Platform;

/// <summary>
/// Java 发现与探测。
///
/// 原实现（JavaService）只认三处：Program Files、注册表 Adoptium 键、PATH 里的 java.exe。
/// 这三处在 Linux 上全部失效，所以这里按平台分叉：
///   Windows —— 保留注册表 + Program Files 扫描
///   Linux   —— JAVA_HOME / PATH / 发行版 JVM 目录 / SDKMAN / asdf / JetBrains 自带 JBR
///   macOS   —— /Library/Java/JavaVirtualMachines + Homebrew 前缀
/// 顺便把 <c>java -XshowSettings:properties</c> 的探测逻辑也收在这里，避免各调用方重复实现。
/// </summary>
public static class JavaLocator
{
    /// <summary>探测一个 java 可执行文件，返回版本信息；不可用时返回 null。</summary>
    public static JavaInfo? Probe(string javaPath)
    {
        if (string.IsNullOrWhiteSpace(javaPath) || !File.Exists(javaPath)) return null;

        // 从版本目录名快速取主版本，失败再真正跑一次 java -version
        var output = SystemIntegration.RunCapture(javaPath, "-version");
        if (string.IsNullOrWhiteSpace(output))
            output = SystemIntegration.RunCapture(javaPath, "-XshowSettings:properties", "-version");

        if (ParseVersion(output) is not { } version) return null;

        return new JavaInfo
        {
            Path = javaPath,
            Version = version.VersionString,
            MajorVersion = version.Major
        };
    }

    private static (int Major, string VersionString)? ParseVersion(string output)
    {
        // 输出形如：openjdk version "21.0.4" 2024-07-16
        var quoted = Regex.Match(output, "version\\s+\"([^\"]+)\"");
        var raw = quoted.Success ? quoted.Groups[1].Value : "";
        if (string.IsNullOrEmpty(raw))
        {
            var plain = Regex.Match(output, "^(?:openjdk|java)\\s+(\\S+)", RegexOptions.Multiline);
            if (plain.Success) raw = plain.Groups[1].Value;
        }
        if (string.IsNullOrEmpty(raw)) return null;

        // 1.8.0_392 → 8
        if (raw.StartsWith("1.", StringComparison.Ordinal))
        {
            var parts = raw.Split('.');
            if (parts.Length > 1 && int.TryParse(parts[1], out var legacy)) return (legacy, raw);
        }

        var majorText = raw.Split('.', '-', '+')[0];
        if (!int.TryParse(majorText, out var major)) return null;
        return (major, raw);
    }

    /// <summary>
    /// 枚举系统上所有可用 Java，去重后按主版本倒序。
    /// </summary>
    public static List<JavaInfo> DiscoverAll()
    {
        var candidates = new List<string>();
        candidates.AddRange(CandidateExecutables());

        var result = new List<JavaInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in candidates)
        {
            var full = SafeFullPath(path);
            if (full == null || !seen.Add(full)) continue;
            var info = Probe(full);
            if (info != null) result.Add(info);
        }
        return result.OrderByDescending(i => i.MajorVersion).ToList();
    }

    /// <summary>按 Java 主版本挑一个最合适的。</summary>
    public static JavaInfo? FindFor(int requiredMajor)
    {
        var all = DiscoverAll();
        if (all.Count == 0) return null;
        // 优先精确匹配，其次用更高的版本（Java 向下兼容）
        return all.FirstOrDefault(j => j.MajorVersion == requiredMajor)
               ?? all.FirstOrDefault(j => j.MajorVersion > requiredMajor)
               ?? all[0];
    }

    private static IEnumerable<string> CandidateExecutables()
    {
        var exe = PlatformInfo.JavaExecutableName;

        // 1) JAVA_HOME
        var javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrWhiteSpace(javaHome))
            yield return Path.Combine(javaHome, "bin", exe);

        // 2) PATH
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            yield return Path.Combine(dir, exe);
        }

        if (PlatformInfo.IsWindows)
        {
            foreach (var home in WindowsJavaHomes()) yield return Path.Combine(home, "bin", exe);
            yield break;
        }

        // 3) 发行版 / 手动安装的 JVM 目录
        var roots = PlatformInfo.IsMacOS
            ? new[]
            {
                "/Library/Java/JavaVirtualMachines",
                "/opt/homebrew/opt",
                "/usr/local/opt"
            }
            : new[]
            {
                "/usr/lib/jvm",
                "/usr/lib64/jvm",
                "/usr/java",
                "/opt/java",
                "/opt/jdk",
                "/opt"
            };

        foreach (var root in roots)
        {
            foreach (var home in EnumerateJavaHomes(root)) yield return Path.Combine(home, "bin", exe);
        }

        // 4) 用户级 SDK 管理器
        var user = PlatformInfo.HomeDir;
        foreach (var root in new[]
                 {
                     Path.Combine(user, ".sdkman", "candidates", "java"),
                     Path.Combine(user, ".asdf", "installs", "java"),
                     Path.Combine(user, ".jdks"),
                     Path.Combine(user, ".gradle", "jdks")
                 })
        {
            foreach (var home in EnumerateJavaHomes(root)) yield return Path.Combine(home, "bin", exe);
        }

        // 5) IDE 自带的 JBR（JetBrains 用户机器上几乎必有）
        foreach (var root in new[]
                 {
                     Path.Combine(user, ".local", "share", "JetBrains"),
                     Path.Combine(user, "Applications")
                 })
        {
            foreach (var home in EnumerateJavaHomes(root, maxDepth: 4)) yield return Path.Combine(home, "bin", exe);
        }
    }

    /// <summary>
    /// 在目录下找「看起来是 JDK 根」的目录（含 bin/java 或 release 文件）。
    /// 深度限制避免把整个 /opt 扫穿。
    /// </summary>
    private static IEnumerable<string> EnumerateJavaHomes(string root, int maxDepth = 3)
    {
        if (!Directory.Exists(root)) yield break;

        var queue = new Queue<(string Path, int Depth)>();
        queue.Enqueue((root, 0));
        while (queue.Count > 0)
        {
            var (dir, depth) = queue.Dequeue();
            if (IsJavaHome(dir)) yield return dir;
            if (depth >= maxDepth) continue;

            string[] children;
            try { children = Directory.GetDirectories(dir); }
            catch { continue; }

            foreach (var child in children)
            {
                var name = Path.GetFileName(child);
                // 跳过明显无关的大目录，保持扫描轻量
                if (name is ".git" or "node_modules" or "proc" or "sys") continue;
                queue.Enqueue((child, depth + 1));
            }
        }
    }

    private static bool IsJavaHome(string dir)
    {
        try
        {
            if (File.Exists(Path.Combine(dir, "bin", PlatformInfo.JavaExecutableName))) return true;
            return File.Exists(Path.Combine(dir, "release"));
        }
        catch
        {
            return false;
        }
    }

    private static IEnumerable<string> WindowsJavaHomes()
    {
        // 注册表优先；无权限读注册表时静默跳过
        if (OperatingSystem.IsWindows())
        {
            foreach (var home in WindowsRegistryHomes()) yield return home;
        }

        foreach (var programFiles in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
                 })
        {
            if (string.IsNullOrWhiteSpace(programFiles)) continue;
            foreach (var vendor in new[]
                     {
                         "Eclipse Adoptium", "Java", "Microsoft", "Amazon Corretto",
                         "Zulu", "BellSoft", "Semeru", "GraalVM"
                     })
            {
                var dir = Path.Combine(programFiles, vendor);
                foreach (var home in EnumerateJavaHomes(dir, maxDepth: 2)) yield return home;
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private static IEnumerable<string> WindowsRegistryHomes()
    {
        if (!PlatformInfo.IsWindows) yield break;

        var bases = new[]
        {
            @"SOFTWARE\Eclipse Adoptium\JDK",
            @"SOFTWARE\Eclipse Adoptium\JRE",
            @"SOFTWARE\JavaSoft\JDK",
            @"SOFTWARE\JavaSoft\Java Development Kit",
            @"SOFTWARE\Microsoft\JDK"
        };

        foreach (var basePath in bases)
        {
            foreach (var view in new[] { Microsoft.Win32.RegistryView.Registry64, Microsoft.Win32.RegistryView.Registry32 })
            {
                using var baseKey = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, view);
                using var vendorKey = baseKey.OpenSubKey(basePath);
                if (vendorKey == null) continue;

                foreach (var versionName in vendorKey.GetSubKeyNames())
                {
                    using var versionKey = vendorKey.OpenSubKey(versionName);
                    var home = versionKey?.GetValue("Path") as string
                               ?? versionKey?.GetValue("JavaHome") as string;
                    if (!string.IsNullOrWhiteSpace(home)) yield return home;
                }
            }
        }
    }

    private static string? SafeFullPath(string path)
    {
        try
        {
            return File.Exists(path) ? Path.GetFullPath(path) : null;
        }
        catch
        {
            return null;
        }
    }
}
