using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using QuartzLauncher.Models;
using QuartzLauncher.Platform;
using QuartzLauncher.Services;

namespace QuartzLauncher.Desktop.Views;

/// <summary>
/// 首页：实例卡片 + 一键启动。
///
/// 对应 WPF 版 HomePage.xaml(547 行) + HomePage.xaml.cs(2415 行)。
/// 原版那两千多行里包含壁纸、彩蛋、公告弹窗、大厅入口、播放器……这里只保留
/// 「看到实例 → 补齐文件 → 启动 → 看进度」这条主链路，其余按需再加。
/// </summary>
public partial class HomePage : UserControl
{
    private readonly MinecraftService _minecraft;
    private readonly InstanceStore _store;
    private readonly List<Instance> _instances = new();
    private readonly Dictionary<string, Border> _cards = new();

    private Instance? _selected;
    private bool _launching;
    private Process? _gameProcess;
    private StreamWriter? _logWriter;

    public HomePage()
    {
        InitializeComponent();
        _minecraft = new MinecraftService(LauncherHost.Paths, LauncherHost.Settings);
        _store = new InstanceStore(LauncherHost.Paths.InstancesDir);
        LauncherHost.Paths.EnsureGame();
        Refresh();
    }

    public void Refresh()
    {
        _instances.Clear();
        _instances.AddRange(_store.List());

        _cards.Clear();
        InstancePanel.Children.Clear();
        EmptyState.IsVisible = _instances.Count == 0;

        foreach (var instance in _instances)
        {
            var card = BuildCard(instance);
            _cards[instance.Id] = card;
            InstancePanel.Children.Add(card);
        }

        var keep = _instances.FirstOrDefault(i => i.Id == _selected?.Id) ?? _instances.FirstOrDefault();
        Select(keep);

        SubtitleText.Text = _instances.Count == 0
            ? "建个实例就能开玩了"
            : $"共 {_instances.Count} 个实例 · 游戏目录 {LauncherHost.Paths.MinecraftDir}";
    }

    // ------------------------------------------------------------------ 卡片

    private Border BuildCard(Instance instance)
    {
        var title = new TextBlock { Text = instance.Name };
        title.Classes.Add("cardTitle");

        var subtitle = new TextBlock { Text = instance.Detail };
        subtitle.Classes.Add("cardSub");

        var badge = new Border
        {
            Child = new TextBlock
            {
                Text = instance.Loader == "vanilla"
                    ? "原版"
                    : char.ToUpper(instance.Loader[0]) + instance.Loader[1..]
            }
        };
        badge.Classes.Add("loaderBadge");

        var stack = new StackPanel();
        stack.Children.Add(title);
        stack.Children.Add(subtitle);
        stack.Children.Add(badge);

        var card = new Border
        {
            Height = 118,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 0, 12, 12),
            Padding = new Thickness(18, 16),
            Child = stack,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        card.Classes.Add("card");

        card.PointerPressed += (_, _) => Select(instance);
        card.DoubleTapped += (_, _) =>
        {
            Select(instance);
            _ = LaunchAsync();
        };

        return card;
    }

    private void Select(Instance? instance)
    {
        _selected = instance;

        foreach (var (id, card) in _cards)
        {
            if (id == instance?.Id) card.Classes.Add("selected");
            else card.Classes.Remove("selected");
        }

        LaunchButton.IsEnabled = instance != null && !_launching;
        FillInstanceSettings(instance);

        if (instance == null)
        {
            GreetingText.Text = "准备好开始了吗";
            return;
        }

        // 顺手提示 Java 是否满足，避免点了启动才报错
        var required = _minecraft.GetRequiredJavaMajor(instance);
        var java = JavaService.SelectForMajor(required, instance.JavaPath, LauncherHost.Settings.Data.JavaPath);
        GreetingText.Text = java == null
            ? $"{instance.Name} 需要 Java {required}，还没找到"
            : $"准备启动 {instance.Name}";
    }

    // ------------------------------------------------------------------ 实例设置

    private void FillInstanceSettings(Instance? instance)
    {
        InstanceSettingsCard.IsVisible = instance != null;
        DeleteConfirm.IsVisible = false;
        InstanceSaveStatus.Text = "";
        if (instance == null) return;

        InstanceSettingsTitle.Text = "实例设置 · " + instance.Name;
        InstanceJavaBox.Text = instance.JavaPath ?? "";
        InstanceMemoryBox.Text = Math.Clamp(instance.MemoryMb, 0, 131072).ToString();
        InstanceJvmBox.Text = instance.JvmArguments ?? "";
        InstanceDirBox.Text = instance.CustomGameDir ?? "";
    }

