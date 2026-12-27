using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using SflLauncher.App.Services;
using SflLauncher.Core.Models;
using SflLauncher.Core.Platform;

namespace SflLauncher.App.Views;

public partial class SettingsPage : UserControl
{
    private readonly List<JavaInfo> _javas = new();
    private bool _loaded;

    public SettingsPage()
    {
        InitializeComponent();
        JdkBox.ItemsSource = new[] { "8", "17", "21", "25" };
        JdkBox.SelectedIndex = 2;
        SourceBox.ItemsSource = new[] { "自动（测速择优）", "官方", "BMCLAPI" };
        SourceBox.SelectedIndex = 0;
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object? sender, RoutedEventArgs e)
    {
        if (_loaded) return;
        _loaded = true;
        LoadFromSettings();
        await RefreshJavaAsync();
    }

    private void LoadFromSettings()
    {
        var s = App.Services.Settings.Current;
        UsernameBox.Text = s.Username;
        GameDirBox.Text = App.Services.ResolveGameDirectory();

        var total = LinuxSystem.GetTotalMemoryMb();
        MemorySlider.Maximum = Math.Max(1024, total > 0 ? total : 8192);
        MemorySlider.Value = Math.Clamp(s.MemoryMb, 512, (int)MemorySlider.Maximum);
        UpdateMemoryText();

        SourceBox.SelectedIndex = s.DownloadSource switch
        {
            "official" => 1,
            "bmclapi" => 2,
            _ => 0
        };
        JavaStatusText.Text = string.IsNullOrWhiteSpace(s.JavaPath) ? "当前：自动探测" : $"当前：{s.JavaPath}";
    }

    private async Task RefreshJavaAsync()
    {
        DetectStatusText.Text = "正在探测...";
        IReadOnlyList<JavaInfo> list;
        try
        {
            list = await Task.Run(() => App.Services.JavaDetector.DetectAll());
        }
        catch (Exception ex)
        {
            DetectStatusText.Text = "探测失败：" + ex.Message;
            return;
        }

        _javas.Clear();
        _javas.AddRange(list);
        JavaBox.ItemsSource = null;
        JavaBox.ItemsSource = list;
        var saved = App.Services.Settings.Current.JavaPath;
        JavaBox.SelectedItem = list.FirstOrDefault(j => string.Equals(j.Path, saved, StringComparison.Ordinal));

        DetectStatusText.Text = list.Count == 0 ? "没有检测到 Java" : $"检测到 {list.Count} 个 Java";
        JavaStatusText.Text = string.IsNullOrWhiteSpace(saved) ? "当前：自动探测" : $"当前：{saved}";
    }

    private async void OnDetectJava(object? sender, RoutedEventArgs e) => await RefreshJavaAsync();

    private void OnUseSelectedJava(object? sender, RoutedEventArgs e)
    {
        if (JavaBox.SelectedItem is not JavaInfo info)
        {
            DetectStatusText.Text = "先在上面的列表里选一个 Java";
            return;
        }

        var settings = App.Services.Settings.Current;
        settings.JavaPath = info.Path;
        App.Services.Settings.Save(settings);
        JavaStatusText.Text = "当前：" + info.Path;
        SaveStatusText.Text = $"已把 Java {info.MajorVersion} 设为默认";
    }

    private async void OnDownloadJdk(object? sender, RoutedEventArgs e)
    {
        if (JdkBox.SelectedItem is not string majorText || !int.TryParse(majorText, out var major)) return;

        DownloadButton.IsEnabled = false;
        JdkStatusText.Text = "准备下载...";
        var progress = new Progress<string>(text => JdkStatusText.Text = text);
        try
        {
            var info = await App.Services.JavaInstaller.InstallAsync(major, progress);
            var settings = App.Services.Settings.Current;
            settings.JavaPath = info.Path;
            App.Services.Settings.Save(settings);
            await RefreshJavaAsync();
            JdkStatusText.Text = $"Java {info.MajorVersion} 安装完成：{info.Path}";
        }
        catch (Exception ex)
        {
            JdkStatusText.Text = "下载失败：" + ex.Message;
        }
        finally
        {
            DownloadButton.IsEnabled = true;
        }
    }

    private async void OnBrowse(object? sender, RoutedEventArgs e)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top == null) return;
        try
        {
            var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "选择游戏目录",
                AllowMultiple = false
            });
            var path = folders.FirstOrDefault()?.TryGetLocalPath();
            if (!string.IsNullOrWhiteSpace(path)) GameDirBox.Text = path;
        }
        catch (Exception ex)
        {
            SaveStatusText.Text = "选择目录失败：" + ex.Message;
        }
    }

    private void OnMemoryChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_loaded) return;
        UpdateMemoryText();
    }

    private void UpdateMemoryText()
    {
        var mb = (int)MemorySlider.Value;
        var total = LinuxSystem.GetTotalMemoryMb();
        MemoryText.Text = total > 0
            ? $"已分配 {mb} MB（本机总内存约 {total} MB，可用约 {LinuxSystem.GetAvailableMemoryMb()} MB）"
            : $"已分配 {mb} MB";
    }

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        var settings = App.Services.Settings.Current;
        settings.Username = string.IsNullOrWhiteSpace(UsernameBox.Text) ? "Player" : UsernameBox.Text.Trim();
        settings.GameDirectory = string.IsNullOrWhiteSpace(GameDirBox.Text) ? null : GameDirBox.Text.Trim();
        settings.MemoryMb = (int)MemorySlider.Value;
        settings.DownloadSource = SourceBox.SelectedIndex switch
        {
            1 => "official",
            2 => "bmclapi",
            _ => "auto"
        };
        if (JavaBox.SelectedItem is JavaInfo info) settings.JavaPath = info.Path;

        App.Services.Settings.Save(settings);
        App.Services.Downloader.MaxConcurrency = Math.Max(1, settings.DownloadThreads);
        SaveStatusText.Text = "已保存";
        JavaStatusText.Text = string.IsNullOrWhiteSpace(settings.JavaPath) ? "当前：自动探测" : $"当前：{settings.JavaPath}";
    }
}
