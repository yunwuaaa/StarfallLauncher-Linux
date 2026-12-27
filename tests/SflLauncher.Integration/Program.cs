using System.Diagnostics;
using SflLauncher.Core.Models;
using SflLauncher.Core.Services;

var dataDir = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "sfl-integration-" + Guid.NewGuid().ToString("N")[..6]);
Console.WriteLine($"data: {dataDir}");

var paths = new SflPaths(dataDir);
paths.EnsureDataDirs();

var http = new HttpClient(new System.Net.Http.SocketsHttpHandler
{
    AutomaticDecompression = System.Net.DecompressionMethods.All,
    ConnectTimeout = TimeSpan.FromSeconds(15)
})
{ Timeout = TimeSpan.FromMinutes(30) };
http.DefaultRequestHeaders.UserAgent.ParseAdd("SFL-Linux/integration");

var sources = new SourceManager(http);
var catalog = new VersionCatalog(http, sources);
var source = await sources.ResolveAsync("auto");
Console.WriteLine("source: " + source);

var versions = await catalog.GetVersionsAsync(source, true);
Console.WriteLine($"versions: {versions.Count}");
var target = versions.FirstOrDefault(v => v.Id == "1.21.4") ?? versions.First();
Console.WriteLine($"target: {target.Id}");

var downloader = new Downloader(http) { MaxConcurrency = 12 };
var installer = new VersionInstaller(catalog, downloader, sources);
var gameDir = Path.Combine(dataDir, "game");

var progress = new Progress<InstallProgress>(p =>
{
    if (p.Completed % 50 == 0 || p.Completed == p.Total || p.Completed == 0)
        Console.WriteLine($"{p.Stage}: {p.Detail}  {p.Completed}/{p.Total}");
});

var sw = Stopwatch.StartNew();
try
{
    await installer.InstallAsync(target, gameDir, source, progress);
}
catch (Exception ex)
{
    Console.WriteLine("install failed: " + ex.Message);
    return 2;
}
sw.Stop();
Console.WriteLine($"install took {sw.Elapsed.TotalSeconds:F1}s");

var clientJar = Path.Combine(gameDir, "versions", target.Id, target.Id + ".jar");
var jsonPath = Path.Combine(gameDir, "versions", target.Id, target.Id + ".json");
if (!File.Exists(clientJar)) { Console.WriteLine("missing client jar"); return 2; }
if (!File.Exists(jsonPath)) { Console.WriteLine("missing version json"); return 2; }
var nativesDir = Path.Combine(gameDir, "versions", target.Id, "natives");
var nativeCount = Directory.Exists(nativesDir) ? Directory.GetFiles(nativesDir).Length : 0;
Console.WriteLine($"natives: {nativeCount}");

// java
var javaDetector = new JavaDetector(paths);
var allJava = javaDetector.DetectAll();
Console.WriteLine($"detected java: {allJava.Count}");
foreach (var j in allJava) Console.WriteLine("  " + j.Path + " -> " + j.Label);

using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(jsonPath));
var required = VersionRules.GetRequiredJavaMajor(doc.RootElement, target.Id);
var java = javaDetector.FindFor(required);
if (java == null) { Console.WriteLine($"no java for major {required}"); return 2; }
Console.WriteLine("using java: " + java.Path + " major=" + java.MajorVersion);

var instance = new Instance { Name = "Integration", McVersion = target.Id };
var command = new LaunchCommandBuilder().Build(new LaunchRequest
{
    Instance = instance,
    JavaPath = java.Path,
    GameDirectory = gameDir,
    Username = "Tester",
    MemoryMb = 2048
});

Console.WriteLine("command:");
Console.WriteLine("  file=" + command.FileName);
Console.WriteLine("  workdir=" + command.WorkingDirectory);
Console.WriteLine("  args=" + command.Arguments.Count);
foreach (var a in command.Arguments) Console.WriteLine("    " + (a.Length > 160 ? a[..160] + "..." : a));

var placeholders = new[] { "${", "${auth_player_name}", "${version_name}", "${classpath}" };
var joined = string.Join(" ", command.Arguments);
if (placeholders.Any(p => joined.Contains(p, StringComparison.Ordinal)))
{
    Console.WriteLine("UNRESOLVED PLACEHOLDER detected!");
    return 3;
}

var mainIdx = command.Arguments.IndexOf("net.minecraft.client.main.Main");
if (mainIdx < 0) { Console.WriteLine("no main class"); return 3; }
if (!command.Arguments.Contains("-Xmx2048M")) { Console.WriteLine("-Xmx missing"); return 3; }
if (command.Arguments.IndexOf("-Xmx2048M") >= mainIdx) { Console.WriteLine("-Xmx should be before main"); return 3; }

return 0;
