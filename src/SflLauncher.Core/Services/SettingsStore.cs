using SflLauncher.Core.Models;

namespace SflLauncher.Core.Services;

public sealed class SettingsStore
{
    private readonly SflPaths _paths;
    private LauncherSettings _settings;

    public SettingsStore(SflPaths paths)
    {
        _paths = paths;
        _settings = JsonStore.Read(paths.SettingsFile, new LauncherSettings());
    }

    public LauncherSettings Current => _settings;

    public LauncherSettings Reload()
    {
        _settings = JsonStore.Read(_paths.SettingsFile, new LauncherSettings());
        return _settings;
    }

    public void Save(LauncherSettings settings)
    {
        _settings = settings;
        JsonStore.Write(_paths.SettingsFile, _settings);
    }

    public string ResolveGameDirectory()
    {
        var dir = _settings.GameDirectory;
        return string.IsNullOrWhiteSpace(dir) ? _paths.DefaultGameDirectory : dir.Trim();
    }
}
