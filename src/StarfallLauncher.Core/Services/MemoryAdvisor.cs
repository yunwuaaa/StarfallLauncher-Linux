using QuartzLauncher.Models;
using QuartzLauncher.Platform;

namespace QuartzLauncher.Services;

/// <summary>
/// 内存建议。原实现直接 DllImport kernel32 的 GlobalMemoryStatusEx，
/// 现在统一走 <see cref="MemoryInfo"/>（Windows 用同一套 API，Linux 读 /proc/meminfo）。
/// </summary>
public static class MemoryAdvisor
{
    private const int MinMemoryMb = 1024;
    private const double MaxUsageRatio = 0.95;

    public static long GetTotalPhysicalMemoryMb()
    {
        var total = MemoryInfo.TotalPhysicalMb;
        return total > 0 ? total : 8192;
    }

    public static long GetAvailablePhysicalMemoryMb() => MemoryInfo.AvailablePhysicalMb;

    public static int GetRecommendedMemory(string? versionId = null, int modCount = 0)
    {
        var totalMb = GetTotalPhysicalMemoryMb();
        var maxAllowed = (int)(totalMb * MaxUsageRatio);
        var baseMemory = versionId switch
        {
            null => 2048,
            var v when v.StartsWith("1.2") => 3072,
            var v when v.StartsWith("1.1") => 2048,
            var v when v.StartsWith("1.0") => 1536,
            _ => 2048
        };

        if (modCount > 50) baseMemory += 2048;
        else if (modCount > 20) baseMemory += 1024;
        else if (modCount > 10) baseMemory += 512;

        var recommended = Math.Clamp(baseMemory, MinMemoryMb, maxAllowed);
        recommended = (recommended / 512) * 512;
        return recommended;
    }

    public static int ApplyAutoMemory(Settings settings, string? versionId = null, int modCount = 0)
    {
        if (!settings.AutoMemory) return settings.MemoryMb;

        var recommended = GetRecommendedMemory(versionId, modCount);
        settings.MemoryMb = recommended;
        return recommended;
    }
}
