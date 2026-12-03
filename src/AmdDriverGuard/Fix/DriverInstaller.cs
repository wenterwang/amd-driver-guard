using System.Diagnostics;

namespace AmdDriverGuard.Fix;

/// <summary>
/// 一键安装/重装 AMD 显卡驱动（任务：无声掉驱动修复）。
/// 当前阶段：用户选择本地驱动 exe，提权安装并验证。
/// 后续扩展：从 AMD 官网拉取对应型号驱动（见 OfficialDownloadUrl 与 DownloadOfficialAsync 预留）。
/// </summary>
public static class DriverInstaller
{
    /// <summary>AMD 官网 RX 580 驱动直链（Windows 10/11，26.12.1 WHQL）。</summary>
    public const string OfficialDownloadUrl =
        "https://drivers.amd.com/drivers/whql-amd-software-adrenalin-edition-26.12.1-win11-dec-vega-polaris.exe";

    /// <summary>随软件分发的本地驱动目录：exe 同级的 resources/drivers。</summary>
    public static string BundledDriversDirectory => Path.Combine(AppContext.BaseDirectory, "resources", "drivers");

    /// <summary>
    /// 查找随软件附带的驱动安装器。优先选 .exe，其次 .msi；同类里取最新文件。
    /// 找不到时返回 null，由调用方回退到手动选择或官网下载。
    /// </summary>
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

    /// <summary>打开本地驱动目录，方便用户自行放入/替换驱动安装器。</summary>
    public static (bool ok, string message) OpenBundledDriversFolder()
    {
        try
        {
            Directory.CreateDirectory(BundledDriversDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", BundledDriversDirectory) { UseShellExecute = true });
            return (true, "已打开本地驱动目录");
        }
        catch (Exception ex)
        {
            return (false, $"打开本地驱动目录失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 提权启动本地驱动安装器。
    /// 注意：AMD 官方安装器自带 UAC manifest，这里用 runas 确保拿到管理员权限；
    /// 不加静默参数——安装向导必须让用户看到进度，静默失败时无从排查。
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

    /// <summary>在系统默认浏览器打开 AMD 官网驱动下载页（预留的官网拉取入口）。</summary>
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
}
