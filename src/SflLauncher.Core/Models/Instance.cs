namespace SflLauncher.Core.Models;

/// <summary>一个启动实例（对应一个 Minecraft 版本 + 独立存档目录）。</summary>
public sealed class Instance
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public string McVersion { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastPlayedAt { get; set; }

    /// <summary>覆盖全局设置：分配内存（MB）。</summary>
    public int? MemoryMb { get; set; }

    /// <summary>覆盖全局设置：Java 路径。</summary>
    public string? JavaPath { get; set; }

    /// <summary>覆盖全局设置：离线用户名。</summary>
    public string? Username { get; set; }
}
