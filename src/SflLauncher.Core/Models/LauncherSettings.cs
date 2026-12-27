namespace SflLauncher.Core.Models;

public sealed class LauncherSettings
{
    /// <summary>游戏目录，留空则用 ~/.minecraft。</summary>
    public string? GameDirectory { get; set; }

    /// <summary>全局 Java 路径，留空则自动探测。</summary>
    public string? JavaPath { get; set; }

    public int MemoryMb { get; set; } = 2048;

    public string Username { get; set; } = "Player";

    /// <summary>auto / official / bmclapi</summary>
    public string DownloadSource { get; set; } = "auto";

    public int DownloadThreads { get; set; } = 8;
}
