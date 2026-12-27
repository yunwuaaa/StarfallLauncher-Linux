using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SflLauncher.Core.Models;

namespace SflLauncher.Core.Services;

public sealed class LaunchCommand
{
    public string FileName { get; set; } = "";
    public List<string> Arguments { get; set; } = new();
    public string WorkingDirectory { get; set; } = "";
}

public sealed class LaunchRequest
{
    public required Instance Instance { get; init; }
    public required string JavaPath { get; init; }
    public required string GameDirectory { get; init; }
    public required string Username { get; init; }
    public int MemoryMb { get; init; } = 2048;
}

/// <summary>根据版本 JSON 组装 java 启动命令（Linux）。</summary>
public sealed class LaunchCommandBuilder
{
    private static readonly Regex PlaceholderRegex = new(@"\$\{([^}]+)\}", RegexOptions.Compiled);

    public LaunchCommand Build(LaunchRequest request)
    {
        var instance = request.Instance;
        var versionId = instance.McVersion;
        var versionDir = Path.Combine(request.GameDirectory, "versions", versionId);
        var jsonPath = Path.Combine(versionDir, versionId + ".json");
        if (!File.Exists(jsonPath))
            throw new FileNotFoundException($"找不到版本 JSON：{jsonPath}");

        if (!File.Exists(request.JavaPath))
            throw new FileNotFoundException($"找不到 Java：{request.JavaPath}");

        using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
        var root = doc.RootElement;

        var librariesDir = Path.Combine(request.GameDirectory, "libraries");
        var assetsDir = Path.Combine(request.GameDirectory, "assets");
        var nativesDir = Path.Combine(versionDir, "natives");
        var clientJar = Path.Combine(versionDir, versionId + ".jar");

        var libraries = VersionRules.GetLibraries(root);
        var classpathEntries = libraries
            .Select(lib => Path.Combine(librariesDir, lib.Path.Replace('/', Path.DirectorySeparatorChar)))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        classpathEntries.Add(clientJar);
        var classpath = string.Join(Path.PathSeparator, classpathEntries);

        var assetIndexName = root.TryGetProperty("assets", out var assetsProp) ? assetsProp.GetString() ?? "" : "";
        if (root.TryGetProperty("assetIndex", out var assetIndex)
            && assetIndex.TryGetProperty("id", out var assetId))
            assetIndexName = assetId.GetString() ?? assetIndexName;

        var versionType = root.TryGetProperty("type", out var typeProp) ? typeProp.GetString() ?? "release" : "release";
        var mainClass = root.TryGetProperty("mainClass", out var mainClassProp)
            ? mainClassProp.GetString() ?? "net.minecraft.client.main.Main"
            : "net.minecraft.client.main.Main";

        var placeholders = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["auth_player_name"] = request.Username,
            ["version_name"] = versionId,
            ["game_directory"] = request.GameDirectory,
            ["assets_root"] = assetsDir,
            ["assets_index_name"] = assetIndexName,
            ["auth_uuid"] = OfflineUuid(request.Username),
            ["auth_access_token"] = "0",
            ["auth_session"] = "0",
            ["user_type"] = "legacy",
            ["version_type"] = versionType,
            ["clientid"] = "0",
            ["auth_xuid"] = "0",
            ["user_properties"] = "{}",
            ["natives_directory"] = nativesDir,
            ["launcher_name"] = "SFL-Linux",
            ["launcher_version"] = "1.0.0",
            ["classpath"] = classpath,
            ["classpath_separator"] = Path.PathSeparator.ToString(),
            ["library_directory"] = librariesDir,
            ["resolution_width"] = "854",
            ["resolution_height"] = "480",
            ["quickPlayPath"] = "",
            ["quickPlaySingleplayer"] = "",
            ["quickPlayMultiplayer"] = "",
            ["quickPlayRealms"] = ""
        };

        var args = new List<string>();

        // 新版 JSON 的 default-user-jvm（官方启动器默认 JVM 参数）
        if (root.TryGetProperty("arguments", out var arguments)
            && arguments.TryGetProperty("default-user-jvm", out _))
        {
            args.AddRange(Substitute(VersionRules.ReadArguments(root, "default-user-jvm"), placeholders));
        }

        var jvmArgs = VersionRules.ReadArguments(root, "jvm");
        if (jvmArgs.Count == 0)
        {
            // 旧版本没有 arguments.jvm，手动补齐
            args.Add($"-Djava.library.path={nativesDir}");
            args.Add("-cp");
            args.Add(classpath);
        }
        else
        {
            args.AddRange(Substitute(jvmArgs, placeholders));
        }

        if (!args.Any(a => a.StartsWith("-Djava.library.path=", StringComparison.Ordinal)))
            args.Add($"-Djava.library.path={nativesDir}");

        // 用户内存设置放最后，覆盖 JSON 里的 MaxRAMPercentage / ErgoHeapSizeLimit
        var memory = Math.Max(512, request.MemoryMb);
        args.Add($"-Xms{Math.Min(memory, 512)}M");
        args.Add($"-Xmx{memory}M");

        args.Add(mainClass);

        var gameArgs = VersionRules.ReadArguments(root, "game");
        if (gameArgs.Count == 0 && root.TryGetProperty("minecraftArguments", out var legacy)
            && legacy.GetString() is { } legacyString)
        {
            gameArgs = legacyString.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        }

        args.AddRange(Substitute(gameArgs, placeholders));

        return new LaunchCommand
        {
            FileName = request.JavaPath,
            Arguments = args,
            WorkingDirectory = request.GameDirectory
        };
    }

    private static List<string> Substitute(IEnumerable<string> source, IReadOnlyDictionary<string, string> placeholders)
    {
        var result = new List<string>();
        foreach (var raw in source)
        {
            if (string.IsNullOrEmpty(raw)) continue;
            var replaced = PlaceholderRegex.Replace(raw, m =>
                placeholders.TryGetValue(m.Groups[1].Value, out var value) ? value : "");
            // 纯占位符且在表里为空的参数直接跳过（如未启用的 quickPlay）
            if (replaced.Length == 0) continue;
            result.Add(replaced);
        }

        return result;
    }

    /// <summary>离线模式 UUID，与 Java 的 UUID.nameUUIDFromBytes("OfflinePlayer:"+name) 一致。</summary>
    public static string OfflineUuid(string username)
    {
        var bytes = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + username));
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x30); // version 3
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80); // variant
        var hex = Convert.ToHexString(bytes).ToLowerInvariant();
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..32]}";
    }
}
