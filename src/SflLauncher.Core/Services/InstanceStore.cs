using SflLauncher.Core.Models;

namespace SflLauncher.Core.Services;

public sealed class InstanceStore
{
    private readonly SflPaths _paths;
    private readonly List<Instance> _items;

    public InstanceStore(SflPaths paths)
    {
        _paths = paths;
        _items = JsonStore.Read(paths.InstancesFile, new List<Instance>());
    }

    public IReadOnlyList<Instance> All => _items.OrderByDescending(i => i.LastPlayedAt ?? i.CreatedAt).ToList();

    public Instance? Find(string id) => _items.FirstOrDefault(i => i.Id == id);

    public Instance Add(Instance instance)
    {
        _items.Add(instance);
        Save();
        return instance;
    }

    public bool Remove(string id)
    {
        var removed = _items.RemoveAll(i => i.Id == id) > 0;
        if (removed) Save();
        return removed;
    }

    public void Update(Instance instance)
    {
        var index = _items.FindIndex(i => i.Id == instance.Id);
        if (index >= 0) _items[index] = instance;
        else _items.Add(instance);
        Save();
    }

    public void Save() => JsonStore.Write(_paths.InstancesFile, _items);
}
