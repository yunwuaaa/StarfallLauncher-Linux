using System.IO;
using Newtonsoft.Json;
using QuartzLauncher.Models;
using QuartzLauncher.Platform;

namespace QuartzLauncher.Services;

public class SettingsService
{
    // 曾经用过、现已下线的更新源。用户配置里存着它们时会永远检查不到更新，必须迁移掉。
    private static readonly string[] RetiredUpdateUrls =
    {
        "https://starfall-updater.tail309cd1.ts.net/update.json",
        "http://starfall-updater.tail309cd1.ts.net/update.json",
    };

    private readonly AppPaths _paths;
    public Settings Data { get; private set; }

    private SettingsService(AppPaths paths, Settings data)
    {
        _paths = paths;
        Data = data;
    }

    public static SettingsService Load(AppPaths paths)
    {
        if (!File.Exists(paths.ConfigFile))
        {
            // 全新安装：这是唯一会看到新手教程的情况
            var javaPath = FindJava();
            return new SettingsService(paths, new Settings { JavaPath = javaPath, OnboardingCompleted = false });
        }
        try
        {
            var json = File.ReadAllText(paths.ConfigFile);
            var data = JsonConvert.DeserializeObject<Settings>(json) ?? new Settings();
            if (string.IsNullOrWhiteSpace(data.UpdateManifestUrl))
                data.UpdateManifestUrl = Settings.DefaultUpdateManifestUrl;
            // 已停止服务的旧更新源一律退役到官方地址。
            // 否则老用户升级后仍然去打那台下线的机器：检查永远失败、公告永远不刷新，而界面上什么错都不报。
            for (var i = 0; i < RetiredUpdateUrls.Length; i++)
            {
                if (string.Equals(data.UpdateManifestUrl, RetiredUpdateUrls[i], StringComparison.OrdinalIgnoreCase))
                {
                    data.UpdateManifestUrl = Settings.DefaultUpdateManifestUrl;
                    break;
                }
            }
            if (data.PageAnimationStyle == "cinematic")
            {
                data.PageAnimationStyle = "slide";
                data.AdvancedAnimationEnabled = true;
            }
            if (data.DownloadWorkers == 8)
                data.DownloadWorkers = 64;
            ResolvePortablePaths(data);
            MigrateToOffline(data);
            var service = new SettingsService(paths, data);
            service.Save();
            return service;
        }
        catch
        {
            return new SettingsService(paths, new Settings { JavaPath = FindJava() });
        }
    }

    /// <summary>
    /// 把残留的正版登录状态迁回离线。
    ///
    /// 移植版目前不启用 Microsoft 登录（应用注册尚未获批），
    /// 但用户的配置可能是从上游或早期构建带过来的：
    /// 里面存着过期的 accessToken 和 AuthMode=microsoft。
    /// 如果不清理，启动时会拿着无效 token 去请求，报的是一串看不懂的 401。
    /// </summary>
    private static void MigrateToOffline(Settings data)
    {
        var hasOnlineState =
            data.AuthMode != AuthModes.Offline
            || !string.IsNullOrEmpty(data.AuthAccessToken)
            || !string.IsNullOrEmpty(data.AuthUuid)
            || !string.IsNullOrEmpty(data.ActiveMicrosoftAccountId)
            || (data.MicrosoftAccounts != null && data.MicrosoftAccounts.Count > 0);

        if (!hasOnlineState) return;

        // 正版玩家名比默认的 Steve 有价值，留作离线名
        if (!string.IsNullOrWhiteSpace(data.AuthPlayerName) && !string.IsNullOrWhiteSpace(data.PlayerName)
            && string.Equals(data.PlayerName, "Steve", StringComparison.Ordinal))
        {
            data.PlayerName = data.AuthPlayerName.Trim();
        }

        data.AuthMode = AuthModes.Offline;
        data.AuthUuid = "";
        data.AuthAccessToken = "";
        data.AuthClientToken = "";
        data.AuthPlayerName = "";
        data.ActiveMicrosoftAccountId = "";
        data.MicrosoftRefreshToken = "";
        data.MicrosoftTokenExpiresAt = 0;
        data.MicrosoftAccounts?.Clear();
    }

