namespace SflLauncher.Core.Models;

public sealed class VersionEntry
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = "release";
    public string Url { get; set; } = "";
    public string Sha1 { get; set; } = "";
    public DateTime? ReleaseTime { get; set; }

    public override string ToString() => Id;
}
