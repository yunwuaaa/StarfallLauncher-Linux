using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using SflLauncher.Core.Models;
using SflLauncher.Core.Platform;

namespace SflLauncher.Core.Services;

/// <summary>从 Adoptium 下载并安装 Linux JDK（tar.gz）。</summary>
public sealed class JavaInstaller
{
    private readonly HttpClient _http;
    private readonly SflPaths _paths;

    public JavaInstaller(HttpClient http, SflPaths paths)
    {
        _http = http;
        _paths = paths;
    }

    public async Task<JavaInfo> InstallAsync(int majorVersion, IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(_paths.JavaDir);

        progress?.Report($"查询 Adoptium Java {majorVersion} 下载地址...");
        var arch = LinuxSystem.GetAdoptiumArch();
        var api = $"https://api.adoptium.net/v3/assets/latest/{majorVersion}/hotspot"
                  + $"?architecture={arch}&image_type=jdk&jvm_impl=hotspot&os=linux"
                  + "&vendor=eclipse&heap_size=normal&project=jdk&release_type=ga";

        using var response = await _http.GetAsync(api, ct);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            throw new InvalidOperationException($"Adoptium 没有找到 Java {majorVersion} 的 Linux 构建。");

        var binary = doc.RootElement[0].GetProperty("binary");
        var package = binary.GetProperty("package");
        var link = package.GetProperty("link").GetString() ?? "";
        var name = package.TryGetProperty("name", out var nameProp) ? nameProp.GetString() ?? $"jdk-{majorVersion}.tar.gz" : $"jdk-{majorVersion}.tar.gz";
        var checksum = package.TryGetProperty("checksum", out var cs) ? cs.GetString() ?? "" : "";
        var size = package.TryGetProperty("size", out var sz) && sz.TryGetInt64(out var n) ? n : 0;

        if (string.IsNullOrWhiteSpace(link)) throw new InvalidOperationException("Adoptium 未返回下载链接。");

        var tempFile = Path.Combine(Path.GetTempPath(), "sfl-" + name);
        progress?.Report($"正在下载 {name}（{size / 1024 / 1024} MB）...");
        await using (var file = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
        using (var download = await _http.GetAsync(link, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            download.EnsureSuccessStatusCode();
            await using var src = await download.Content.ReadAsStreamAsync(ct);
            await src.CopyToAsync(file, ct);
        }

        if (!string.IsNullOrWhiteSpace(checksum))
        {
            progress?.Report("校验 SHA256...");
            var actual = await Sha256OfFileAsync(tempFile, ct);
            if (!string.Equals(actual, checksum, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(tempFile); } catch { }
                throw new IOException("JDK 下载包 SHA256 校验失败。");
            }
        }

        progress?.Report("正在解压...");
        await using (var gz = File.OpenRead(tempFile))
        using (var tar = new GZipStream(gz, CompressionMode.Decompress))
        {
            TarFile.ExtractToDirectory(tar, _paths.JavaDir, overwriteFiles: true);
        }

        try { File.Delete(tempFile); } catch { }

        // 找到解压出来的 bin/java
        var javaBin = Directory.EnumerateDirectories(_paths.JavaDir)
            .Select(d => Path.Combine(d, "bin", "java"))
            .Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();

        if (javaBin == null) throw new InvalidOperationException("解压后没有找到 bin/java。");
        LinuxSystem.MakeExecutable(javaBin);

        var info = JavaDetector.Probe(javaBin) ?? throw new InvalidOperationException("下载的 Java 无法运行。");
        progress?.Report($"Java {info.MajorVersion} 安装完成：{javaBin}");
        return info;
    }

    private static async Task<string> Sha256OfFileAsync(string path, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        using var sha = SHA256.Create();
        var hash = await sha.ComputeHashAsync(stream, ct);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
