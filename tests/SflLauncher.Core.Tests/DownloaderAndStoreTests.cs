using SflLauncher.Core.Models;
using SflLauncher.Core.Services;
using Xunit;

namespace SflLauncher.Core.Tests;

public class DownloaderAndStoreTests
{
    [Fact]
    public async Task DownloadAll_SkipsExistingValidFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sfl-dl-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "a.txt");
            File.WriteAllText(file, "hello");
            var sha = Downloader.Sha1OfFile(file);

            var downloader = new Downloader(new HttpClient());
            // 故意给一个不可达地址：如果没跳过就会失败
            await downloader.DownloadAllAsync(new[]
            {
                new DownloadItem { Url = "http://127.0.0.1:1/never", TargetPath = file, Sha1 = sha }
            });
            Assert.Equal("hello", File.ReadAllText(file));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void JsonStore_WriteReadRoundTrip()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sfl-store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "nested", "data.json");
            var data = new LauncherSettings { MemoryMb = 4096, Username = "小明", DownloadSource = "bmclapi" };
            JsonStore.Write(path, data);
            var read = JsonStore.Read(path, new LauncherSettings());
            Assert.Equal(4096, read.MemoryMb);
            Assert.Equal("小明", read.Username);
            Assert.Equal("bmclapi", read.DownloadSource);
            Assert.False(File.Exists(path + ".tmp"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void InstanceStore_Crud()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sfl-inst-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var paths = new SflPaths(dir);
            var store = new InstanceStore(paths);
            var inst = store.Add(new Instance { Name = "原版", McVersion = "1.21.4" });
            Assert.Single(store.All);

            inst.LastPlayedAt = DateTime.UtcNow;
            store.Update(inst);
            Assert.NotNull(store.Find(inst.Id)!.LastPlayedAt);

            var reloaded = new InstanceStore(paths);
            Assert.Single(reloaded.All);
            Assert.True(reloaded.Remove(inst.Id));
            Assert.Empty(new InstanceStore(paths).All);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
