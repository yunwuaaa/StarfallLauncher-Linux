using Avalonia.Controls;
using Avalonia.Interactivity;
using SflLauncher.App.Services;
using SflLauncher.Core.Models;

namespace SflLauncher.App.Views;

public partial class CreateInstanceDialog : Window
{
    private readonly List<VersionEntry> _versions = new();
    private readonly CancellationTokenSource _cts = new();
    private bool _busy;

    public Instance? CreatedInstance { get; private set; }

    public CreateInstanceDialog()
    {
        InitializeComponent();
    }

    protected override async void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        CreateButton.IsEnabled = false;
        StatusText.Text = "正在获取版本列表...";
        try
        {
            var list = await App.Services.GetReleasesAsync(_cts.Token);
            _versions.Clear();
            _versions.AddRange(list);
            VersionBox.ItemsSource = _versions.Select(v => v.Id).ToList();
            if (_versions.Count > 0) VersionBox.SelectedIndex = 0;
            StatusText.Text = _versions.Count > 0
                ? $"共 {_versions.Count} 个正式版，默认最新版本"
                : "没有获取到版本列表";
            CreateButton.IsEnabled = _versions.Count > 0;
        }
        catch (Exception ex)
        {
            StatusText.Text = "获取版本列表失败：" + ex.Message;
        }
    }

    private async void OnCreate(object? sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var index = VersionBox.SelectedIndex;
        if (index < 0 || index >= _versions.Count)
        {
            StatusText.Text = "请选择一个版本";
            return;
        }

        _busy = true;
        CreateButton.IsEnabled = false;
        CancelButton.IsEnabled = false;
        VersionBox.IsEnabled = false;
        NameBox.IsEnabled = false;
        StatusText.Text = "准备下载...";

        var progress = new Progress<InstallProgress>(p =>
        {
            ProgressBar.Value = p.Fraction * 100;
            StatusText.Text = string.IsNullOrEmpty(p.Detail)
                ? p.Stage
                : $"{p.Stage}：{p.Detail}（{p.Completed}/{p.Total}）";
        });

        try
        {
            var instance = await App.Services.CreateInstanceAsync(NameBox.Text ?? "", _versions[index], progress, _cts.Token);
            CreatedInstance = instance;
            ProgressBar.Value = 100;
            StatusText.Text = "创建完成";
            Close();
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "已取消";
        }
        catch (Exception ex)
        {
            StatusText.Text = "创建失败：" + ex.Message;
        }
        finally
        {
            _busy = false;
            CreateButton.IsEnabled = true;
            CancelButton.IsEnabled = true;
            VersionBox.IsEnabled = true;
            NameBox.IsEnabled = true;
        }
    }

    private void OnCancel(object? sender, RoutedEventArgs e)
    {
        _cts.Cancel();
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _cts.Cancel();
        base.OnClosed(e);
    }
}
