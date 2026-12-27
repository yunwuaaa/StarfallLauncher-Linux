using System.Diagnostics;

namespace SflLauncher.Core.Services;

public enum DownloadSource
{
    Official,
    Bmclapi
}

/// <summary>下载源：官方与 BMCLAPI 自动测速择优，也可以手动指定。</summary>
public sealed class SourceManager
{
    private readonly HttpClient _http;
    private DownloadSource? _resolved;

    public SourceManager(HttpClient http)
    {
        _http = http;
    }

    public DownloadSource? Resolved => _resolved;

    public const string OfficialManifest = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
    public const string BmclapiManifest = "https://bmclapi2.bangbang93.com/mc/game/version_manifest_v2.json";
    public const string BmclapiMaven = "https://bmclapi2.bangbang93.com/maven";
    public const string BmclapiAssets = "https://bmclapi2.bangbang93.com/assets";
    public const string BmclapiVersion = "https://bmclapi2.bangbang93.com/version";

    /// <summary>按用户设置解析下载源。auto 时实测两边 manifest 响应速度，哪个快用哪个。</summary>
    public async Task<DownloadSource> ResolveAsync(string? preference, CancellationToken ct = default)
    {
        var pref = (preference ?? "auto").Trim().ToLowerInvariant();
        if (pref is "official" or "mojang") { _resolved = DownloadSource.Official; return _resolved.Value; }
        if (pref is "bmclapi" or "bmcl") { _resolved = DownloadSource.Bmclapi; return _resolved.Value; }
        if (_resolved != null) return _resolved.Value;

        var officialTime = await ProbeAsync(OfficialManifest, ct);
        var bmclTime = await ProbeAsync(BmclapiManifest, ct);

        if (officialTime == null && bmclTime == null)
        {
            _resolved = DownloadSource.Official;
        }
        else if (officialTime == null)
        {
            _resolved = DownloadSource.Bmclapi;
        }
        else if (bmclTime == null)
        {
            _resolved = DownloadSource.Official;
        }
        else
        {
            _resolved = bmclTime <= officialTime ? DownloadSource.Bmclapi : DownloadSource.Official;
        }

        return _resolved.Value;
    }

    private async Task<TimeSpan?> ProbeAsync(string url, CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(4));
            var sw = Stopwatch.StartNew();
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode) return null;
            sw.Stop();
            return sw.Elapsed;
        }
        catch
        {
            return null;
        }
    }

    public string ManifestUrl(DownloadSource source) => source == DownloadSource.Bmclapi ? BmclapiManifest : OfficialManifest;

    public string VersionJsonUrl(string version, string officialUrl, DownloadSource source) =>
        source == DownloadSource.Bmclapi
            ? $"{BmclapiVersion}/{Uri.EscapeDataString(version)}/json"
            : officialUrl;

    public string ClientJarUrl(string version, string officialUrl, DownloadSource source) =>
        source == DownloadSource.Bmclapi
            ? $"{BmclapiVersion}/{Uri.EscapeDataString(version)}/client"
            : officialUrl;

    public string RewriteLibraryUrl(string url, DownloadSource source)
    {
        if (source != DownloadSource.Bmclapi) return url;
        const string official = "https://libraries.minecraft.net/";
        if (url.StartsWith(official, StringComparison.OrdinalIgnoreCase))
            return BmclapiMaven + "/" + url[official.Length..];
        return url;
    }

    public string AssetObjectUrl(string hash, DownloadSource source)
    {
        var prefix = hash.Length >= 2 ? hash[..2] : "xx";
        return source == DownloadSource.Bmclapi
            ? $"{BmclapiAssets}/{prefix}/{hash}"
            : $"https://resources.download.minecraft.net/{prefix}/{hash}";
    }

    /// <summary>资源索引 JSON 体积很小，两家都直接走官方地址。</summary>
    public string AssetIndexUrl(string officialUrl, DownloadSource source) => officialUrl;
}
