using System.Text.Json;
using SflLauncher.Core.Services;
using Xunit;

namespace SflLauncher.Core.Tests;

public class VersionRulesTests
{
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void RulesAllow_NoRules_True()
    {
        Assert.True(VersionRules.RulesAllow(null));
    }

    [Fact]
    public void RulesAllow_LinuxAllow_True_OsxAllow_False()
    {
        var linux = Json("""[{"action":"allow","os":{"name":"linux"}}]""");
        var osx = Json("""[{"action":"allow","os":{"name":"osx"}}]""");
        Assert.True(VersionRules.RulesAllow(linux));
        Assert.False(VersionRules.RulesAllow(osx));
    }

    [Fact]
    public void RulesAllow_DisallowLinux_False()
    {
        var rules = Json("""[{"action":"allow"},{"action":"disallow","os":{"name":"linux"}}]""");
        Assert.False(VersionRules.RulesAllow(rules));
    }

    [Fact]
    public void RulesAllow_FeatureRule()
    {
        var demo = Json("""[{"action":"allow","features":{"is_demo_user":true}}]""");
        var custom = Json("""[{"action":"allow","features":{"has_custom_resolution":true}}]""");
        Assert.False(VersionRules.RulesAllow(demo));
        Assert.False(VersionRules.RulesAllow(custom));
    }

    [Fact]
    public void GetLibraries_FiltersRulesAndDetectsNatives()
    {
        var root = Json("""
        {
          "libraries": [
            {"name":"a:b:1.0","downloads":{"artifact":{"path":"a/b/1.0/b-1.0.jar","url":"https://libraries.minecraft.net/a/b/1.0/b-1.0.jar","sha1":"x","size":1}}},
            {"name":"osx:only:1.0","rules":[{"action":"allow","os":{"name":"osx"}}],"downloads":{"artifact":{"path":"osx.jar","url":"https://libraries.minecraft.net/osx.jar","sha1":"","size":1}}},
            {"name":"org.lwjgl:lwjgl:3.3.2:natives-linux","rules":[{"action":"allow","os":{"name":"linux"}}],"downloads":{"artifact":{"path":"org/lwjgl/lwjgl/3.3.2/lwjgl-3.3.2-natives-linux.jar","url":"https://libraries.minecraft.net/x.jar","sha1":"","size":1}}},
            {"name":"old:native:1.0","natives":{"linux":"natives-linux"},"downloads":{"classifiers":{"natives-linux":{"path":"old/native-1.0-natives-linux.jar","url":"https://libraries.minecraft.net/n.jar","sha1":"","size":1}}}}
          ]
        }
        """);

        var libs = VersionRules.GetLibraries(root);
        Assert.Equal(3, libs.Count);
        Assert.Contains(libs, l => l.Path == "a/b/1.0/b-1.0.jar" && !l.IsNative);
        Assert.Contains(libs, l => l.Path.EndsWith("natives-linux.jar") && l.IsNative);
        Assert.Contains(libs, l => l.Path == "old/native-1.0-natives-linux.jar" && l.IsNative);
        Assert.DoesNotContain(libs, l => l.Path == "osx.jar");
    }

    [Fact]
    public void ReadArguments_SkipsRulesNotMatching()
    {
        var root = Json("""
        {
          "arguments": {
            "game": [
              "--username", "${auth_player_name}",
              {"rules":[{"action":"allow","features":{"is_demo_user":true}}],"value":"--demo"},
              {"rules":[{"action":"allow"}],"value":["--width","854"]}
            ]
          }
        }
        """);
        var args = VersionRules.ReadArguments(root, "game");
        Assert.Equal(new[] { "--username", "${auth_player_name}", "--width", "854" }, args);
    }

    [Fact]
    public void RequiredJavaMajor_FromJson_AndFallback()
    {
        var root = Json("""{"javaVersion":{"majorVersion":25}}""");
        Assert.Equal(25, VersionRules.GetRequiredJavaMajor(root));
        Assert.Equal(21, VersionRules.GuessJavaMajor("1.21.4"));
        Assert.Equal(17, VersionRules.GuessJavaMajor("1.18.2"));
        Assert.Equal(8, VersionRules.GuessJavaMajor("1.8.9"));
        Assert.Equal(21, VersionRules.GuessJavaMajor("26.4.1"));
    }
}
