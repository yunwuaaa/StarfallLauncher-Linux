using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using QuartzLauncher.Models;
using QuartzLauncher.Services;

namespace QuartzLauncher.Desktop.Views;

/// <summary>
/// 下载中心。
///
/// 这一页几乎没改逻辑：Core 里的 DownloadManager 已经是「单例 + ObservableCollection」，
/// 而且状态变更加了 INotifyPropertyChanged，Avalonia 的绑定能直接用。
/// 唯一需要补的是「线程切换」——它已经在 DownloadTask.OnPropertyChanged 里走 UiDispatcher，
/// 由 App 启动时绑到 Avalonia 的 Dispatcher 上。
/// </summary>
public partial class DownloadsPage : UserControl
{
    private readonly DownloadManager _manager = DownloadManager.Instance;

    public DownloadsPage()
    {
        InitializeComponent();
        TaskList.ItemsSource = _manager.Tasks;
        _manager.Tasks.CollectionChanged += OnTasksChanged;

        foreach (var task in _manager.Tasks) task.PropertyChanged += OnTaskPropertyChanged;
        UpdateSummary();
    }

    public void Dispose()
    {
        _manager.Tasks.CollectionChanged -= OnTasksChanged;
        foreach (var task in _manager.Tasks) task.PropertyChanged -= OnTaskPropertyChanged;
    }

    private void OnTasksChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems != null)
            foreach (DownloadTask task in e.NewItems) task.PropertyChanged += OnTaskPropertyChanged;

        if (e.OldItems != null)
            foreach (DownloadTask task in e.OldItems) task.PropertyChanged -= OnTaskPropertyChanged;

        UpdateSummary();
    }

    private void OnTaskPropertyChanged(object? sender, PropertyChangedEventArgs e) => UpdateSummary();

    private void UpdateSummary()
    {
        var tasks = _manager.Tasks;
        var running = tasks.Count(t => t.Status == DownloadTaskStatus.Downloading);
        var queued = tasks.Count(t => t.Status == DownloadTaskStatus.Queued);

        EmptyState.IsVisible = tasks.Count == 0;
        TaskList.IsVisible = tasks.Count > 0;

        SummaryText.Text = tasks.Count == 0
            ? "没有正在进行的任务"
            : running == 0 && queued == 0
                ? $"共 {tasks.Count} 个任务，全部已结束"
                : $"{running} 个下载中 · {queued} 个排队 · 共 {tasks.Count} 个任务";
    }

    private void Pause_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: DownloadTask task }) return;

        if (task.Status == DownloadTaskStatus.Downloading) _manager.Pause(task);
        else if (task.Status is DownloadTaskStatus.Paused or DownloadTaskStatus.Queued) _manager.Resume(task);
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: DownloadTask task }) _manager.Cancel(task);
    }

    private void PauseAll_Click(object? sender, RoutedEventArgs e)
    {
        foreach (var task in _manager.Tasks.Where(t => t.Status == DownloadTaskStatus.Downloading))
            _manager.Pause(task);
    }

    private void CancelAll_Click(object? sender, RoutedEventArgs e) => _manager.CancelAll();
}
