using System.Diagnostics;
using System.Text.RegularExpressions;
using SflLauncher.Core.Models;
using SflLauncher.Core.Platform;

namespace SflLauncher.Core.Services;

/// <summary>在 Linux 上探测已安装的 JDK。</summary>
public sealed class JavaDetector
{
    private readonly SflPaths _paths;

    public JavaDetector(SflPaths paths)
    {
        _paths = paths;
    }

    public IReadOnlyList<JavaInfo> DetectAll()
    {
        var candidates = new List<string>();

        var javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrWhiteSpace(javaHome))
            candidates.Add(Path.Combine(javaHome, "bin", "java"));

        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = Path.Combine(dir, "java");
            if (File.Exists(p)) candidates.Add(p);
        }

        AddJavaInSubdirs(candidates, "/usr/lib/jvm");
        AddJavaInSubdirs(candidates, "/usr/lib64/jvm");
        AddJavaInSubdirs(candidates, Path.Combine(_paths.Home, ".sdkman", "candidates", "java"));
        AddJavaInSubdirs(candidates, Path.Combine(_paths.Home, ".jdks"));
        AddJavaInSubdirs(candidates, _paths.JavaDir);

        var result = new List<JavaInfo>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var candidate in candidates)
        {
            if (!File.Exists(candidate)) continue;
            var full = Path.GetFullPath(candidate);
            if (!seen.Add(full)) continue;
            var info = Probe(full);
            if (info != null) result.Add(info);
        }

        return result.OrderByDescending(j => j.MajorVersion).ToList();
    }

    private static void AddJavaInSubdirs(List<string> candidates, string root)
    {
        try
        {
            if (!Directory.Exists(root)) return;
            foreach (var sub in Directory.EnumerateDirectories(root))
            {
                var java = Path.Combine(sub, "bin", "java");
                if (File.Exists(java)) candidates.Add(java);
            }
        }
        catch
        {
            // 目录不可读时跳过
        }
    }

    public static JavaInfo? Probe(string javaPath)
    {
        try
        {
            if (!File.Exists(javaPath)) return null;

            var psi = new ProcessStartInfo
            {
                FileName = javaPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-version");

            using var process = Process.Start(psi);
            if (process == null) return null;
            var stderr = process.StandardError.ReadToEnd();
            var stdout = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(5000))
            {
                try { process.Kill(true); } catch { }
                return null;
            }

            var text = stderr + "\n" + stdout;
            var match = Regex.Match(text, "version\\s+\"([^\"]+)\"");
            if (!match.Success) return null;

            var versionString = match.Groups[1].Value;
            var major = ParseMajor(versionString);
            if (major <= 0) return null;

            return new JavaInfo
            {
                Path = javaPath,
                MajorVersion = major,
                VersionString = versionString,
                Is64Bit = text.Contains("64-Bit", StringComparison.OrdinalIgnoreCase) || Environment.Is64BitOperatingSystem
            };
        }
        catch
        {
            return null;
        }
    }

    public static int ParseMajor(string version)
    {
        var v = version.Trim();
        if (v.StartsWith("1.", StringComparison.Ordinal))
        {
            var rest = v[2..];
            var dot = rest.IndexOfAny(new[] { '.', '_', '-' });
            var part = dot >= 0 ? rest[..dot] : rest;
            return int.TryParse(part, out var old) ? old : 0;
        }

        var end = v.IndexOfAny(new[] { '.', '-', '+' });
        var head = end >= 0 ? v[..end] : v;
        return int.TryParse(head, out var major) ? major : 0;
    }

    /// <summary>按版本要求挑选 Java：先精确匹配，再允许更高的主版本。</summary>
    public JavaInfo? FindFor(int requiredMajor)
    {
        var all = DetectAll();
        var exact = all.FirstOrDefault(j => j.MajorVersion == requiredMajor);
        if (exact != null) return exact;

        // Java 8 及更早不能跨大版本
        if (requiredMajor <= 8) return null;

        return all.Where(j => j.MajorVersion > requiredMajor)
            .OrderBy(j => j.MajorVersion)
            .FirstOrDefault();
    }
}