    public void Save()
    {
        _paths.Ensure();
        var portable = JsonConvert.DeserializeObject<Settings>(JsonConvert.SerializeObject(Data)) ?? new Settings();
        portable.JavaPath = ToStoredPath(Data.JavaPath);
        portable.DetectedJavas = (Data.DetectedJavas ?? new List<JavaInfo>())
            .Select(java => new JavaInfo
            {
                Path = ToStoredPath(java.Path),
                Version = java.Version,
                MajorVersion = java.MajorVersion
            })
            .ToList();
        portable.AuthInjectorPath = StorePortableFile(Data.AuthInjectorPath, "auth");
        portable.AuthAvatarPath = StorePortableFile(Data.AuthAvatarPath, "avatars");
        foreach (var account in portable.MicrosoftAccounts)
            account.AvatarPath = StorePortableFile(account.AvatarPath, "avatars");
        portable.CustomSkinPath = StorePortableFile(Data.CustomSkinPath, "skins");
        portable.ThemeBackgroundImage = StorePortableFile(Data.ThemeBackgroundImage, "backgrounds");
        var json = JsonConvert.SerializeObject(portable, Formatting.Indented);
        File.WriteAllText(_paths.ConfigFile, json);

        // 皮肤文件可能刚被换掉：登录状态下顺手同步给账号（内部有「没变就不发」的判断，
        // 所以这里被高频调用也不会反复上传）
        LauncherHost.RequestSkinSync?.Invoke();
    }

    private static void ResolvePortablePaths(Settings settings)
    {
        settings.JavaPath = ResolveStoredPath(settings.JavaPath);
        settings.DetectedJavas ??= new List<JavaInfo>();
        foreach (var java in settings.DetectedJavas)
            java.Path = ResolveStoredPath(java.Path);
        settings.AuthInjectorPath = ResolveStoredPath(settings.AuthInjectorPath);
        settings.AuthAvatarPath = ResolveStoredPath(settings.AuthAvatarPath);
        settings.MicrosoftAccounts ??= new List<MicrosoftAccount>();
        foreach (var account in settings.MicrosoftAccounts)
            account.AvatarPath = ResolveStoredPath(account.AvatarPath);
        settings.CustomSkinPath = ResolveStoredPath(settings.CustomSkinPath);
        settings.ThemeBackgroundImage = ResolveStoredPath(settings.ThemeBackgroundImage);
    }

    private static string ResolveStoredPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path)) return path;
        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, path));
    }

    private static string ToStoredPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        try
        {
            var fullPath = Path.GetFullPath(path);
            var baseDir = Path.GetFullPath(AppContext.BaseDirectory);
            if (fullPath.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase))
                return Path.GetRelativePath(baseDir, fullPath);
        }
        catch
        {
        }
        return path;
    }

    private static string StorePortableFile(string sourcePath, string subdirectory)
    {
        if (string.IsNullOrWhiteSpace(sourcePath)) return "";
        var resolved = ResolveStoredPath(sourcePath);
        if (!File.Exists(resolved)) return sourcePath;
        try
        {
            var baseDir = Path.GetFullPath(AppContext.BaseDirectory);
            var fullSource = Path.GetFullPath(resolved);
            if (fullSource.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase))
                return Path.GetRelativePath(baseDir, fullSource);

            var targetDir = Path.Combine(baseDir, "Launcher", subdirectory);
            Directory.CreateDirectory(targetDir);
            var target = Path.Combine(targetDir, Path.GetFileName(fullSource));
            File.Copy(fullSource, target, true);
            return Path.GetRelativePath(baseDir, target);
        }
        catch
        {
            return sourcePath;
        }
    }

    private static string FindJava()
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(Path.PathSeparator))
        {
            var candidate = Path.Combine(dir, PlatformInfo.JavaExecutableName);
            if (File.Exists(candidate)) return candidate;
        }
        return "";
    }
}
