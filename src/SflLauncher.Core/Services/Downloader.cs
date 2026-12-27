using System.Security.Cryptography;
using SflLauncher.Core.Models;

namespace SflLauncher.Core.Services;

/// <summary>并发下载 + SHA1 校验 + 失败重试。</summary>
public sealed class Downloader
{
    private readonly HttpClient _http;
    public int MaxConcurrency { get; set; } = 8;
    public int Retries { get; set; } = 3;

    public Downloader(HttpClient http)
    {
        _http = http;
    }

    public async Task DownloadAllAsync(IReadOnlyList<DownloadItem> items,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (items.Count == 0) return;

        var total = items.Count;
        var completed = 0;
        using var gate = new SemaphoreSlim(Math.Max(1, MaxConcurrency));
        var tasks = new List<Task>(total);

        foreach (var item in items)
        {
            await gate.WaitAsync(ct);
            tasks.Add(Task.Run(async () =>
            {
                try
                {
                    await DownloadOneWithRetryAsync(item, ct);
                    var done = Interlocked.Increment(ref completed);
                    progress?.Report(new DownloadProgress
                    {
                        Completed = done,
                        Total = total,
                        Current = Path.GetFileName(item.TargetPath)
                    });
                }
                finally
                {
                    gate.Release();
                }
            }, ct));
        }

        await Task.WhenAll(tasks);
    }

    private async Task DownloadOneWithRetryAsync(DownloadItem item, CancellationToken ct)
    {
        if (IsValidExisting(item)) return;

        Exception? last = null;
        for (var attempt = 1; attempt <= Math.Max(1, Retries); attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await DownloadOneAsync(item, ct);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                last = ex;
                if (attempt < Retries)
                    await Task.Delay(TimeSpan.FromMilliseconds(400 * attempt), ct);
            }
        }

        throw new IOException($"下载失败：{item.Url}（{last?.Message}）", last);
    }

    private bool IsValidExisting(DownloadItem item)
    {
        if (!File.Exists(item.TargetPath)) return false;
        if (!string.IsNullOrEmpty(item.Sha1))
            return string.Equals(Sha1OfFile(item.TargetPath), item.Sha1, StringComparison.OrdinalIgnoreCase);
        if (item.Size > 0) return new FileInfo(item.TargetPath).Length == item.Size;
        return true;
    }

    private async Task DownloadOneAsync(DownloadItem item, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(item.TargetPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var temp = item.TargetPath + ".part";
        using (var response = await _http.GetAsync(item.Url, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            response.EnsureSuccessStatusCode();
            await using var input = await response.Content.ReadAsStreamAsync(ct);
            await using var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
            await input.CopyToAsync(output, ct);
        }

        if (!string.IsNullOrEmpty(item.Sha1))
        {
            var actual = Sha1OfFile(temp);
            if (!string.Equals(actual, item.Sha1, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(temp); } catch { }
                throw new IOException($"SHA1 校验失败：{Path.GetFileName(item.TargetPath)}");
            }
        }

        File.Move(temp, item.TargetPath, overwrite: true);
    }

    public static string Sha1OfFile(string path)
    {
        using var stream = File.OpenRead(path);
        using var sha1 = SHA1.Create();
        return Convert.ToHexString(sha1.ComputeHash(stream)).ToLowerInvariant();
    }
}
