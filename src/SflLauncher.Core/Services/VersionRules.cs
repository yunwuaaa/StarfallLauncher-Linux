using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Text.Json;
using SflLauncher.Core.Platform;

namespace SflLauncher.Core.Services;

/// <summary>Minecraft version JSON 的 rules 判定与库/参数筛选（Linux）。</summary>
public static class VersionRules
{
    public static readonly IReadOnlyDictionary<string, bool> DefaultFeatures = new Dictionary<string, bool>
    {
        ["is_demo_user"] = false,
        ["has_custom_resolution"] = false,
        ["has_quick_plays_support"] = false,
        ["is_quick_play_singleplayer"] = false,
        ["is_quick_play_multiplayer"] = false,
        ["is_quick_play_realms"] = false
    };

    public static string GetOsName()
    {
        if (OperatingSystem.IsWindows()) return "windows";
        if (OperatingSystem.IsMacOS()) return "osx";
        return "linux";
    }

    public static string GetArchName() => LinuxSystem.GetMinecraftArch();

    /// <summary>按 rules 数组判断是否允许（与官方启动器语义一致）。</summary>
    public static bool RulesAllow(JsonElement? rules, IReadOnlyDictionary<string, bool>? features = null)
    {
        if (rules is null || rules.Value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) return true;
        if (rules.Value.ValueKind != JsonValueKind.Array) return true;

        var allowed = false;
        foreach (var rule in rules.Value.EnumerateArray())
        {
            if (!RuleMatches(rule, features ?? DefaultFeatures)) continue;
            allowed = !rule.TryGetProperty("action", out var action) || action.GetString() != "disallow";
        }

        return allowed;
    }

    private static bool RuleMatches(JsonElement rule, IReadOnlyDictionary<string, bool> features)
    {
        if (rule.TryGetProperty("os", out var os))
        {
            if (os.TryGetProperty("name", out var name)
                && !string.Equals(name.GetString(), GetOsName(), StringComparison.OrdinalIgnoreCase))
                return false;

            if (os.TryGetProperty("arch", out var arch)
                && !string.Equals(arch.GetString(), GetArchName(), StringComparison.OrdinalIgnoreCase))
                return false;

            if (os.TryGetProperty("version", out var version))
            {
                try
                {
                    var kernel = LinuxSystem.GetKernelRelease();
                    if (!Regex.IsMatch(kernel, version.GetString() ?? "")) return false;
                }
                catch (ArgumentException)
                {
                    return false;
                }
            }
        }

        if (rule.TryGetProperty("features", out var requiredFeatures) && requiredFeatures.ValueKind == JsonValueKind.Object)
        {
            foreach (var required in requiredFeatures.EnumerateObject())
            {
                var expected = required.Value.ValueKind == JsonValueKind.True;
                var actual = features.TryGetValue(required.Name, out var v) && v;
                if (actual != expected) return false;
            }
        }

        return true;
    }

    /// <summary>展开 arguments 某一段（字符串或 {rules,value} 对象）。</summary>
    public static List<string> ReadArguments(JsonElement parent, string section, IReadOnlyDictionary<string, bool>? features = null)
    {
        var result = new List<string>();
        if (!parent.TryGetProperty("arguments", out var arguments) || arguments.ValueKind != JsonValueKind.Object)
            return result;
        if (!arguments.TryGetProperty(section, out var values) || values.ValueKind != JsonValueKind.Array)
            return result;

        foreach (var item in values.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                result.Add(item.GetString() ?? "");
                continue;
            }

            if (item.ValueKind != JsonValueKind.Object) continue;
            var rules = item.TryGetProperty("rules", out var r) ? r : (JsonElement?)null;
            if (!RulesAllow(rules, features)) continue;
            if (!item.TryGetProperty("value", out var value)) continue;

            if (value.ValueKind == JsonValueKind.String)
                result.Add(value.GetString() ?? "");
            else if (value.ValueKind == JsonValueKind.Array)
            {
                foreach (var v in value.EnumerateArray())
                {
                    var s = v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString();
                    if (s != null) result.Add(s);
                }
            }
        }

