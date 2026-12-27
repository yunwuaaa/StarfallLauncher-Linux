using Avalonia.Controls;
using Avalonia.Interactivity;
using SflLauncher.App.Services;
using SflLauncher.App.ViewModels;

namespace SflLauncher.App.Views;

public partial class HomePage : UserControl
{
    private readonly HomePageViewModel _viewModel = new();

    public HomePage()
    {
        InitializeComponent();
        DataContext = _viewModel;
        _viewModel.Refresh();
    }

    private void OnRefresh(object? sender, RoutedEventArgs e) => _viewModel.Refresh();

    private async void OnNewInstance(object? sender, RoutedEventArgs e)
    {
        var owner = DialogHelper.Owner;
        if (owner == null) return;
        var dialog = new CreateInstanceDialog();
        await dialog.ShowDialog(owner);
        if (dialog.CreatedInstance != null) _viewModel.Refresh();
    }
}
