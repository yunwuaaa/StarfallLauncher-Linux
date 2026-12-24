using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using QuartzLauncher.Models;

namespace QuartzLauncher.Desktop.Services;

/// <summary>
/// 主题切换。
///
/// 原实现是 WPF 的 ThemeManager：往 Application.Current.Resources 里塞 SolidColorBrush、
/// 再用 DynamicResource 让界面重绘，顺便管理壁纸轮播定时器。
/// Avalonia 这边简化成「换一份令牌字典」，所有样式都用 DynamicResource 引用，
/// 换字典即全局生效——壁纸轮播属于附加功能，不在这次移植范围内。
/// </summary>
public static class ThemeService
{
    private static readonly Uri BaseUri = new("avares://starfall-launcher/");
    private static ResourceInclude? _current;
    private static bool _isDark;

    public static bool IsDark => _isDark;

    /// <summary>主题变化后触发，让界面刷新「切换到深色/浅色」这类跟着主题走的文案。</summary>
    public static event Action<bool>? ThemeChanged;

    public static void Apply(bool dark)
    {
        if (Application.Current == null) return;
        _isDark = dark;

        var include = new ResourceInclude(BaseUri)
        {
            Source = new Uri(dark
                ? "avares://starfall-launcher/Themes/Tokens.Dark.axaml"
                : "avares://starfall-launcher/Themes/Tokens.Light.axaml")
        };

        var merged = Application.Current.Resources.MergedDictionaries;
        if (_current != null) merged.Remove(_current);
        merged.Add(include);
        _current = include;

        // FluentTheme 自身的 variant 也跟着切，避免滚动条、下拉弹层还是浅色
        Application.Current.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;

        ThemeChanged?.Invoke(dark);
    }

    public static void Toggle()
    {
        Apply(!_isDark);
        var settings = LauncherHost.Settings;
        settings.Data.ThemeMode = _isDark ? "dark" : "light";
        settings.Save();
    }
}
