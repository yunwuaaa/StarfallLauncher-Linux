namespace SflLauncher.Core.Models;

/// <summary>安装/下载过程中的进度事件。</summary>
public sealed class InstallProgress
{
    public string Stage { get; set; } = "";
    public string Detail { get; set; } = "";
    public int Completed { get; set; }
    public int Total { get; set; }

    public double Fraction => Total <= 0 ? 0 : Math.Clamp((double)Completed / Total, 0, 1);
}

public sealed class DownloadProgress
{
    public int Completed { get; set; }
    public int Total { get; set; }
    public string Current { get; set; } = "";
}

public sealed class DownloadItem
{
    public string Url { get; set; } = "";
    public string TargetPath { get; set; } = "";
    public string Sha1 { get; set; } = "";
    public long Size { get; set; }
}
