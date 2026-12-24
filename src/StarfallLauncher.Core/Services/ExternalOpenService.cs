using QuartzLauncher.Platform;

namespace QuartzLauncher.Services;

/// <summary>
/// 打开外部链接。
///
/// 原实现会去枚举 Edge / Chrome 的安装路径（Program Files 下那些 .exe），
/// 在 Linux 上一个都不存在，最终只能抛「无法打开网页」。
/// 现在交给 <see cref="SystemIntegration.OpenUrl"/>：Windows 用 ShellExecute，
/// Linux/macOS 用 xdg-open / open，天然支持用户装的是 Snap、Flatpak 还是原生浏览器。
/// </summary>
public static class ExternalOpenService
{
    public static void OpenUrl(string url) => SystemIntegration.OpenUrl(url);

    public static void OpenFolder(string path) => SystemIntegration.OpenFolder(path);
}
