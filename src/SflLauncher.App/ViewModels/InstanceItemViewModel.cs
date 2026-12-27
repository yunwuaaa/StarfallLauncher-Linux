using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SflLauncher.App.Services;
using SflLauncher.Core.Models;

namespace SflLauncher.App.ViewModels;

public sealed class InstanceItemViewModel : ObservableObject
{
    private readonly Instance _instance;
    private readonly Action _refresh;
    private bool _isRunning;
    private string _status = "";

    public InstanceItemViewModel(Instance instance, Action refresh)
    {
        _instance = instance;
        _refresh = refresh;

        LaunchCommand = new AsyncRelayCommand(LaunchAsync, () => !IsRunning);
        OpenFolderCommand = new RelayCommand(OpenFolder);
        DeleteCommand = new AsyncRelayCommand(DeleteAsync);
    }

    public string Name => _instance.Name;
    public string VersionLabel => $"Minecraft {_instance.McVersion}";
    public string LastPlayedLabel => _instance.LastPlayedAt is { } t
        ? $"上次启动：{t.ToLocalTime():yyyy-MM-dd HH:mm}"
        : "尚未启动";

    public string Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }

    public bool IsRunning
    {
        get => _isRunning;
        set
        {
            if (SetProperty(ref _isRunning, value))
            {
                OnPropertyChanged(nameof(LaunchLabel));
                ((AsyncRelayCommand)LaunchCommand).NotifyCanExecuteChanged();
            }
        }
    }

    public string LaunchLabel => IsRunning ? "运行中" : "启动";

    public IAsyncRelayCommand LaunchCommand { get; }
    public IRelayCommand OpenFolderCommand { get; }
    public IAsyncRelayCommand DeleteCommand { get; }

    private async Task LaunchAsync()
    {
        if (IsRunning) return;
        IsRunning = true;
        Status = "启动中...";
        LogHub.Emit($"===== 启动 {Name}（Minecraft {_instance.McVersion}）=====");
        try
        {
            var code = await App.Services.LaunchAsync(_instance, LogHub.Emit);
            Status = $"已退出（{(code == 0 ? "正常" : "代码 " + code)}）";
            LogHub.Emit($"===== 游戏已退出，退出码 {code} =====");
        }
        catch (Exception ex)
        {
            Status = "启动失败";
            LogHub.Emit("启动失败：" + ex.Message);
            await DialogHelper.InfoAsync("启动失败", ex.Message);
        }
        finally
        {
            IsRunning = false;
        }
    }

    private void OpenFolder()
    {
        try
        {
            var dir = App.Services.ResolveGameDirectory();
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("xdg-open", new[] { dir })
            {
                UseShellExecute = false
            });
        }
        catch
        {
            // 没有桌面环境时忽略
        }
    }

    private async Task DeleteAsync()
    {
        var ok = await DialogHelper.ConfirmAsync("删除实例",
            $"确定删除实例「{Name}」吗？\n只会移除启动器里的实例记录，不会删除已下载的游戏文件。");
        if (!ok) return;
        App.Services.Instances.Remove(_instance.Id);
        _refresh();
    }
}
