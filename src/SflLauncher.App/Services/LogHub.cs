namespace SflLauncher.App.Services;

/// <summary>全局日志广播：Core 的回调通过它把日志送到界面。</summary>
public static class LogHub
{
    public static event Action<string>? Line;

    public static void Emit(string line) => Line?.Invoke(line);

    public static void ClearSubscribers() => Line = null;
}
