using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using QuartzLauncher.Platform;

namespace QuartzLauncher.Services;

/// <summary>
/// 启动前内存优化：把可回收的页缓存还给系统，给游戏腾地方。
///
/// 平台差异很大，所以这里是分叉实现：
///   Windows —— EmptyWorkingSet 裁剪各进程工作集 + NtSetSystemInformation 清空备用列表（需管理员）
///   Linux   —— 只有 root 能写 /proc/sys/vm/drop_caches；普通用户没有可做的部分，
///              直接跳过，改由 MemoryAdvisor 的「建议内存」承担实际作用，不做无意义的假动作
///
/// 注意：这个操作会显著拖慢启动，只在内存紧张时建议开启。
/// </summary>
public static class SystemMemoryOptimizer
{
    [SupportedOSPlatform("windows")]
    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    [SupportedOSPlatform("windows")]
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr minimumWorkingSetSize, IntPtr maximumWorkingSetSize);

    [SupportedOSPlatform("windows")]
    [DllImport("ntdll.dll")]
    private static extern int NtSetSystemInformation(int systemInformationClass, IntPtr systemInformation, int systemInformationLength);

    private const int SystemMemoryListInformation = 0x50;
    private const int MemoryPurgeStandbyList = 4;

    /// <summary>当前平台是否有可执行的优化动作。界面据此决定是否显示这个开关。</summary>
    public static bool IsSupported => PlatformInfo.IsWindows;

    public static bool IsAdministrator => SystemIntegration.IsElevated;

    /// <summary>执行内存优化，返回释放的物理内存（MB）。</summary>
    public static Task<long> OptimizeAsync(IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        => Task.Run(() =>
        {
            var before = MemoryInfo.AvailablePhysicalMb;

            if (PlatformInfo.IsWindows)
            {
                progress?.Report("正在整理进程工作集...");
                TrimWorkingSets(cancellationToken);

                progress?.Report("正在清空系统备用内存...");
                PurgeStandbyList();
            }
            else
            {
                progress?.Report("正在回收页缓存（需要 root 权限）...");
                MemoryInfo.TryReleaseStandbyMemory();
            }

            var after = MemoryInfo.AvailablePhysicalMb;
            return Math.Max(0, after - before);
        }, cancellationToken);

    [SupportedOSPlatform("windows")]
    private static void TrimWorkingSets(CancellationToken cancellationToken)
    {
        foreach (var process in Process.GetProcesses())
        {
            if (cancellationToken.IsCancellationRequested) return;
            try
            {
                var handle = process.Handle;
                if (handle == IntPtr.Zero) continue;
                if (!EmptyWorkingSet(handle))
                    SetProcessWorkingSetSize(handle, new IntPtr(-1), new IntPtr(-1));
            }
            catch
            {
                // 权限不足的进程直接跳过
            }
            finally
            {
                process.Dispose();
            }
        }

        try
        {
            EmptyWorkingSet(Process.GetCurrentProcess().Handle);
        }
        catch
        {
        }
    }

    [SupportedOSPlatform("windows")]
    private static void PurgeStandbyList()
    {
        if (!IsAdministrator) return;
        try
        {
            var size = sizeof(int);
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.WriteInt32(buffer, MemoryPurgeStandbyList);
                NtSetSystemInformation(SystemMemoryListInformation, buffer, size);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch
        {
        }
    }
}
