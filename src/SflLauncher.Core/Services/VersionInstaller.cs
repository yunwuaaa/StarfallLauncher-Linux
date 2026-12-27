using System.IO.Compression;
using System.Text.Json;
using SflLauncher.Core.Models;

namespace SflLauncher.Core.Services;

/// <summary>原版 Minecraft：客户端 / 依赖库 / natives / 资源文件 的下载与安装。</summary>
public sealed class VersionInstaller
{
    private readonly VersionCatalog _catalog;
    private readonly Downloader _downloader;
    private readonly SourceManager _sources;

    public VersionInstaller(VersionCatalog catalog, Downloader downloader, SourceManager sources)
    {
        _catalog = catalog;
        _downloader = downloader;
        _sources = sources;
    }

    public async Task InstallAsync(VersionEntry entry, string gameDir, DownloadSource source,
        IProgress<InstallProgress>? progress = null, CancellationToken ct = default)
    {
        var versionId = entry.Id;
        var versionDir = Path.Combine(gameDir, "versions", versionId);
        var librariesDir = Path.Combine(gameDir, "libraries");
        var assetsDir = Path.Combine(gameDir, "assets");
        Directory.CreateDirectory(versionDir);
        Directory.CreateDirectory(librariesDir);
        Directory.CreateDirectory(Path.Combine(assetsDir, "indexes"));
        Directory.CreateDirectory(Path.Combine(assetsDir, "objects"));

        // 1. 版本 JSON
        Report(progress, "获取版本信息", versionId, 0, 1);
        var versionJson = await _catalog.GetVersionJsonAsync(entry, source, ct);
        File.WriteAllText(Path.Combine(versionDir, versionId + ".json"), versionJson);
        Report(progress, "获取版本信息", versionId, 1, 1);

        using var doc = JsonDocument.Parse(versionJson);
        var root = doc.RootElement;

        // 2. 客户端 jar
        Report(progress, "下载客户端", versionId + ".jar", 0, 1);
        if (root.TryGetProperty("downloads", out var downloads)
            && downloads.TryGetProperty("client", out var client))
        {
            var clientItem = new DownloadItem
            {
                Url = _sources.ClientJarUrl(versionId,
                    client.TryGetProperty("url", out var cu) ? cu.GetString() ?? "" : "", source),
                TargetPath = Path.Combine(versionDir, versionId + ".jar"),
                Sha1 = client.TryGetProperty("sha1", out var cs) ? cs.GetString() ?? "" : "",
                Size = client.TryGetProperty("size", out var csize) && csize.TryGetInt64(out var n) ? n : 0
            };
            await _downloader.DownloadAllAsync(new[] { clientItem }, null, ct);
        }
        Report(progress, "下载客户端", versionId + ".jar", 1, 1);

        // 3. 依赖库 + natives
        var libraries = VersionRules.GetLibraries(root);
        var libraryItems = libraries.Select(lib => new DownloadItem
        {
            Url = _sources.RewriteLibraryUrl(lib.Url, source),
            TargetPath = Path.Combine(librariesDir, lib.Path.Replace('/', Path.DirectorySeparatorChar)),
            Sha1 = lib.Sha1,
            Size = lib.Size
        }).ToList();

        Report(progress, "下载依赖库", "", 0, libraryItems.Count);
        var libraryProgress = new Progress<DownloadProgress>(p =>
            Report(progress, "下载依赖库", p.Current, p.Completed, p.Total));
        await _downloader.DownloadAllAsync(libraryItems, libraryProgress, ct);

        // 4. 解压 natives
        var nativesDir = Path.Combine(versionDir, "natives");
        Report(progress, "解压原生库", "", 0, 1);
        ExtractNatives(libraries, librariesDir, nativesDir);
        Report(progress, "解压原生库", "", 1, 1);

        // 5. 资源文件
        await DownloadAssetsAsync(root, assetsDir, source, progress, ct);

        Report(progress, "完成", versionId, 1, 1);
    }