    private void SaveInstance_Click(object? sender, RoutedEventArgs e)
    {
        if (_selected == null) return;

        _selected.JavaPath = InstanceJavaBox.Text?.Trim() ?? "";
        _selected.MemoryMb = int.TryParse((InstanceMemoryBox.Text ?? "").Trim(), out var memory)
            ? Math.Clamp(memory, 0, 131072)
            : 0;
        _selected.JvmArguments = InstanceJvmBox.Text?.Trim() ?? "";
        _selected.CustomGameDir = InstanceDirBox.Text?.Trim() ?? "";

        try
        {
            InstanceStore.WriteMetadata(
                Path.Combine(LauncherHost.Paths.InstancesDir, _selected.Id), _selected);
            InstanceSaveStatus.Text = "已保存 · " + DateTime.Now.ToString("HH:mm:ss");
        }
        catch (Exception ex)
        {
            InstanceSaveStatus.Text = "保存失败：" + ex.Message;
            return;
        }

        // 内存/Java 变了，顶部那句「准备启动 / 还没找到 Java」要跟着重算
        Select(_selected);
        InstanceSaveStatus.Text = "已保存 · " + DateTime.Now.ToString("HH:mm:ss");
    }

    private void DeleteInstance_Click(object? sender, RoutedEventArgs e)
    {
        if (_selected == null) return;

        var others = _instances.Count(i => i.Id != _selected.Id &&
            string.Equals(i.VersionId, _selected.VersionId, StringComparison.OrdinalIgnoreCase));
        DeleteConfirmText.Text = others == 0
            ? $"确定删除「{_selected.Name}」？实例目录和版本 {_selected.VersionId} 的文件都会被删掉，无法撤销。"
            : $"确定删除「{_selected.Name}」？只删这个实例的目录——版本 {_selected.VersionId} 还有 {others} 个实例在用，文件会保留。";
        DeleteConfirm.IsVisible = true;
    }

    private void CancelDelete_Click(object? sender, RoutedEventArgs e)
        => DeleteConfirm.IsVisible = false;

    private void ConfirmDelete_Click(object? sender, RoutedEventArgs e)
    {
        if (_selected == null) return;

        var target = _selected;
        try
        {
            InstanceDeletionService.Delete(LauncherHost.Paths, LauncherHost.Settings.Data, target);
        }
        catch (Exception ex)
        {
            DeleteConfirmText.Text = "删除失败：" + ex.Message;
            return;
        }

        _selected = null;
        Refresh();
        SubtitleText.Text = $"已删除「{target.Name}」";
    }

    // ------------------------------------------------------------------ 启动

    private async void Launch_Click(object? sender, RoutedEventArgs e) => await LaunchAsync();

