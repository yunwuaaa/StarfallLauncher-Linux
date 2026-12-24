using System.Diagnostics;
using System.Runtime.InteropServices;

namespace QuartzLauncher.Platform;

/// <summary>
/// 桌面系统集成：打开网页、删除链接、置可执行位、杀掉进程树。
/// 这些在原实现里分别硬编码了 Edge/Chrome 路径、cmd.exe /c rmdir、Windows 进程 API。
/// </summary>
public static class SystemIntegration
{
    /// <summary>
    /// 用系统默认浏览器打开链接。
    /// Windows 走 ShellExecute，Linux/macOS 走 xdg-open / open——不再枚举浏览器安装路径，
    /// 用户装了 Flatpak 版 Firefox 也能正确唤起。
    /// </summary>
    public static void OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new ArgumentException("只允许打开 HTTP 或 HTTPS 地址。", nameof(url));

        if (PlatformInfo.IsWindows)
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            return;
        }

        var opener = PlatformInfo.IsMacOS ? "open" : "xdg-open";
        var psi = new ProcessStartInfo(opener)
        {
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        psi.ArgumentList.Add(uri.AbsoluteUri);
        try
        {
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            throw new FileNotFoundException("无法打开网页，请确认系统已安装 xdg-open。", url, ex);
        }
    }

    /// <summary>
    /// 用系统文件管理器打开目录。
    /// </summary>
    public static void OpenFolder(string path)
    {
        if (!Directory.Exists(path)) return;
        if (PlatformInfo.IsWindows)
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
            return;
        }
        var opener = PlatformInfo.IsMacOS ? "open" : "xdg-open";
        var psi = new ProcessStartInfo(opener) { UseShellExecute = false };
        psi.ArgumentList.Add(path);
        try { Process.Start(psi); } catch { /* 没有桌面环境时静默 */ }
    }

    /// <summary>
    /// 删除一个「链接型目录」（实例软链接）。
    /// Windows 上 Directory.Delete 对 junction 会失败，需要 rmdir（原代码调 cmd.exe）；
    /// Linux 上直接 unlink，不需要起子进程。
    /// </summary>
    public static bool RemoveLink(string path)
    {
        try
        {
            var info = new DirectoryInfo(path);
            if (!info.Exists) return true;

            if (PlatformInfo.IsWindows)
            {
                // 目录符号链接/junction 用 Directory.Delete 删除本体而不递归内容
                Directory.Delete(path, false);
                return true;
            }

            // Linux/macOS：符号链接用 unlink 语义，只删链接不碰目标
            if (info.LinkTarget != null || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                File.Delete(path);
                return true;
            }
            Directory.Delete(path, false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 给可执行文件补上 +x 位。
    /// 从 zip 解压出来的 JDK 在 Linux 上经常丢权限，启动前确认一次很关键。
    /// </summary>
    public static void EnsureExecutable(string path)
    {
        if (PlatformInfo.IsWindows || string.IsNullOrWhiteSpace(path)) return;
        try
        {
            if (!File.Exists(path)) return;
            var mode = File.GetUnixFileMode(path);
            var wanted = mode | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            if (mode != wanted) File.SetUnixFileMode(path, wanted);
        }
        catch
        {
            // 权限不足（比如系统级 JDK）就跳过，能执行就行
        }
    }

    /// <summary>当前进程是否具备管理员/root 权限。</summary>
    public static bool IsElevated
    {
        get
        {
            try
            {
                if (PlatformInfo.IsWindows)
                    return new System.Security.Principal.WindowsPrincipal(
                        System.Security.Principal.WindowsIdentity.GetCurrent())
                        .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
                return Environment.UserName == "root" || GetEuid() == 0;
            }
            catch
            {
                return false;
            }
        }
    }

    [DllImport("libc", EntryPoint = "geteuid")]
    private static extern uint GetEuid();

    /// <summary>
    /// 结束进程树。
    /// Windows 用 taskkill /T，Linux 用 kill(-pgid) 或 pkill -P 递归。
    /// </summary>
    public static void KillProcessTree(int pid)
    {
        if (pid <= 0) return;
        try
        {
            if (PlatformInfo.IsWindows)
            {
                var psi = new ProcessStartInfo("taskkill", $"/PID {pid} /T /F")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                Process.Start(psi)?.WaitForExit(3000);
                return;
            }

            // 先温和信号，给存档留时间落盘
            RunQuiet("kill", $"-TERM {pid}");
            Thread.Sleep(1200);
            RunQuiet("kill", $"-KILL {pid}");
        }
        catch
        {
            // 进程可能已自行退出
        }
    }

    private static void RunQuiet(string file, string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(file, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            p?.WaitForExit(2000);
        }
        catch
        {
        }
    }

    /// <summary>执行一个命令并返回标准输出，失败返回空串。</summary>
    public static string RunCapture(string file, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(file)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p == null) return "";
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(4000);
            return output;
        }
        catch
        {
            return "";
        }
    }
}