    private async Task DownloadAssetsAsync(JsonElement root, string assetsDir, DownloadSource source,
        IProgress<InstallProgress>? progress, CancellationToken ct)
    {
        if (!root.TryGetProperty("assetIndex", out var assetIndex) || assetIndex.ValueKind != JsonValueKind.Object)
            return;

        var indexId = assetIndex.TryGetProperty("id", out var idProp) ? idProp.GetString() ?? "legacy" : "legacy";
        var indexSha1 = assetIndex.TryGetProperty("sha1", out var shaProp) ? shaProp.GetString() ?? "" : "";
        var indexSize = assetIndex.TryGetProperty("size", out var sizeProp) && sizeProp.TryGetInt64(out var n) ? n : 0;
        var indexUrl = _sources.AssetIndexUrl(
            assetIndex.TryGetProperty("url", out var urlProp) ? urlProp.GetString() ?? "" : "", source);
        var indexFile = Path.Combine(assetsDir, "indexes", indexId + ".json");

        Report(progress, "下载资源索引", indexId + ".json", 0, 1);
        await _downloader.DownloadAllAsync(new[]
        {
            new DownloadItem { Url = indexUrl, TargetPath = indexFile, Sha1 = indexSha1, Size = indexSize }
        }, null, ct);
        Report(progress, "下载资源索引", indexId + ".json", 1, 1);

        using var indexDoc = JsonDocument.Parse(File.ReadAllText(indexFile));
        if (!indexDoc.RootElement.TryGetProperty("objects", out var objects)
            || objects.ValueKind != JsonValueKind.Object)
            return;

        var items = new List<DownloadItem>();
        foreach (var entry in objects.EnumerateObject())
        {
            if (!entry.Value.TryGetProperty("hash", out var hashProp)) continue;
            var hash = hashProp.GetString() ?? "";
            if (hash.Length < 2) continue;

            items.Add(new DownloadItem
            {
                Url = _sources.AssetObjectUrl(hash, source),
                TargetPath = Path.Combine(assetsDir, "objects", hash[..2], hash),
                Sha1 = hash,
                Size = entry.Value.TryGetProperty("size", out var s) && s.TryGetInt64(out var size) ? size : 0
            });
        }

        Report(progress, "下载资源文件", "", 0, items.Count);
        var assetProgress = new Progress<DownloadProgress>(p =>
            Report(progress, "下载资源文件", p.Current, p.Completed, p.Total));
        await _downloader.DownloadAllAsync(items, assetProgress, ct);
    }

    private static void ExtractNatives(List<VersionRules.LibraryArtifact> libraries, string librariesDir, string nativesDir)
    {
        if (Directory.Exists(nativesDir))
        {
            try { Directory.Delete(nativesDir, true); } catch { }
        }
        Directory.CreateDirectory(nativesDir);

        var fullNatives = Path.GetFullPath(nativesDir) + Path.DirectorySeparatorChar;

        foreach (var lib in libraries.Where(l => l.IsNative))
        {
            var jarPath = Path.Combine(librariesDir, lib.Path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(jarPath)) continue;

            try
            {
                using var zip = ZipFile.OpenRead(jarPath);
                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    if (entry.FullName.StartsWith("META-INF/", StringComparison.OrdinalIgnoreCase)) continue;

                    var destination = Path.GetFullPath(Path.Combine(nativesDir, entry.FullName));
                    if (!destination.StartsWith(fullNatives, StringComparison.Ordinal)) continue;

                    var parent = Path.GetDirectoryName(destination);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                    entry.ExtractToFile(destination, overwrite: true);
                }
            }
            catch
            {
                // 个别 jar 损坏不影响后续，下载阶段已做校验
            }
        }
    }

    private static void Report(IProgress<InstallProgress>? progress, string stage, string detail, int completed, int total) =>
        progress?.Report(new InstallProgress
        {
            Stage = stage,
            Detail = detail,
            Completed = completed,
            Total = total
        });
}