    private async Task LaunchAsync()
    {
        if (_selected == null || _launching) return;

        _launching = true;
        LaunchButton.IsEnabled = false;
        LaunchButton.Content = "启动中…";
        RunHint.IsVisible = false;
        ShowProgress(true, 0, "正在校验游戏文件…");

        try
        {
            var instance = _selected;

            // 1) 缺什么补什么
            var missing = await _minecraft.PrepareLaunchAsync(instance);
            if (missing.Count > 0)
            {
                var totalMb = missing.Sum(m => m.Size) / 1024 / 1024;
                ShowProgress(true, 0, $"需要下载 {missing.Count} 个文件（约 {totalMb} MB）");

                var task = await DownloadManager.Instance.EnqueueAsync(
                    $"补齐 {instance.Name} 的运行文件", missing,
                    LauncherHost.Settings.Data.DownloadWorkers);

                var finished = new TaskCompletionSource<bool>();
                void OnChanged(object? s, System.ComponentModel.PropertyChangedEventArgs args)
                {
                    if (args.PropertyName != nameof(DownloadTask.Status)) return;
                    if (task.Status == DownloadTaskStatus.Completed) finished.TrySetResult(true);
                    else if (task.Status is DownloadTaskStatus.Failed or DownloadTaskStatus.Cancelled)
                        finished.TrySetResult(false);
                }

                task.PropertyChanged += OnChanged;
                var ok = await finished.Task;
                task.PropertyChanged -= OnChanged;

                if (!ok)
                {
                    ShowProgress(true, 0, "下载失败：" + (string.IsNullOrWhiteSpace(task.Error) ? "未知原因" : task.Error));
                    return;
                }
            }

            // 2) 拼命令并启动
            ShowProgress(true, 0.98, "正在启动 Java 进程…");
            var (java, args, cwd, offline) = _minecraft.BuildCommand(instance);

            var logDir = Path.Combine(LauncherHost.Paths.Root, "logs");
            Directory.CreateDirectory(logDir);
            var logPath = Path.Combine(logDir, $"launch-{DateTime.Now:yyyyMMdd-HHmmss}.log");
            _logWriter = new StreamWriter(logPath, append: false) { AutoFlush = true };
            _logWriter.WriteLine($"[启动] Java: {java}");
            _logWriter.WriteLine($"[启动] 工作目录: {cwd}");
            _logWriter.WriteLine($"[启动] 会话: {(offline ? "离线" : "正版")}");
            _logWriter.WriteLine(new string('-', 60));

            var psi = new ProcessStartInfo(java)
            {
                WorkingDirectory = cwd,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var arg in args) psi.ArgumentList.Add(arg);

            _gameProcess = Process.Start(psi) ?? throw new IOException("无法创建游戏进程");
            _gameProcess.OutputDataReceived += (_, e) => WriteLog(e.Data);
            _gameProcess.ErrorDataReceived += (_, e) => WriteLog(e.Data);
            _gameProcess.BeginOutputReadLine();
            _gameProcess.BeginErrorReadLine();

            var pid = _gameProcess.Id;
            _logWriter.WriteLine($"[启动] PID {pid}");
            ShowProgress(false, 0, "");
            RunHint.IsVisible = true;
            RunHint.Text = $"游戏已启动（PID {pid}），日志：{logPath}";

            _gameProcess.EnableRaisingEvents = true;
            _gameProcess.Exited += (_, _) =>
            {
                var code = -1;
                try { code = _gameProcess?.ExitCode ?? -1; } catch { }
                _logWriter?.WriteLine($"[退出] 代码 {code}");
                _logWriter?.Dispose();
                _logWriter = null;
                _launching = false;
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    LaunchButton.Content = "启动游戏";
                    LaunchButton.IsEnabled = true;
                    RunHint.Text = code == 0
                        ? "游戏已正常退出，日志已保存"
                        : $"游戏异常退出（代码 {code}），看一下日志确认原因";
                });
            };
        }
        catch (Exception ex)
        {
            ShowProgress(true, 0, ex.Message);
            _logWriter?.WriteLine("[错误] " + ex);
            _logWriter?.Dispose();
            _logWriter = null;
        }
        finally
        {
            if (_gameProcess == null || _gameProcess.HasExited)
            {
                _launching = false;
                LaunchButton.Content = "启动游戏";
                LaunchButton.IsEnabled = _selected != null;
            }
        }
    }

    private void WriteLog(string? line)
    {
        if (line == null || _logWriter == null) return;
        try { _logWriter.WriteLine(line); } catch { }
    }

    private void ShowProgress(bool visible, double value, string text)
    {
        ProgressPanel.IsVisible = visible;
        LaunchProgress.IsIndeterminate = visible && value <= 0;
        if (!LaunchProgress.IsIndeterminate) LaunchProgress.Value = value;
        ProgressText.Text = text;
    }

    // ------------------------------------------------------------------ 其他

    private void ToggleCreate_Click(object? sender, RoutedEventArgs e)
        => CreatePanel.IsVisible = !CreatePanel.IsVisible;

    private void Create_Click(object? sender, RoutedEventArgs e)
    {
        var name = NewNameBox.Text?.Trim() ?? "";
        var version = NewVersionBox.Text?.Trim() ?? "";

        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(version))
        {
            SubtitleText.Text = "实例名称和版本号都要填";
            return;
        }

        var id = Slugify(name);
        if (_instances.Any(i => i.Id == id))
        {
            SubtitleText.Text = $"实例 {id} 已存在，换个名字";
            return;
        }

        _store.Create(new Instance
        {
            Id = id,
            Name = name,
            VersionId = version,
            McVersion = version,
            Loader = "vanilla"
        });

        NewNameBox.Text = "";
        NewVersionBox.Text = "";
        CreatePanel.IsVisible = false;
        _selected = null;
        Refresh();
    }

    private void OpenGameDir_Click(object? sender, RoutedEventArgs e)
    {
        LauncherHost.Paths.EnsureGame();
        SystemIntegration.OpenFolder(LauncherHost.Paths.MinecraftDir);
    }

    private static string Slugify(string name)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var ch in name.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(ch);
            else if (ch is ' ' or '-' or '_') sb.Append('-');
        }
        var slug = sb.ToString().Trim('-');
        return string.IsNullOrEmpty(slug) ? "instance-" + Guid.NewGuid().ToString("N")[..6] : slug;
    }
}
