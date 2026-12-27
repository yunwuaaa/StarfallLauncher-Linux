namespace SflLauncher.Core.Services;

/// <summary>启动器数据目录与游戏目录的路径约定（XDG 风格）。</summary>
public sealed class SflPaths
{
    public string Home { get; }
    public string DataDir { get; }

    public SflPaths(string? dataDir = null)
    {
        Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        DataDir = dataDir ?? Path.Combine(
            string.IsNullOrWhiteSpace(xdg) ? Path.Combine(Home, ".local", "share") : xdg,
            "sfl-linux");
    }

    public string SettingsFile => Path.Combine(DataDir, "settings.json");
    public string InstancesFile => Path.Combine(DataDir, "instances.json");
    public string JavaDir => Path.Combine(DataDir, "java");
    public string DefaultGameDirectory => Path.Combine(Home, ".minecraft");

    public void EnsureDataDirs()
    {
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(JavaDir);
    }
}
