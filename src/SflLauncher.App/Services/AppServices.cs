using System.Net;
using System.Text.Json;
using SflLauncher.Core.Models;
using SflLauncher.Core.Services;

namespace SflLauncher.App.Services;

/// <summary>应用级服务容器。</summary>
public sealed class AppServices
{
    public SflPaths Paths { get; }
    public SettingsStore Settings { get; }
    public InstanceStore Instances { get; }
    public SourceManager Sources { get; }
    public VersionCatalog Catalog { get; }
    public Downloader Downloader { get; }
    public VersionInstaller Installer { get; }
    public JavaDetector JavaDetector { get; }
    public JavaInstaller JavaInstaller { get; }
    public GameLauncher Launcher { get; }

    private AppServices(SflPaths paths, HttpClient http)
    {
        Paths = paths;
        Settings = new SettingsStore(paths);
        Instances = new InstanceStore(paths);
        Sources = new SourceManager(http);
        Catalog = new VersionCatalog(http, Sources);
        Downloader = new Downloader(http) { MaxConcurrency = Math.Max(1, Settings.Current.DownloadThreads) };
        Installer = new VersionInstaller(Catalog, Downloader, Sources);
        JavaDetector = new JavaDetector(paths);
        JavaInstaller = new JavaInstaller(http, paths);
        Launcher = new GameLauncher();
    }

    public static AppServices Create()
    {
        var paths = new SflPaths();
        paths.EnsureDataDirs();

        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(15)
        };
        var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SFL-Linux/1.0");

        return new AppServices(paths, http);
    }

    public async Task<IReadOnlyList<VersionEntry>> GetReleasesAsync(CancellationToken ct = default)
    {
        var source = await Sources.ResolveAsync(Settings.Current.DownloadSource, ct);
        return await Catalog.GetVersionsAsync(source, releasesOnly: true, ct);
    }

    public async Task<Instance> CreateInstanceAsync(string name, VersionEntry version,
        IProgress<InstallProgress>? progress = null, CancellationToken ct = default)
    {
        var source = await Sources.ResolveAsync(Settings.Current.DownloadSource, ct);
        var gameDir = Settings.ResolveGameDirectory();
        await Installer.InstallAsync(version, gameDir, source, progress, ct);

        var instance = new Instance
        {
            Name = string.IsNullOrWhiteSpace(name) ? version.Id : name.Trim(),
            McVersion = version.Id
        };
        return Instances.Add(instance);
    }

    public async Task<int> LaunchAsync(Instance instance, Action<string> onLine, CancellationToken ct = default)
    {
        var settings = Settings.Current;
        var gameDir = Settings.ResolveGameDirectory();
        var versionJsonPath = Path.Combine(gameDir, "versions", instance.McVersion, instance.McVersion + ".json");
        if (!File.Exists(versionJsonPath))
            throw new FileNotFoundException($"版本文件不存在：{versionJsonPath}，请重新创建实例。");

        int requiredMajor;
        using (var doc = JsonDocument.Parse(File.ReadAllText(versionJsonPath)))
            requiredMajor = VersionRules.GetRequiredJavaMajor(doc.RootElement, instance.McVersion);

        var preferredJava = instance.JavaPath ?? settings.JavaPath;
        JavaInfo? javaInfo = null;
        if (!string.IsNullOrWhiteSpace(preferredJava) && File.Exists(preferredJava))
            javaInfo = JavaDetector.Probe(preferredJava);

        if (javaInfo == null || !IsCompatible(javaInfo, requiredMajor))
            javaInfo = JavaDetector.FindFor(requiredMajor);

        if (javaInfo == null)
            throw new InvalidOperationException($"未找到可用的 Java {requiredMajor}，请到「设置」里下载对应的 JDK。");

        instance.LastPlayedAt = DateTime.UtcNow;
        Instances.Update(instance);

        var command = new LaunchCommandBuilder().Build(new LaunchRequest
        {
            Instance = instance,
            JavaPath = javaInfo.Path,
            GameDirectory = gameDir,
            Username = instance.Username ?? settings.Username,
            MemoryMb = instance.MemoryMb ?? settings.MemoryMb
        });

        var logFile = Path.Combine(gameDir, "logs", "sfl-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
        onLine($"Java: {javaInfo.Path}（Java {javaInfo.MajorVersion}）");
        onLine($"日志文件: {logFile}");

        return await Launcher.RunAsync(command, logFile, onLine, ct);
    }

    private static bool IsCompatible(JavaInfo java, int requiredMajor)
    {
        if (java.MajorVersion == requiredMajor) return true;
        return requiredMajor > 8 && java.MajorVersion > requiredMajor;
    }

    public string ResolveGameDirectory() => Settings.ResolveGameDirectory();
}
