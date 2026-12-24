using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using QuartzLauncher.Models;
using QuartzLauncher.Platform;

namespace QuartzLauncher.Services;

public sealed record JavaScanProgress(double Fraction, string Message, int FoundCount);

public sealed record JavaDownloadOption(
    int MajorVersion,
    string Version,
    string DownloadUrl,
    string Sha256,
    long Size,
    string FileName)
{
    public string Label => $"Java {MajorVersion} · Temurin {Version}";
}

public static class JavaService
{
    private const int ProbeTimeoutMs = 15000;

    /// <summary>
    /// 自装 JDK 的根目录。
    /// 原实现写死 <c>C:\QuartzLauncher\Java</c>，在 Linux 上会试图往根目录建文件夹。
    /// 改为跟随平台：Windows 仍是程序目录下的 java/，Linux 走 XDG 数据目录。
    /// </summary>
    private static string JavaInstallRoot => Path.Combine(PlatformInfo.UserConfigRoot, "java");
    private static readonly HttpClient AdoptiumClient = CreateAdoptiumClient();
    private static readonly SemaphoreSlim InstallLock = new(1, 1);

    public static string InstallDirectory => JavaInstallRoot;

    private static HttpClient CreateAdoptiumClient()
    {
        var client = HttpClients.Create(TimeSpan.FromMinutes(2));
        client.DefaultRequestHeaders.UserAgent.ParseAdd("QuartzLauncher/1.0");
        return client;
    }

