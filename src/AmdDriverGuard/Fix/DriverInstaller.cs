using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace AmdDriverGuard.Fix;

/// <summary>驱动下载进度（已收字节 / 总字节）。</summary>
public sealed record DriverDownloadProgress(long BytesReceived, long? TotalBytes)
{
    public double Percent => TotalBytes.HasValue && TotalBytes.Value > 0
        ? Math.Min(100, BytesReceived * 100.0 / TotalBytes.Value)
        : 0;
}

/// <summary>
/// 一键安装/重装 AMD 显卡驱动。
/// 发布包不再附带驱动：安装器从 AMD 官方直链下载到本机缓存，校验 SHA256 后提权安装。
/// 缓存命中则直接用，避免每次联网；断点续传支持网络不稳定场景。
/// </summary>
public static class DriverInstaller
{
    /// <summary>AMD 官网 RX 580 驱动直链（Windows 10/11，26.12.1 WHQL，Polaris）。</summary>
    public const string OfficialDownloadUrl =
        "https://drivers.amd.com/drivers/whql-amd-software-adrenalin-edition-26.12.1-win11-dec-vega-polaris.exe";

    /// <summary>官方安装器 SHA256，用于校验下载完整性，防止下到坏包或半成品。</summary>
    public const string ExpectedSha256 =
        "B02DD0383407B7541CE860440CA36A7CEF011A43C11167562DA81BB551DF8364";

    private const string InstallerFileName = "whql-amd-software-adrenalin-edition-26.12.1-win11-dec-vega-polaris.exe";

    /// <summary>本机驱动缓存目录（用户目录下，不随程序分发，不占用仓库空间）。</summary>
    public static string DriverCacheDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AMD-Driver-Guard", "driver-cache");

    /// <summary>缓存中的安装器完整路径。</summary>
    public static string CachedInstallerPath => Path.Combine(DriverCacheDirectory, InstallerFileName);

    /// <summary>
    /// 兼容旧版：exe 同级 resources/drivers 目录。新版发布包不再包含该目录，
    /// 但老用户覆盖安装时可能还在，可用作离线兜底。
    /// </summary>
    public static string BundledDriversDirectory => Path.Combine(AppContext.BaseDirectory, "resources", "drivers");

