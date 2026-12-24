using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using QuartzLauncher.Platform;

namespace QuartzLauncher.Services;

/// <summary>
/// 图片与文本的二级缓存。
///
/// 与原版的唯一区别：<b>不再返回 WPF 的 BitmapImage</b>，而是原始字节。
/// 解码交给界面层——Avalonia 用 <c>Bitmap(Stream)</c>，WPF 用 <c>BitmapImage</c>，
/// 这样 Core 就不必依赖任何一个 UI 框架的图像类型。
///
/// 缓存目录也从 <c>AppContext.BaseDirectory/Launcher/cache</c> 改到
/// <see cref="PlatformInfo.UserCacheRoot"/>：Linux 上程序目录可能是只读的
/// （AppImage / Flatpak / /usr/bin），写进去会直接失败。
/// </summary>
public static class ImageCacheService
{
    private static readonly string CacheDir = Path.Combine(PlatformInfo.UserCacheRoot, "images");
    private static readonly string ResolveCachePath = Path.Combine(PlatformInfo.UserCacheRoot, "image-urls.json");
    private static readonly string TextCachePath = Path.Combine(PlatformInfo.UserCacheRoot, "text-cache.json");

    private static readonly ConcurrentDictionary<string, byte[]> Memory = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, string> ResolvedUrls = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, string> Texts = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object ResolveLock = new();
    private static readonly object TextLock = new();
    private static int _resolvedLoaded;
    private static int _textsLoaded;

    // ---------- 文本缓存（McmodService 用它缓存百科描述） ----------

    public static string? GetText(string key)
    {
        EnsureTextsLoaded();
        return Texts.TryGetValue(key, out var value) ? value : null;
    }

    public static void SetText(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        EnsureTextsLoaded();
        if (Texts.TryGetValue(key, out var existing) && existing == value) return;
        Texts[key] = value;
        _ = Task.Run(SaveTexts);
    }

    // ---------- 图片 URL 解析缓存 ----------

    public static string? GetResolvedUrl(string key)
    {
        EnsureResolvedLoaded();
        return ResolvedUrls.TryGetValue(key, out var url) && url.Length > 0 ? url : null;
    }

    public static void StoreResolvedUrl(string key, string url)
    {
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(url)) return;
        EnsureResolvedLoaded();
        if (ResolvedUrls.TryGetValue(key, out var existing) && existing == url) return;
        ResolvedUrls[key] = url;
        _ = Task.Run(SaveResolved);
    }

    // ---------- 图片字节缓存 ----------

    /// <summary>
    /// 取图片原始字节。内存缓存 → 磁盘缓存 → 网络，三级。
    /// 返回 null 表示下载或读取失败，调用方负责占位图。
    /// </summary>
    public static async Task<byte[]?> GetBytesAsync(HttpClient client, string url, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (Memory.TryGetValue(url, out var cached)) return cached;

        var file = Path.Combine(CacheDir, Hash(url) + ".img");
        try
        {
            if (File.Exists(file))
            {
                var bytes = await File.ReadAllBytesAsync(file, ct);
                if (bytes.Length > 0)
                {
                    Memory[url] = bytes;
                    return bytes;
                }
            }
        }
        catch
        {
            // 缓存损坏就当没有
        }

        try
        {
            using var response = await client.GetAsync(url, ct);
            response.EnsureSuccessStatusCode();
            var downloaded = await response.Content.ReadAsByteArrayAsync(ct);
            if (downloaded.Length == 0) return null;

            Memory[url] = downloaded;
            try
            {
                Directory.CreateDirectory(CacheDir);
                await File.WriteAllBytesAsync(file, downloaded, ct);
            }
            catch
            {
                // 磁盘满 / 只读不影响本次显示
            }
            return downloaded;
        }
        catch
        {
            return null;
        }
    }

    // ---------- 内部 ----------

    private static string Hash(string url)
    {
        var bytes = SHA1.HashData(Encoding.UTF8.GetBytes(url));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static void EnsureResolvedLoaded()
    {
        if (Interlocked.Exchange(ref _resolvedLoaded, 1) == 1) return;
        try
        {
            if (!File.Exists(ResolveCachePath)) return;
            var entries = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(ResolveCachePath));
            if (entries == null) return;
            foreach (var (key, value) in entries) ResolvedUrls[key] = value;
        }
        catch
        {
        }
    }

    private static void SaveResolved()
    {
        lock (ResolveLock)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ResolveCachePath)!);
                File.WriteAllText(ResolveCachePath, JsonSerializer.Serialize(ResolvedUrls));
            }
            catch
            {
            }
        }
    }

    private static void EnsureTextsLoaded()
    {
        if (Interlocked.Exchange(ref _textsLoaded, 1) == 1) return;
        try
        {
            if (!File.Exists(TextCachePath)) return;
            var entries = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(TextCachePath));
            if (entries == null) return;
            foreach (var (key, value) in entries) Texts[key] = value;
        }
        catch
        {
        }
    }

    private static void SaveTexts()
    {
        lock (TextLock)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(TextCachePath)!);
                File.WriteAllText(TextCachePath, JsonSerializer.Serialize(Texts));
            }
            catch
            {
            }
        }
    }
}