    public static List<JavaInfo> DetectAll()
    {
        var result = new ConcurrentBag<JavaInfo>();

        // 非 Windows 先走平台原生位置（/usr/lib/jvm、JAVA_HOME、SDKMAN、JetBrains JBR…），
        // 这些目录在原实现里一个都覆盖不到。
        // 注意：这里**不能**提前 return——启动器自己下载的 JDK 在 JavaInstallRoot，
        // 那条路径只在下面 GetCandidateFolders() 的扫描里，提前返回会导致「装好了却找不到」。
        if (!PlatformInfo.IsWindows)
        {
            foreach (var info in JavaLocator.DiscoverAll()) result.Add(info);
        }

        var folders = GetCandidateFolders();
        var trustedFolders = GetTrustedFolders();
        var candidates = SearchJavaFolders(folders, trustedFolders);
        candidates.AddRange(GetPathJavaFolders());
        candidates = candidates.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        Parallel.ForEach(candidates, new ParallelOptions { MaxDegreeOfParallelism = 4 }, folder =>
        {
            var info = ProbeJava(Path.Combine(folder, PlatformInfo.JavaExecutableName));
            if (info != null) result.Add(info);
        });

        return result
            .GroupBy(info => info.Path, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(info => Math.Abs(info.MajorVersion - 21))
            .ThenByDescending(info => info.MajorVersion)
            .ThenBy(info => info.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static JavaInfo? DetectByMajor(int major) =>
        DetectAll().FirstOrDefault(info => info.MajorVersion == major);

    public static int RequiredMajorVersion(string mcVersion)
    {
        try
        {
            var parts = mcVersion.Split('.');
            var major = int.Parse(parts[0]);
            var minor = parts.Length > 1 ? int.Parse(parts[1]) : 0;
            var patch = parts.Length > 2 ? int.Parse(parts[2]) : 0;
            if (major >= 26) return 25;
            if (major == 1 && minor <= 16) return 8;
            if (major == 1 && minor <= 20 && patch < 5) return 17;
            if (major == 1 && minor <= 21 && patch < 9) return 21;
            if (major == 1 && minor >= 22) return 25;
            return 21;
        }
        catch
        {
            return 21;
        }
    }

    public static JavaInfo? ProbeJava(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        try
        {
            var javaPath = Path.GetFullPath(path.Trim().Trim('"'));
            if (!File.Exists(javaPath)) return null;

            var psi = new ProcessStartInfo
            {
                FileName = javaPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("-XshowSettings:properties");
            psi.ArgumentList.Add("-version");

            using var process = Process.Start(psi);
            if (process == null) return null;

            var standardOutput = process.StandardOutput.ReadToEndAsync();
            var standardError = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(ProbeTimeoutMs))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return null;
            }

            var output = string.Join(Environment.NewLine,
                standardError.GetAwaiter().GetResult(),
                standardOutput.GetAwaiter().GetResult());
            if (string.IsNullOrWhiteSpace(output) || process.ExitCode != 0) return null;

            var lowerOutput = output.ToLowerInvariant();
            if (lowerOutput.Contains("/lib/ext exists")
                || lowerOutput.Contains("a fatal error")
                || lowerOutput.Contains("error: ")) return null;
            // Windows 的 java -version 会打印 "64-Bit Server VM"；
            // Linux/macOS 打印的是 "OpenJDK 64-Bit Server VM"，但某些发行版包会省略。
            // 统一改看 sun.arch.data.model / os.arch，避免把正常的 Linux JDK 判死。
            if (!Is64BitJava(lowerOutput, output)) return null;

            var version = ParseJavaVersion(output);
            if (version == null) return null;

            return new JavaInfo
            {
                Path = javaPath,
                Version = version,
                MajorVersion = ParseMajorVersion(version)
            };
        }
        catch
        {
            return null;
        }
    }

    public static JavaInfo? FindForVersion(string mcVersion)
    {
        var requiredMajor = RequiredMajorVersion(mcVersion);
        return SelectForMajor(requiredMajor);
    }

    public static bool IsCompatible(JavaInfo? java, int requiredMajor) =>
        java != null && requiredMajor > 0 && java.MajorVersion == requiredMajor;

    public static JavaInfo? SelectForMajor(
        int requiredMajor,
        string? instancePath = null,
        string? globalPath = null,
        IEnumerable<JavaInfo>? detected = null,
        bool autoSelect = true)
    {
        if (requiredMajor <= 0) return null;

        var instanceJava = ProbeJava(instancePath ?? "");
        if (IsCompatible(instanceJava, requiredMajor)) return instanceJava;

        if (autoSelect)
        {
            if (detected != null)
            {
                foreach (var cached in detected.Where(java => java.MajorVersion == requiredMajor))
                {
                    var java = ProbeJava(cached.Path);
                    if (IsCompatible(java, requiredMajor)) return java;
                }
            }

            try
            {
                var scanned = DetectAll();
                var match = scanned.FirstOrDefault(java => IsCompatible(java, requiredMajor));
                if (match != null) return match;
            }
            catch
            {
            }
        }

        var globalJava = ProbeJava(globalPath ?? "");
        return IsCompatible(globalJava, requiredMajor) ? globalJava : null;
    }

    public static Task<JavaDownloadOption?> GetDownloadOptionAsync(
        int majorVersion,
        CancellationToken cancellationToken = default) =>
        majorVersion < 8
            ? Task.FromResult<JavaDownloadOption?>(null)
            : GetLatestDownloadAsync(majorVersion, cancellationToken);

    public static async Task<List<JavaDownloadOption>> GetDownloadOptionsAsync(
        CancellationToken cancellationToken = default)
    {
        var releases = await GetAvailableReleaseNumbersAsync(cancellationToken);
        var requests = releases.Select(release => GetLatestDownloadAsync(release, cancellationToken));
        var results = await Task.WhenAll(requests);
        return results
            .Where(option => option != null)
            .Cast<JavaDownloadOption>()
            .OrderByDescending(option => option.MajorVersion)
            .ThenByDescending(option => option.Version, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static JavaInfo? FindInstalled(int majorVersion)
    {
        var installRoot = GetInstallRoot(majorVersion);
        if (!Directory.Exists(installRoot)) return null;
        try
        {
            var exeName = PlatformInfo.JavaExecutableName;
            return Directory.EnumerateFiles(installRoot, exeName, SearchOption.AllDirectories)
                .Where(path => path.EndsWith(Path.Combine("bin", exeName), StringComparison.Ordinal))
                .Select(ProbeJava)
                .FirstOrDefault(info => info != null);
        }
        catch
        {
            return null;
        }
    }

    public static DownloadItem CreateDownloadItem(JavaDownloadOption option)
    {
        Directory.CreateDirectory(JavaInstallRoot);
        var archivePath = Path.Combine(JavaInstallRoot, option.FileName);
        return new DownloadItem(option.DownloadUrl, archivePath, Size: option.Size, Sha256: option.Sha256);
    }

    public static async Task<JavaInfo> InstallDownloadedAsync(JavaDownloadOption option)
    {
        await InstallLock.WaitAsync();
        try
        {
            var archivePath = Path.Combine(JavaInstallRoot, option.FileName);
            if (!File.Exists(archivePath))
                throw new FileNotFoundException($"Java {option.MajorVersion} 下载文件不存在", archivePath);
            if (option.Size > 0 && new FileInfo(archivePath).Length != option.Size)
                throw new IOException($"Java {option.MajorVersion} 下载文件大小校验失败");

            var checksum = await ComputeSha256Async(archivePath);
            if (!checksum.Equals(option.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new IOException($"Java {option.MajorVersion} SHA-256 校验失败");

            var installRoot = GetInstallRoot(option.MajorVersion);
            var stagingRoot = installRoot + ".staging";
            if (Directory.Exists(stagingRoot)) Directory.Delete(stagingRoot, true);
            Directory.CreateDirectory(stagingRoot);
            try
            {
                // Adoptium 在 Windows 发 zip，在 Linux/macOS 发 tar.gz——必须按后缀分派。
                await ExtractArchiveAsync(archivePath, stagingRoot);
                var exeName = PlatformInfo.JavaExecutableName;
                var javaPath = Directory.EnumerateFiles(stagingRoot, exeName, SearchOption.AllDirectories)
                    .FirstOrDefault(path => path.EndsWith(Path.Combine("bin", exeName), StringComparison.Ordinal));
                if (javaPath == null)
                    throw new IOException($"Java {option.MajorVersion} 解压完成，但未找到 bin/{exeName}");

                // tar.gz 会保留权限，但 Windows 上造的包 / 某些解压器会丢 +x，兜底补一次
                SystemIntegration.EnsureExecutable(javaPath);

                if (Directory.Exists(installRoot)) Directory.Delete(installRoot, true);
                Directory.Move(stagingRoot, installRoot);
            }
            catch
            {
                if (Directory.Exists(stagingRoot)) Directory.Delete(stagingRoot, true);
                throw;
            }

            File.Delete(archivePath);
            var installedJava = FindInstalled(option.MajorVersion);
            return installedJava ?? throw new IOException($"Java {option.MajorVersion} 安装完成，但无法验证 Java 可执行文件");
        }
        catch (Exception ex) when (ex is not IOException || ex.InnerException != null)
        {
            throw new IOException($"安装 Java {option.MajorVersion} 失败: {ex.Message}", ex);
        }
        finally
        {
            InstallLock.Release();
        }
    }

    private static async Task<List<int>> GetAvailableReleaseNumbersAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var response = await AdoptiumClient.GetAsync(
                "https://api.adoptium.net/v3/info/available_releases", cancellationToken);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            if (json.RootElement.TryGetProperty("available_releases", out var releases)
                && releases.ValueKind == JsonValueKind.Array)
            {
                var available = releases.EnumerateArray()
                    .Where(value => value.TryGetInt32(out var release) && release >= 8)
                    .Select(value => value.GetInt32())
                    .Distinct()
                    .ToList();
                if (available.Count > 0) return available;
            }
        }
        catch
        {
            // The fixed range below keeps the catalog useful if the metadata endpoint is unavailable.
        }

        return Enumerable.Range(8, 19).ToList();
    }

    private static async Task<JavaDownloadOption?> GetLatestDownloadAsync(
        int majorVersion, CancellationToken cancellationToken)
    {
        try
        {
            // os=windows 写死会导致 Linux 上下回来一个 zip，解压后是 PE 文件，根本跑不起来
            var arch = PlatformInfo.MinecraftArch switch
            {
                "x86_64" => "x64",
                "arm64" => "aarch64",
                "x86" => "x86",
                _ => "x64"
            };
            var osName = PlatformInfo.IsWindows ? "windows" : PlatformInfo.IsMacOS ? "mac" : "linux";
            var url = $"https://api.adoptium.net/v3/assets/latest/{majorVersion}/hotspot"
                      + $"?architecture={arch}&image_type=jdk&jvm_impl=hotspot&os={osName}"
                      + "&vendor=eclipse&heap_size=normal&project=jdk&release_type=ga";
            using var response = await AdoptiumClient.GetAsync(url, cancellationToken);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            if (json.RootElement.ValueKind != JsonValueKind.Array) return null;

            foreach (var release in json.RootElement.EnumerateArray())
            {
                if (!release.TryGetProperty("binary", out var binary)
                    || !binary.TryGetProperty("package", out var package)
                    || !package.TryGetProperty("link", out var link)
                    || !package.TryGetProperty("name", out var name)
                    || !package.TryGetProperty("checksum", out var checksum)
                    || !package.TryGetProperty("size", out var size)
                    || !release.TryGetProperty("version", out var version)
                    || !version.TryGetProperty("semver", out var semver)) continue;

                var downloadUrl = link.GetString();
                var fileName = name.GetString();
                var sha256 = checksum.GetString();
                var releaseVersion = semver.GetString();
                if (string.IsNullOrWhiteSpace(downloadUrl)
                    || string.IsNullOrWhiteSpace(fileName)
                    || string.IsNullOrWhiteSpace(sha256)
                    || string.IsNullOrWhiteSpace(releaseVersion)
                    || !size.TryGetInt64(out var packageSize)
                    || packageSize <= 0) return null;

                return new JavaDownloadOption(
                    majorVersion, releaseVersion, downloadUrl, sha256, packageSize, fileName);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
        }
        return null;
    }

    private static string GetInstallRoot(int majorVersion) =>
        Path.Combine(JavaInstallRoot, $"temurin-{majorVersion}");

    private static async Task<string> ComputeSha256Async(string path)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            128 * 1024, useAsync: true);
        var hash = await SHA256.HashDataAsync(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static List<JavaInfo> DetectInDirectory(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) return [];
        try
        {
            var root = Path.GetFullPath(directory.Trim().Trim('"'));
            if (!Directory.Exists(root)) return [];
            var candidates = SearchJavaFolders([root], []);
            var result = new ConcurrentBag<JavaInfo>();
            Parallel.ForEach(candidates, new ParallelOptions { MaxDegreeOfParallelism = 4 }, folder =>
            {
                var info = ProbeJava(Path.Combine(folder, PlatformInfo.JavaExecutableName));
                if (info != null) result.Add(info);
            });
            return result
                .GroupBy(info => info.Path, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .OrderBy(info => Math.Abs(info.MajorVersion - 21))
                .ThenByDescending(info => info.MajorVersion)
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    public static async Task<List<JavaInfo>> ScanAllDrivesAsync(
        IProgress<JavaScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        // Linux 上 DriveInfo 只会返回一个 "/"，照原逻辑会去遍历整个根文件系统。
        // 这里直接返回「标准位置 + 已配置目录」，速度快几个数量级。
        if (!PlatformInfo.IsWindows)
        {
            progress?.Report(new JavaScanProgress(0.5, "正在检查系统 Java 目录", 0));
            var found = DetectAll();
            progress?.Report(new JavaScanProgress(1, "扫描完成", found.Count));
            return found;
        }

        var drives = new List<DriveInfo>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.IsReady) drives.Add(drive);
            }
            catch { }
        }
        drives = drives.OrderBy(drive => drive.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (drives.Count == 0) return [];

        var candidates = new ConcurrentBag<string>();
        for (var index = 0; index < drives.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var drive = drives[index];
            var scannedDirectories = 0;
            IProgress<double> driveProgress = new Progress<double>(fraction =>
            {
                var overall = 0.96 * (index + Math.Clamp(fraction, 0, 1)) / drives.Count;
                progress?.Report(new JavaScanProgress(overall,
                    $"正在扫描 {drive.Name} ({index + 1}/{drives.Count})", candidates.Count));
            });

            await Task.Run(() =>
            {
                var pending = new Stack<string>();
                pending.Push(drive.RootDirectory.FullName);
                var reportWatch = Stopwatch.StartNew();
                while (pending.Count > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var directory = pending.Pop();
                    scannedDirectories++;
                    try
                    {
                        foreach (var file in Directory.EnumerateFiles(directory, PlatformInfo.JavaExecutableName, SearchOption.TopDirectoryOnly))
                        {
                            if (!HasReparsePoint(file)) candidates.Add(Path.GetFullPath(file));
                        }

                        foreach (var child in Directory.EnumerateDirectories(directory, "*", SearchOption.TopDirectoryOnly))
                        {
                            if (!HasReparsePoint(child)) pending.Push(child);
                        }
                    }
                    catch (UnauthorizedAccessException) { }
                    catch (DirectoryNotFoundException) { }
                    catch (IOException) { }

                    // The total directory count is unknown during a full scan; animate toward each drive's endpoint.
                    if (reportWatch.ElapsedMilliseconds >= 100)
                    {
                        driveProgress.Report(0.02 + 0.94 * (1 - Math.Exp(-scannedDirectories / 1600d)));
                        reportWatch.Restart();
                    }
                }
                driveProgress.Report(1);
            }, cancellationToken);
        }

        var paths = candidates.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var result = new ConcurrentBag<JavaInfo>();
        var completed = 0;
        await Task.Run(() => Parallel.ForEach(paths, new ParallelOptions
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = 4
        }, path =>
        {
            var info = ProbeJava(path);
            if (info != null) result.Add(info);
            var done = Interlocked.Increment(ref completed);
            var fraction = paths.Count == 0 ? 1 : (double)done / paths.Count;
            progress?.Report(new JavaScanProgress(
                0.96 + fraction * 0.04, "正在验证扫描到的 Java", result.Count));
        }), cancellationToken);

        return result
            .GroupBy(info => info.Path, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(info => Math.Abs(info.MajorVersion - 21))
            .ThenByDescending(info => info.MajorVersion)
            .ThenBy(info => info.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>判断 JDK 是否 64 位，跨平台口径统一。</summary>
    private static bool Is64BitJava(string lowerOutput, string rawOutput)
    {
        if (lowerOutput.Contains("64-bit") || lowerOutput.Contains("64 bit")) return true;
        if (lowerOutput.Contains("sun.arch.data.model = 64")) return true;
        // os.arch = amd64 / x86_64 / aarch64 都是 64 位
        return lowerOutput.Contains("os.arch = amd64")
               || lowerOutput.Contains("os.arch = x86_64")
               || lowerOutput.Contains("os.arch = aarch64");
    }

    /// <summary>按扩展名解压：.zip 走 ZipFile，.tar.gz/.tgz 走 TarReader。</summary>
    private static async Task ExtractArchiveAsync(string archivePath, string destination)
    {
        var name = archivePath.ToLowerInvariant();
        if (name.EndsWith(".zip"))
        {
            await Task.Run(() => ZipFile.ExtractToDirectory(archivePath, destination));
            return;
        }

        if (name.EndsWith(".tar.gz") || name.EndsWith(".tgz"))
        {
            await Task.Run(() =>
            {
                using var file = File.OpenRead(archivePath);
                using var gzip = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionMode.Decompress);
                System.Formats.Tar.TarFile.ExtractToDirectory(gzip, destination, overwriteFiles: true);
            });
            return;
        }

        throw new IOException($"不认识的 Java 压缩包格式: {Path.GetFileName(archivePath)}");
    }

    private static string? ParseJavaVersion(string output)
    {
        var match = Regex.Match(output, @"(?im)\bversion\s+""(?<version>[^""]+)""");
        if (!match.Success)
            match = Regex.Match(output, @"(?im)^\s*(?:openjdk|java)\s+(?<version>\d+(?:\.\d+)*(?:[_+][^\s-]+)?)(?:\s|$)");
        if (!match.Success) return null;

        var raw = match.Groups["version"].Value.Trim();
        var beforeBuildLabel = raw.IndexOf('-', StringComparison.Ordinal);
        if (beforeBuildLabel >= 0) raw = raw[..beforeBuildLabel];
        raw = raw.Replace('_', '.').Replace('+', '.');

        if (raw.StartsWith("1.", StringComparison.Ordinal)) raw = raw[2..];
        if (!Regex.IsMatch(raw, @"^\d+(?:\.\d+)*$")) return null;

        while (raw.Split('.').Length < 4) raw += ".0";
        var normalized = raw.Split('.').Take(4).ToArray();
        if (normalized.Any(segment => !int.TryParse(segment, out _))) return null;

        var major = int.Parse(normalized[0]);
        if (major is <= 4 or >= 100) return null;
        return string.Join('.', normalized);
    }

    private static int ParseMajorVersion(string version)
    {
        return int.TryParse(version.Split('.')[0], out var major) ? major : 0;
    }

    private static List<string> SearchJavaFolders(IEnumerable<string> folders, IReadOnlyList<string> trustedFolders)
    {
        var found = new ConcurrentBag<string>();
        Parallel.ForEach(
            folders.Distinct(StringComparer.OrdinalIgnoreCase),
            new ParallelOptions { MaxDegreeOfParallelism = 4 },
            folder =>
            {
                try
                {
                    if (!Directory.Exists(folder)) return;
                    foreach (var file in Directory.EnumerateFiles(folder, PlatformInfo.JavaExecutableName, SearchOption.AllDirectories))
                    {
                        var fullPath = Path.GetFullPath(file);
                        var javaFolder = Path.GetDirectoryName(fullPath);
                        if (!string.IsNullOrEmpty(javaFolder)) found.Add(javaFolder);
                    }
                }
                catch
                {
                    // A protected or disconnected candidate folder should not stop other scans.
                }
            });

        var candidates = found
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(folder => new
            {
                Folder = folder,
                HasReparsePoint = !trustedFolders.Any(root => IsPathWithin(folder, root)) && HasReparsePoint(folder),
                IsSpecialPath = IsSpecialPath(folder)
            })
            .ToList();

        if (candidates.Count == 0) return [];
        if (candidates.Any(candidate => !candidate.HasReparsePoint))
            candidates.RemoveAll(candidate => candidate.HasReparsePoint);
        if (candidates.Any(candidate => !candidate.IsSpecialPath))
            candidates.RemoveAll(candidate => candidate.IsSpecialPath);
        return candidates.Select(candidate => candidate.Folder).ToList();
    }

    private static List<string> GetCandidateFolders()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var minecraftDir = GetMinecraftDirectory();
        var roamingMinecraftDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");

        var folders = new List<string>
        {
            Path.Combine(minecraftDir, "runtime"),
            Path.Combine(roamingMinecraftDir, "runtime"),
            Path.Combine(AppContext.BaseDirectory, "Launcher", "java"),
            JavaInstallRoot,
            Path.Combine(userProfile, ".hmcl", "java"),
            Path.Combine(userProfile, "ATLauncher", "runtimes", "minecraft"),
            Path.Combine(userProfile, "ModrinthApp", "meta", "java_versions"),
            Path.Combine(userProfile, "PrismLauncher", "java"),
            Path.Combine(userProfile, "curseforge", "minecraft", "Install", "runtime"),
            Path.Combine(userProfile, ".jdks"),
            Path.Combine(userProfile, ".sdkman", "candidates", "java"),
            Path.Combine(localAppData, ".ftba", "bin", "runtime"),
            Path.Combine(localAppData, "Packages", "Microsoft.4297127D64EC6_8wekyb3d8bbwe", "LocalCache", "Local", "runtime"),
            Path.Combine(programFilesX86, "Minecraft Launcher", "runtime"),
            Path.Combine(programFilesX86, "Minecraft", "runtime"),
            Path.Combine(documents, "Curse", "Minecraft", "Install", "runtime"),
            Path.Combine(programFiles, "Java"),
            Path.Combine(programFiles, "Eclipse Adoptium"),
            Path.Combine(programFiles, "Amazon Corretto"),
            Path.Combine(programFiles, "Zulu")
        };

        var microsoftRoot = Path.Combine(programFiles, "Microsoft");
        try
        {
            if (Directory.Exists(microsoftRoot))
            {
                folders.AddRange(Directory.EnumerateDirectories(microsoftRoot, "jdk-*", SearchOption.TopDirectoryOnly));
            }
        }
        catch { }

        // 注意分隔符：原实现固定用 ';' 拼两个变量，在 Unix 上 Path.PathSeparator 是 ':'
        foreach (var home in new[]
                 {
                     Environment.GetEnvironmentVariable("JDK_HOME"),
                     Environment.GetEnvironmentVariable("JAVA_HOME")
                 })
        {
            if (!string.IsNullOrWhiteSpace(home))
                folders.Add(home.Trim().Trim('"'));
        }

        if (!PlatformInfo.IsWindows)
        {
            folders.AddRange(new[]
            {
                "/usr/lib/jvm", "/usr/lib64/jvm", "/usr/java", "/opt/java", "/opt/jdk",
                Path.Combine(PlatformInfo.HomeDir, ".sdkman", "candidates", "java"),
                Path.Combine(PlatformInfo.HomeDir, ".asdf", "installs", "java"),
                Path.Combine(PlatformInfo.HomeDir, ".jdks")
            });
        }
        if (PlatformInfo.IsWindows) folders.AddRange(GetRegistryJavaHomes());

        return folders
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path =>
            {
                try { return Path.GetFullPath(path); }
                catch { return null; }
            })
            .Where(path => path != null)
            .Cast<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<string> GetPathJavaFolders()
    {
        var result = new List<string>();
        foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? "")
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var folder = entry.Trim().Trim('"');
                var javaPath = Path.Combine(folder, PlatformInfo.JavaExecutableName);
                if (File.Exists(javaPath)) result.Add(Path.GetFullPath(folder));
            }
            catch { }
        }
        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static List<string> GetRegistryJavaHomes()
    {
        var result = new List<string>();
        if (!OperatingSystem.IsWindows()) return result;

        var keyPaths = new[]
        {
            @"SOFTWARE\JavaSoft\Java Runtime Environment",
            @"SOFTWARE\JavaSoft\Java Development Kit",
            @"SOFTWARE\JavaSoft\JRE",
            @"SOFTWARE\JavaSoft\JDK",
            @"SOFTWARE\Eclipse Adoptium\JDK",
            @"SOFTWARE\Eclipse Adoptium\JRE",
            @"SOFTWARE\Microsoft\JDK",
            @"SOFTWARE\Amazon Corretto",
            @"SOFTWARE\Azul Zulu",
            @"SOFTWARE\BellSoft\Liberica"
        };

        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32, RegistryView.Default })
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                    foreach (var keyPath in keyPaths)
                    {
                        using var key = baseKey.OpenSubKey(keyPath);
                        if (key == null) continue;
                        AddRegistryHome(result, key);
                        foreach (var version in key.GetSubKeyNames())
                        {
                            using var versionKey = key.OpenSubKey(version);
                            if (versionKey != null) AddRegistryHome(result, versionKey);
                        }
                    }
                }
                catch { }
            }
        }
        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void AddRegistryHome(List<string> result, RegistryKey key)
    {
        foreach (var valueName in new[] { "JavaHome", "InstallationPath", "Path", "Home" })
        {
            var value = key.GetValue(valueName)?.ToString();
            if (string.IsNullOrWhiteSpace(value)) continue;
            value = value.Trim().Trim('"');
            if (File.Exists(value))
            {
                var directory = Path.GetDirectoryName(value);
                if (!string.IsNullOrWhiteSpace(directory)) result.Add(directory);
            }
            else
            {
                result.Add(value);
            }
        }
    }

    private static IReadOnlyList<string> GetTrustedFolders()
    {
        return
        [
            Path.Combine(GetMinecraftDirectory(), "runtime"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft", "runtime"),
            Path.Combine(AppContext.BaseDirectory, "Launcher", "java"),
            JavaInstallRoot
        ];
    }

    private static string GetMinecraftDirectory()
    {
        try
        {
            if (LauncherHost.Paths != null) return LauncherHost.Paths.MinecraftDir;
        }
        catch { }
        return Path.Combine(AppContext.BaseDirectory, ".minecraft");
    }

    private static bool HasReparsePoint(string folder)
    {
        try
        {
            FileSystemInfo item = Directory.Exists(folder)
                ? new DirectoryInfo(folder)
                : new FileInfo(folder);
            if (item.Attributes.HasFlag(FileAttributes.ReparsePoint)) return true;

            DirectoryInfo? current = item is FileInfo file ? file.Directory : (DirectoryInfo)item;
            while (current != null)
            {
                if (current.Attributes.HasFlag(FileAttributes.ReparsePoint)) return true;
                current = current.Parent;
            }
        }
        catch
        {
            return true;
        }
        return false;
    }

    private static bool IsSpecialPath(string folder)
    {
        var normalized = folder.ToLowerInvariant();
        return normalized.Contains("java8path_target_")
            || normalized.Contains("javapath_target_")
            || normalized.Contains("javatmp")
            || normalized.Contains("system32");
    }

    private static bool IsPathWithin(string path, string parent)
    {
        try
        {
            var fullPath = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var fullParent = Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return fullPath.StartsWith(fullParent, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}
