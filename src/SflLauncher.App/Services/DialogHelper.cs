using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;

namespace SflLauncher.App.Services;

public static class DialogHelper
{
    public static Window? Owner =>
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;

    public static async Task<bool> ConfirmAsync(string title, string message)
    {
        var owner = Owner;
        if (owner == null) return false;

        var window = new Window
        {
            Title = title,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };

        var result = false;
        var okButton = new Button { Content = "确定", IsDefault = true, Margin = new Thickness(8, 0, 0, 0), Classes = { "accent" } };
        var cancelButton = new Button { Content = "取消", IsCancel = true };

        okButton.Click += (_, _) => { result = true; window.Close(); };
        cancelButton.Click += (_, _) => window.Close();

        window.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { cancelButton, okButton }
                }
            }
        };

        await window.ShowDialog(owner);
        return result;
    }

    public static async Task InfoAsync(string title, string message)
    {
        var owner = Owner;
        if (owner == null) return;

        var window = new Window
        {
            Title = title,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };

        var okButton = new Button { Content = "确定", IsDefault = true, Classes = { "accent" } };
        okButton.Click += (_, _) => window.Close();

        window.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { okButton }
                }
            }
        };

        await window.ShowDialog(owner);
    }
}
