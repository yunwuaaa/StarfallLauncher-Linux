using SflLauncher.Core.Services;
using Xunit;

namespace SflLauncher.Core.Tests;

public class JavaAndSourceTests
{
    [Theory]
    [InlineData("21.0.13", 21)]
    [InlineData("1.8.0_392", 8)]
    [InlineData("25.0.5.1", 25)]
    [InlineData("17-ea", 17)]
    public void ParseMajor_Works(string version, int expected)
    {
        Assert.Equal(expected, JavaDetector.ParseMajor(version));
    }

    [Fact]
    public void Probe_LocalJava_IfExists()
    {
        if (!File.Exists("/usr/bin/java")) return;
        var info = JavaDetector.Probe("/usr/bin/java");
        Assert.NotNull(info);
        Assert.True(info!.MajorVersion >= 8);
    }

    [Fact]
    public void SourceManager_UrlRewrites()
    {
        var http = new HttpClient();
        var sources = new SourceManager(http);

        Assert.Equal("https://bmclapi2.bangbang93.com/maven/a/b/1.0/b-1.0.jar",
            sources.RewriteLibraryUrl("https://libraries.minecraft.net/a/b/1.0/b-1.0.jar", DownloadSource.Bmclapi));
        Assert.Equal("https://libraries.minecraft.net/a/b/1.0/b-1.0.jar",
            sources.RewriteLibraryUrl("https://libraries.minecraft.net/a/b/1.0/b-1.0.jar", DownloadSource.Official));

        Assert.Equal("https://bmclapi2.bangbang93.com/version/1.21.4/json",
            sources.VersionJsonUrl("1.21.4", "https://piston-meta.mojang.com/x.json", DownloadSource.Bmclapi));
        Assert.Equal("https://bmclapi2.bangbang93.com/version/1.21.4/client",
            sources.ClientJarUrl("1.21.4", "https://piston-data.mojang.com/x/client.jar", DownloadSource.Bmclapi));

        Assert.Equal("https://bmclapi2.bangbang93.com/assets/ab/abcdef0123456789",
            sources.AssetObjectUrl("abcdef0123456789", DownloadSource.Bmclapi));
        Assert.Equal("https://resources.download.minecraft.net/ab/abcdef0123456789",
            sources.AssetObjectUrl("abcdef0123456789", DownloadSource.Official));
    }
}