        return result;
    }

    public sealed class LibraryArtifact
    {
        public string Name { get; set; } = "";
        public string Path { get; set; } = "";
        public string Url { get; set; } = "";
        public string Sha1 { get; set; } = "";
        public long Size { get; set; }
        public bool IsNative { get; set; }
    }

    /// <summary>筛选当前平台可用的库，返回 artifact 与是否需要解压成 natives。</summary>
    public static List<LibraryArtifact> GetLibraries(JsonElement versionJson, string? preferredSource = null)
    {
        var result = new List<LibraryArtifact>();
        if (!versionJson.TryGetProperty("libraries", out var libraries) || libraries.ValueKind != JsonValueKind.Array)
            return result;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var library in libraries.EnumerateArray())
        {
            var rules = library.TryGetProperty("rules", out var r) ? r : (JsonElement?)null;
            if (!RulesAllow(rules)) continue;

            var name = library.TryGetProperty("name", out var nameProp) ? nameProp.GetString() ?? "" : "";
            var parts = name.Split(':');
            var classifier = parts.Length >= 4 ? parts[3] : null;

            if (library.TryGetProperty("downloads", out var downloads) && downloads.ValueKind == JsonValueKind.Object)
            {
                if (downloads.TryGetProperty("artifact", out var artifact)
                    && ReadArtifact(artifact) is { } resolved
                    && seen.Add(resolved.Path))
                {
                    resolved.Name = name;
                    var isNativeName = classifier != null && classifier.StartsWith("natives-", StringComparison.OrdinalIgnoreCase);
                    var hasNativesField = library.TryGetProperty("natives", out _);
                    resolved.IsNative = isNativeName || hasNativesField;
                    result.Add(resolved);
                }

                // 旧格式：natives 字段 + downloads.classifiers
                if (library.TryGetProperty("natives", out var natives)
                    && natives.ValueKind == JsonValueKind.Object
                    && downloads.TryGetProperty("classifiers", out var classifiers)
                    && classifiers.ValueKind == JsonValueKind.Object
                    && natives.TryGetProperty(GetOsName(), out var nativeClassifier))
                {
                    var archBits = RuntimeInformation.ProcessArchitecture switch
                    {
                        Architecture.X64 => "64",
                        Architecture.X86 => "32",
                        Architecture.Arm64 => "arm64",
                        _ => "64"
                    };
                    var cl = (nativeClassifier.GetString() ?? "").Replace("${arch}", archBits);
                    if (!string.IsNullOrEmpty(cl)
                        && classifiers.TryGetProperty(cl, out var nativeArtifact)
                        && ReadArtifact(nativeArtifact) is { } resolvedNative
                        && seen.Add(resolvedNative.Path))
                    {
                        resolvedNative.Name = name;
                        resolvedNative.IsNative = true;
                        result.Add(resolvedNative);
                    }
                }

                continue;
            }

            // 没有 downloads，按 Maven 坐标拼 URL
            if (parts.Length >= 3)
            {
                var ext = name.Contains('@') ? name.Split('@', 2)[1] : "jar";
                var baseName = name.Split('@', 2)[0];
                var p = baseName.Split(':');
                var path = $"{p[0].Replace('.', '/')}/{p[1]}/{p[2]}/{p[1]}-{p[2]}"
                           + (string.IsNullOrEmpty(classifier) ? "" : $"-{classifier}") + $".{ext}";
                var repo = library.TryGetProperty("url", out var urlProp)
                    ? urlProp.GetString()?.TrimEnd('/')
                    : "https://libraries.minecraft.net";
                if (seen.Add(path))
                {
                    result.Add(new LibraryArtifact
                    {
                        Name = name,
                        Path = path,
                        Url = $"{repo}/{path}",
                        IsNative = classifier != null && classifier.StartsWith("natives-", StringComparison.OrdinalIgnoreCase)
                    });
                }
            }
        }

        return result;
    }

    private static LibraryArtifact? ReadArtifact(JsonElement artifact)
    {
        if (artifact.ValueKind != JsonValueKind.Object) return null;
        var path = artifact.TryGetProperty("path", out var p) ? p.GetString() ?? "" : "";
        var url = artifact.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(url)) return null;
        if (Path.IsPathRooted(path) || path.Split('/', '\\').Any(part => part == "..")) return null;

        return new LibraryArtifact
        {
            Path = path,
            Url = url,
            Sha1 = artifact.TryGetProperty("sha1", out var s) ? s.GetString() ?? "" : "",
            Size = artifact.TryGetProperty("size", out var size) && size.TryGetInt64(out var n) ? n : 0
        };
    }

    /// <summary>读取版本所需的 Java 主版本；老版本 JSON 没有 javaVersion 时按版本号推算。</summary>
    public static int GetRequiredJavaMajor(JsonElement versionJson, string? fallbackVersion = null)
    {
        if (versionJson.TryGetProperty("javaVersion", out var javaVersion)
            && javaVersion.TryGetProperty("majorVersion", out var major)
            && major.TryGetInt32(out var value))
            return value;

        return GuessJavaMajor(fallbackVersion ?? "");
    }

    public static int GuessJavaMajor(string mcVersion)
    {
        // 1.20.5+ 要求 Java 21；1.18+ 要求 Java 17；1.17 要求 Java 16；更早为 Java 8
        if (TryParseVersion(mcVersion, out var major, out var minor))
        {
            if (major > 1) return 21; // 未来的新式版本号（如 26.4.1）默认按新版本处理
            if (major == 1 && minor >= 20) return 21;
            if (major == 1 && minor >= 18) return 17;
            if (major == 1 && minor == 17) return 16;
        }

        return 8;
    }

    private static bool TryParseVersion(string version, out int major, out int minor)
    {
        major = 0;
        minor = 0;
        var parts = version.Split('-', 2)[0].Split('.');
        if (parts.Length < 2) return false;
        return int.TryParse(parts[0], out major) && int.TryParse(parts[1], out minor);
    }
}
