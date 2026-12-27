using System.Text.RegularExpressions;
using SflLauncher.Core.Models;
using SflLauncher.Core.Services;
using Xunit;

namespace SflLauncher.Core.Tests;

public class LaunchCommandBuilderTests
{
    private static string CreateGameDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sfl-test-" + Guid.NewGuid().ToString("N"));
        var versionDir = Path.Combine(dir, "versions", "test");
        Directory.CreateDirectory(versionDir);
        File.WriteAllText(Path.Combine(versionDir, "test.json"), """
        {
          "id": "test",
          "type": "release",
          "mainClass": "net.minecraft.client.main.Main",
          "assetIndex": {"id": "17"},
          "arguments": {
            "default-user-jvm": [
              {"value": ["-XX:MaxRAMPercentage=25"]},
              {"rules":[{"action":"allow","os":{"name":"linux"}}],"value":["-XX:+UseZGC"]}
            ],
            "jvm": [
              "-Djava.library.path=${natives_directory}",
              "-cp", "${classpath}"
            ],
            "game": [
              "--username", "${auth_player_name}",
              "--version", "${version_name}",
              "--gameDir", "${game_directory}",
              "--assetsDir", "${assets_root}",
              "--assetIndex", "${assets_index_name}",
              "--uuid", "${auth_uuid}",
              "--accessToken", "${auth_access_token}",
              "--userType", "${user_type}",
              "--versionType", "${version_type}",
              {"rules":[{"action":"allow","features":{"is_demo_user":true}}],"value":"--demo"},
              {"rules":[{"action":"allow","features":{"has_custom_resolution":true}}],"value":["--width","${resolution_width}"]}
            ]
          },
          "libraries": [
            {"name":"a:b:1.0","downloads":{"artifact":{"path":"a/b/1.0/b-1.0.jar","url":"https://libraries.minecraft.net/a/b/1.0/b-1.0.jar","sha1":"","size":1}}},
            {"name":"org.lwjgl:lwjgl:3.3.2:natives-linux","rules":[{"action":"allow","os":{"name":"linux"}}],"downloads":{"artifact":{"path":"org/lwjgl/lwjgl/3.3.2/lwjgl-3.3.2-natives-linux.jar","url":"https://libraries.minecraft.net/x.jar","sha1":"","size":1}}}
          ]
        }
        """);
        File.WriteAllBytes(Path.Combine(versionDir, "test.jar"), new byte[] { 1, 2, 3 });
        return dir;
    }

    [Fact]
    public void Build_ProducesExpectedArgs()
    {
        var gameDir = CreateGameDir();
        try
        {
            var instance = new Instance { Id = "t1", Name = "测试", McVersion = "test" };
            var command = new LaunchCommandBuilder().Build(new LaunchRequest
            {
                Instance = instance,
                JavaPath = "/usr/bin/java",
                GameDirectory = gameDir,
                Username = "Steve",
                MemoryMb = 2048
            });

            Assert.Equal("/usr/bin/java", command.FileName);
            Assert.Equal(gameDir, command.WorkingDirectory);
            Assert.Contains("-XX:MaxRAMPercentage=25", command.Arguments);
            Assert.Contains("-XX:+UseZGC", command.Arguments);
            Assert.Contains("-Xmx2048M", command.Arguments);
            Assert.DoesNotContain("--demo", command.Arguments);
            Assert.DoesNotContain("--width", command.Arguments);

            var mainIndex = command.Arguments.IndexOf("net.minecraft.client.main.Main");
            Assert.True(mainIndex > 0);
            Assert.True(command.Arguments.IndexOf("-Xmx2048M") < mainIndex);
            Assert.True(command.Arguments.IndexOf("--username") > mainIndex);
            Assert.Equal("Steve", command.Arguments[command.Arguments.IndexOf("--username") + 1]);
            Assert.Equal("test", command.Arguments[command.Arguments.IndexOf("--version") + 1]);
            Assert.Equal("17", command.Arguments[command.Arguments.IndexOf("--assetIndex") + 1]);
            Assert.Equal("0", command.Arguments[command.Arguments.IndexOf("--accessToken") + 1]);

            var cp = command.Arguments[command.Arguments.IndexOf("-cp") + 1];
            Assert.Contains(Path.Combine(gameDir, "libraries", "a", "b", "1.0", "b-1.0.jar"), cp);
            Assert.Contains(Path.Combine(gameDir, "versions", "test", "test.jar"), cp);
            Assert.DoesNotContain("${", string.Join(" ", command.Arguments));
        }
        finally
        {
            Directory.Delete(gameDir, true);
        }
    }

    [Fact]
    public void OfflineUuid_IsVersion3AndStable()
    {
        var a = LaunchCommandBuilder.OfflineUuid("Steve");
        var b = LaunchCommandBuilder.OfflineUuid("Steve");
        Assert.Equal(a, b);
        Assert.Matches(new Regex("^[0-9a-f]{8}-[0-9a-f]{4}-3[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$"), a);
        Assert.NotEqual(a, LaunchCommandBuilder.OfflineUuid("Alex"));
    }

    [Fact]
    public void Build_LegacyMinecraftArguments_Works()
    {
        var gameDir = Path.Combine(Path.GetTempPath(), "sfl-legacy-" + Guid.NewGuid().ToString("N"));
        var versionDir = Path.Combine(gameDir, "versions", "1.8.9");
        Directory.CreateDirectory(versionDir);
        File.WriteAllText(Path.Combine(versionDir, "1.8.9.json"), """
        {
          "id": "1.8.9",
          "type": "release",
          "mainClass": "net.minecraft.client.main.Main",
          "assetIndex": {"id": "1.8"},
          "minecraftArguments": "--username ${auth_player_name} --version ${version_name} --gameDir ${game_directory} --assetsDir ${assets_root} --assetIndex ${assets_index_name} --uuid ${auth_uuid} --accessToken ${auth_access_token} --userType ${user_type}",
          "libraries": []
        }
        """);
        try
        {
            var command = new LaunchCommandBuilder().Build(new LaunchRequest
            {
                Instance = new Instance { McVersion = "1.8.9" },
                JavaPath = "/usr/bin/java",
                GameDirectory = gameDir,
                Username = "Steve",
                MemoryMb = 1024
            });
            Assert.Contains("-cp", command.Arguments);
            Assert.Contains("--username", command.Arguments);
            Assert.Equal("Steve", command.Arguments[command.Arguments.IndexOf("--username") + 1]);
            Assert.Contains("-Xmx1024M", command.Arguments);
        }
        finally
        {
            Directory.Delete(gameDir, true);
        }
    }
}
