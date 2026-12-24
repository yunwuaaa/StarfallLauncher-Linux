namespace QuartzLauncher.Platform;

/// <summary>
/// UI 线程调度抽象。
/// 原实现散落在 Models/DownloadTask、Models/ItemProgress、Services/DownloadManager 里，
/// 直接调用 <c>Application.Current?.Dispatcher.Invoke</c>——这是 WPF 类型，抽 Core 时必须拿掉。
///
/// 用法：桌面端在 App 启动时调用 <c>UiDispatcher.Bind(...)</c> 指向 Avalonia 的 Dispatcher.UIThread。
/// 没有注册（命令行 / 单元测试）时退化为同步直调，行为依然正确。
/// </summary>
public static class UiDispatcher
{
    private static Action<Action>? _post;
    private static Action<Action>? _send;

    /// <summary>是否已经绑定到某个 UI 框架。</summary>
    public static bool IsBound => _post != null;

    /// <summary>
    /// 注入调度实现。
    /// <paramref name="post"/> 用于异步投递（原来的 BeginInvoke）；
    /// <paramref name="send"/> 用于同步等待（原来的 Invoke），不传则复用 post。
    /// </summary>
    public static void Bind(Action<Action> post, Action<Action>? send = null)
    {
        _post = post;
        _send = send ?? post;
    }

    /// <summary>把回调异步投递到 UI 线程；未绑定时立即在当前线程执行。</summary>
    public static void Post(Action action)
    {
        if (action == null) return;
        var invoke = _post;
        if (invoke == null)
        {
            action();
            return;
        }
        try
        {
            invoke(action);
        }
        catch
        {
            // UI 已退出（Dispatcher 关闭）时不要让后台下载任务炸掉
        }
    }

    /// <summary>同步在 UI 线程执行；未绑定时立即在当前线程执行。</summary>
    public static void Send(Action action)
    {
        if (action == null) return;
        var invoke = _send;
        if (invoke == null)
        {
            action();
            return;
        }
        try
        {
            invoke(action);
        }
        catch
        {
            action();
        }
    }
}
