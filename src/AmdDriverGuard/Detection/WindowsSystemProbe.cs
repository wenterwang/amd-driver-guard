using System.Management;
using Microsoft.Win32;

namespace AmdDriverGuard.Detection;

/// <summary>
/// 真实系统探测：设备状态（WMI）、蓝屏转储（文件系统）、WU 驱动锁（注册表）。
/// </summary>
public sealed class WindowsSystemProbe : ISystemProbe
{
    public (bool ok, string detail) CheckDeviceStatus()
    {
        var devices = new List<string>();
        var bad = new List<string>();
        try
        {
            // Win32_VideoController.Status 只有 OK/Error 粗粒度，无法区分
            // "掉驱动但没触发 TDR"的 CM_PROB_FAILED_ADD 等无声故障。
            // 用 Win32_PnPEntity.ConfigManagerErrorCode 取真实设备管理器错误码。
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE PNPClass = 'Display'");
            foreach (var obj in searcher.Get())
            {
                using (obj)
                {
                    var name = obj["Name"]?.ToString() ?? "未知设备";
                    var code = obj["ConfigManagerErrorCode"];
                    var errorCode = code is null ? -1 : Convert.ToInt32(code);
                    if (errorCode == 0)
                    {
                        devices.Add(name);
                    }
                    else
                    {
                        // 设备管理器错误码：0=正常；10=无法启动；28=未装驱动；
                        // 31=驱动加载失败（本机 SetupAPI 记录为 CM_PROB_FAILED_ADD / 0xc0000001）。
                        // 这里只写用户能看懂的结论，避免把内部枚举名和显示码混用造成误导。
                        var meaning = errorCode switch
                        {
                            10 => "错误码 10（设备无法启动）",
                            15 => "错误码 15（设备资源不足）",
                            28 => "错误码 28（未安装驱动）",
                            31 => "错误码 31（驱动加载失败 / CM_PROB_FAILED_ADD）",
                            _ => $"错误码 {errorCode}"
                        };
                        bad.Add($"{name} · {meaning}");
                    }
                }
            }
        }
        catch (Exception)
        {
            return (false, "设备状态读取失败");
        }

        var detail = bad.Count == 0
            ? (devices.Count > 0 ? string.Join(", ", devices) + " · 无异常" : "无显示设备")
            : string.Join("; ", bad);
        return (bad.Count == 0, detail);
    }

    public (bool exists, string detail) CheckMinidumps(DateTime since)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Minidump");
            if (!Directory.Exists(dir))
                return (false, string.Empty);

            var dumps = new DirectoryInfo(dir)
                .GetFiles("*.dmp")
                .Where(f => f.LastWriteTime > since)
                .OrderByDescending(f => f.LastWriteTime)
                .ToList();

            if (dumps.Count == 0)
                return (false, string.Empty);

            return (true, $"{dumps.Count} 个转储，最后 {dumps[0].LastWriteTime:yyyy-MM-dd HH:mm}");
        }
        catch (Exception)
        {
            return (false, string.Empty);
        }
    }

    public bool IsWuDriverUpdateBlocked()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Policies\Microsoft\Windows\DeviceDriverUpdate");
            return key?.GetValue("ExcludeWUDriversInQualityUpdate") is int v && v == 1;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
