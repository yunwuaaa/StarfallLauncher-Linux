using System.Diagnostics;
using System.Text;

namespace SflLauncher.Core.Services;

/// <summary>启动 Java 进程并把输出实时回传。</summary>
public sealed class GameLauncher
{
    public async Task<int> RunAsync(LaunchCommand command, string logFile, Action<string>? onLine = null,
        CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = command.FileName,
            WorkingDirectory = command.WorkingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true
        };
        foreach (var arg in command.Arguments) psi.ArgumentList.Add(arg);

        var logDir = Path.GetDirectoryName(logFile);
        if (!string.IsNullOrEmpty(logDir)) Directory.CreateDirectory(logDir);
        using var logWriter = new StreamWriter(logFile, append: false) { AutoFlush = true };
        var gate = new object();

        void WriteLine(string line)
        {
            lock (gate)
            {
                try { logWriter.WriteLine(line); } catch { }
            }

            onLine?.Invoke(line);
        }

        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) => { if (e.Data != null) WriteLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) WriteLine(e.Data); };

        if (!process.Start()) throw new InvalidOperationException("无法启动 Java 进程。");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var registration = ct.Register(() =>
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch
            {
                // 进程可能已退出
            }
        });

        await process.WaitForExitAsync(CancellationToken.None);
        // 等输出流读完
        try { process.WaitForExit(2000); } catch { }
        return process.ExitCode;
    }
}