    /// <summary>查找旧版随包驱动；找不到返回 null。新版主路径是官网下载缓存。</summary>
    public static string? FindBundledInstaller()
    {
        try
        {
            if (!Directory.Exists(BundledDriversDirectory)) return null;
            return Directory.EnumerateFiles(BundledDriversDirectory)
                .Where(f => Path.GetExtension(f).Equals(".exe", StringComparison.OrdinalIgnoreCase)
                         || Path.GetExtension(f).Equals(".msi", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => Path.GetExtension(f).Equals(".exe", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>打开本机驱动缓存目录，方便用户查看已下载的安装器。</summary>
    public static (bool ok, string message) OpenDriverCacheFolder()
    {
        try
        {
            Directory.CreateDirectory(DriverCacheDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", DriverCacheDirectory) { UseShellExecute = true });
            return (true, "已打开本机驱动缓存目录");
        }
        catch (Exception ex)
        {
            return (false, $"打开驱动缓存目录失败：{ex.Message}");
        }
    }

    /// <summary>兼容旧调用：打开缓存目录（旧版打开的是随包目录）。</summary>
    public static (bool ok, string message) OpenBundledDriversFolder() => OpenDriverCacheFolder();

    /// <summary>
    /// 取得可用安装器：缓存命中 → 旧随包驱动（同名才用）→ 官网下载。
    /// 下载带断点续传与 SHA256 校验，校验失败自动删除残留文件。
    /// </summary>
    public static async Task<string> EnsureCachedInstallerAsync(
        IProgress<DriverDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (File.Exists(CachedInstallerPath) && await VerifySha256Async(CachedInstallerPath, cancellationToken))
            return CachedInstallerPath;

        var bundled = FindBundledInstaller();
        if (bundled is not null &&
            Path.GetFileName(bundled).Equals(InstallerFileName, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                Directory.CreateDirectory(DriverCacheDirectory);
                File.Copy(bundled, CachedInstallerPath, true);
                if (await VerifySha256Async(CachedInstallerPath, cancellationToken))
                    return CachedInstallerPath;
            }
            catch { /* 旧文件不可用时继续走网络下载 */ }
        }

        return await DownloadOfficialAsync(progress, cancellationToken);
    }

    /// <summary>从 AMD 官方直链下载安装器到缓存目录，支持断点续传。</summary>
    public static async Task<string> DownloadOfficialAsync(
        IProgress<DriverDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(DriverCacheDirectory);
        var partPath = CachedInstallerPath + ".part";

        long resumeFrom = 0;
        try { if (File.Exists(partPath)) resumeFrom = new FileInfo(partPath).Length; }
        catch { resumeFrom = 0; }

        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(60) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("AMD-Driver-Guard/0.9.4");

        using var request = new HttpRequestMessage(HttpMethod.Get, OfficialDownloadUrl);
        if (resumeFrom > 0)
            request.Headers.Range = new RangeHeaderValue(resumeFrom, null);

        using var response = await client.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        var canAppend = resumeFrom > 0 && response.StatusCode == HttpStatusCode.PartialContent;
        if (!canAppend) resumeFrom = 0;
        if (!response.IsSuccessStatusCode) response.EnsureSuccessStatusCode();

        var remaining = response.Content.Headers.ContentLength;
        long? total = remaining.HasValue ? resumeFrom + remaining.Value : null;

        await using (var netStream = await response.Content.ReadAsStreamAsync(cancellationToken))
        await using (var fileStream = new FileStream(
            partPath, canAppend ? FileMode.Append : FileMode.Create,
            FileAccess.Write, FileShare.None, 81920, true))
        {
            var buffer = new byte[81920];
            var received = resumeFrom;
            while (true)
            {
                var read = await netStream.ReadAsync(buffer, cancellationToken);
                if (read == 0) break;
                await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                received += read;
                progress?.Report(new DriverDownloadProgress(received, total));
            }
            await fileStream.FlushAsync(cancellationToken);
        }

        if (!await VerifySha256Async(partPath, cancellationToken))
        {
            TryDelete(partPath);
            throw new InvalidDataException("驱动下载校验失败，已删除不完整文件。请重新下载或检查网络。");
        }

        File.Move(partPath, CachedInstallerPath, true);
        progress?.Report(new DriverDownloadProgress(new FileInfo(CachedInstallerPath).Length, total));
        return CachedInstallerPath;
    }

    /// <summary>流式校验安装器 SHA256，避免把 700MB 文件一次读进内存。</summary>
    public static async Task<bool> VerifySha256Async(string path, CancellationToken cancellationToken = default)
    {
        try
        {
            if (!File.Exists(path)) return false;
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.Read, 81920, true);
            var hash = await SHA256.HashDataAsync(stream, cancellationToken);
            return Convert.ToHexString(hash).Equals(ExpectedSha256, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 提权启动本地驱动安装器。AMD 官方安装器自带 UAC manifest，
    /// 这里用 runas 确保拿到管理员权限；不加静默参数，安装向导必须让用户看到进度。
    /// </summary>
    public static (bool started, string message) InstallFromLocal(string installerPath)
    {
        if (string.IsNullOrWhiteSpace(installerPath) || !File.Exists(installerPath))
            return (false, "驱动安装器文件不存在");

        var ext = Path.GetExtension(installerPath).ToLowerInvariant();
        if (ext is not (".exe" or ".msi"))
            return (false, "请选择一个 .exe 或 .msi 驱动安装器");

        try
        {
            Process.Start(new ProcessStartInfo(installerPath)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Path.GetDirectoryName(installerPath) ?? string.Empty
            });
            return (true, "已启动驱动安装器，请在向导中完成安装；完成后重启电脑并重新自检。");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return (false, "已取消 UAC 授权，未安装驱动。");
        }
        catch (Exception ex)
        {
            return (false, $"启动安装器失败：{ex.Message}");
        }
    }

    /// <summary>在系统默认浏览器打开 AMD 官网驱动下载页（网络下载失败时的兜底出口）。</summary>
    public static (bool ok, string message) OpenOfficialDownload()
    {
        try
        {
            Process.Start(new ProcessStartInfo(OfficialDownloadUrl) { UseShellExecute = true });
            return (true, "已打开 AMD 官网驱动下载页");
        }
        catch (Exception ex)
        {
            return (false, $"打开官网失败：{ex.Message}");
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* 忽略 */ }
    }
}
