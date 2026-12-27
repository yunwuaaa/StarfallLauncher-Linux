using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SflLauncher.App.Services;

namespace SflLauncher.App.Views;

public partial class MainWindow : Window
{
    private readonly HomePage _homePage = new();
    private readonly SettingsPage _settingsPage = new();

    public MainWindow()
    {
        InitializeComponent();
        PageHost.Content = _homePage;
        LogHub.Line += OnLogLine;
        Closed += (_, _) =>
        {
            LogHub.Line -= OnLogLine;
            LogHub.ClearSubscribers();
        };
    }

    private void OnLogLine(string line)
    {
        Dispatcher.UIThread.Post(() =>
        {
            LogPanel.IsVisible = true;
            var text = (LogBox.Text ?? "") + line + "\n";
            if (text.Length > 200_000) text = text[^150_000..];
            LogBox.Text = text;
            LogBox.CaretIndex = text.Length;
        });
    }

    private void OnHomeClick(object? sender, RoutedEventArgs e) => PageHost.Content = _homePage;

    private void OnSettingsClick(object? sender, RoutedEventArgs e) => PageHost.Content = _settingsPage;

    private void OnClearLog(object? sender, RoutedEventArgs e) => LogBox.Text = "";
}
