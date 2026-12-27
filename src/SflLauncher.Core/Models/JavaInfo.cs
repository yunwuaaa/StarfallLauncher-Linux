namespace SflLauncher.Core.Models;

public sealed class JavaInfo
{
    public string Path { get; set; } = "";
    public int MajorVersion { get; set; }
    public string VersionString { get; set; } = "";
    public bool Is64Bit { get; set; } = true;

    public string Label => $"Java {MajorVersion}（{VersionString}）";
}
