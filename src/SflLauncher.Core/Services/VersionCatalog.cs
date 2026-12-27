using System.Text.Json;
using SflLauncher.Core.Models;

namespace SflLauncher.Core.Services;

/// <summary>拉取 Mojang 版本清单与单个版本 JSON。</summary>
public sealed class VersionCatalog
{
    private readonly HttpClient _http;
    private readonly SourceManager _sources;

    public VersionCatalog(HttpClient http, SourceManager sources)
    {
        _http = http;
        _sources = sources;
    }

    public async Task<IReadOnlyList<VersionEntry>> GetVersionsAsync(DownloadSource source, bool releasesOnly = true,
        CancellationToken ct = default)
    {
        var url = _sources.ManifestUrl(source);
        var json = await _http.GetStringAsync(url, ct);
        using var doc = JsonDocument.Parse(json);
        var result = new List<VersionEntry>();

        if (!doc.RootElement.TryGetProperty("versions", out var versions) || versions.ValueKind != JsonValueKind.Array)
            return result;

        foreach (var item in versions.EnumerateArray())
        {
            var type = item.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
            if (releasesOnly && !string.Equals(type, "release", StringComparison.OrdinalIgnoreCase)) continue;

            DateTime? releaseTime = null;
            if (item.TryGetProperty("releaseTime", out var rt) && DateTime.TryParse(rt.GetString(), out var dt))
                releaseTime = dt;

            result.Add(new VersionEntry
            {
                Id = item.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "",
                Type = type,
                Url = item.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "",
                Sha1 = item.TryGetProperty("sha1", out var sha) ? sha.GetString() ?? "" : "",
                ReleaseTime = releaseTime
            });
        }

        return result;
    }

    public async Task<string> GetVersionJsonAsync(VersionEntry entry, DownloadSource source, CancellationToken ct = default)
    {
        var url = _sources.VersionJsonUrl(entry.Id, entry.Url, source);
        return await _http.GetStringAsync(url, ct);
    }
}
