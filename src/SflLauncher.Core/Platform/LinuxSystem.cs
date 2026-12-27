using System.Runtime.InteropServices;

using System.Runtime.Versioning;

namespace SflLauncher.Core.Platform;

/// <summary>Linux 平台相关的小工具：内存、架构、执行权限。</summary>
[SupportedOSPlatform("linux")]
public static class LinuxSystem
{
    /// <summary>读取 /proc/meminfo 的可用内存（MB）。读不到返回 0。</summary>
    public static long GetAvailableMemoryMb()
    {
        var kb = ReadMemInfo("MemAvailable") ?? ReadMemInfo("MemFree") ?? 0;
        return kb / 1024;
    }

    public static long GetTotalMemoryMb()
    {
        var kb = ReadMemInfo("MemTotal") ?? 0;
        return kb / 1024;
    }

    private static long? ReadMemInfo(string key)
    {
        try
        {
            foreach (var line in File.ReadLines("/proc/meminfo"))
            {
                if (!line.StartsWith(key + ":", StringComparison.Ordinal)) continue;
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && long.TryParse(parts[1], out var value)) return value;
            }
        }
        catch
        {
            // 非 Linux 或权限异常时忽略
        }

        return null;
    }

    public static string GetKernelRelease()
    {
        try
        {
            return File.ReadAllText("/proc/sys/kernel/osrelease").Trim();
        }
        catch
        {
            return Environment.OSVersion.Version.ToString();
        }
    }

    /// <summary>Adoptium 需要的架构名。</summary>
    public static string GetAdoptiumArch() => RuntimeInformation.ProcessArchitecture switch
    {
        Architecture.X64 => "x64",
        Architecture.Arm64 => "aarch64",
        Architecture.X86 => "x86",
        Architecture.Arm => "arm",
        _ => "x64"
    };

    /// <summary>Minecraft version JSON 的 os.arch 取值。</summary>
    public static string GetMinecraftArch() => RuntimeInformation.ProcessArchitecture switch
    {
        Architecture.X64 => "x86_64",
        Architecture.Arm64 => "arm64",
        Architecture.X86 => "x86",
        Architecture.Arm => "arm",
        _ => "x86_64"
    };

    public static bool IsExecutable(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            var mode = File.GetUnixFileMode(path);
            return (mode & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
        }
        catch
        {
            return false;
        }
    }

    public static void MakeExecutable(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                                      UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                                      UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
        catch
        {
            // 权限不足时忽略
        }
    }
}
