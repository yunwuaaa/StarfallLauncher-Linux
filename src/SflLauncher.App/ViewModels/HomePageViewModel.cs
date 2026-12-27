using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using SflLauncher.App.Services;

namespace SflLauncher.App.ViewModels;

public sealed class HomePageViewModel : ObservableObject
{
    private bool _isEmpty = true;

    public ObservableCollection<InstanceItemViewModel> Instances { get; } = new();

    public bool IsEmpty
    {
        get => _isEmpty;
        set => SetProperty(ref _isEmpty, value);
    }

    public void Refresh()
    {
        Instances.Clear();
        foreach (var instance in App.Services.Instances.All)
            Instances.Add(new InstanceItemViewModel(instance, Refresh));
        IsEmpty = Instances.Count == 0;
    }
}
