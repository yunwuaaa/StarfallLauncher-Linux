using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace QuartzLauncher.Platform;

/// <summary>
/// 物理内存查询。
/// Windows 走 GlobalMemoryStatusEx；Linux/macOS 读 /proc/meminfo 或 sysctl。
/// 原实现在 MemoryAdvisor 里直接 DllImport kernel32，抽 Core 时移到这里统一处理。
/// </summary>
public static class MemoryInfo
{
    public static long TotalPhysicalMb => PlatformInfo.IsWindows ? WindowsStatus().TotalMb : ProcmemMb("MemTotal");
    public static long AvailablePhysicalMb => PlatformInfo.IsWindows ? WindowsStatus().AvailableMb : ProcmemMb("MemAvailable");

    private static long ProcmemMb(string key)
    {
        try
        {
            if (PlatformInfo.IsLinux)
            {
                foreach (var line in File.ReadLines("/proc/meminfo"))
                {
                    if (!line.StartsWith(key + ":", StringComparison.Ordinal)) continue;
                    var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2 && long.TryParse(parts[1], out var kb)) return kb / 1024;
                }
            }
            else if (PlatformInfo.IsMacOS)
            {
                var output = SystemIntegration.RunCapture("sysctl", "-n", key == "MemTotal" ? "hw.memsize" : "hw.pagesize");
                if (long.TryParse(output.Trim(), out var bytes))
                    return key == "MemTotal" ? bytes / 1024 / 1024 : 0;
            }
        }
        catch
        {
        }
        return 0;
    }

    [SupportedOSPlatform("windows")]
    private static (long TotalMb, long AvailableMb) WindowsStatus()
    {
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref status)) return (8192, 4096);
        return ((long)(status.ullTotalPhys / 1024 / 1024), (long)(status.ullAvailPhys / 1024 / 1024));
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailableExtendedVirtual;
    }

    /// <summary>
    /// 释放页面缓存。Linux 上等价于 drop_caches，需要 root；普通用户直接跳过。
    /// </summary>
    public static bool TryReleaseStandbyMemory()
    {
        if (PlatformInfo.IsWindows) return false;
        if (!SystemIntegration.IsElevated) return false;
        try
        {
            File.WriteAllText("/proc/sys/vm/drop_caches", "1");
            return true;
        }
        catch
        {
            return false;
        }
    }
}
