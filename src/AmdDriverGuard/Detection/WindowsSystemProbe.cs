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
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, Status FROM Win32_VideoController");
            foreach (var obj in searcher.Get())
            {
                using (obj)
                {
                    var name = obj["Name"]?.ToString() ?? "未知设备";
                    var status = obj["Status"]?.ToString() ?? "Unknown";
                    devices.Add($"{name} [{status}]");
                    // Status 非 OK 即视为黄色感叹号/异常
                    if (!string.Equals(status, "OK", StringComparison.OrdinalIgnoreCase))
                        bad.Add(name);
                }
            }
        }
        catch (Exception)
        {
            return (false, "设备状态读取失败");
        }

        var detail = bad.Count == 0
            ? string.Join(", ", devices)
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
