using System.Management;

namespace AmdDriverGuard.Detection;

/// <summary>
/// 基于 WMI Win32_VideoController 的显卡信息采集。
/// 字段与现有 PowerShell 脚本 AMD-GPU-SelfCheck.ps1 保持一致。
/// </summary>
public sealed class WmiGpuInfoProvider : IGpuInfoProvider
{
    public IReadOnlyList<GpuInfo> GetAllGpus()
    {
        var result = new List<GpuInfo>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, DriverVersion, DriverDate, Status, CurrentRefreshRate, " +
                "CurrentHorizontalResolution, CurrentVerticalResolution, DeviceID " +
                "FROM Win32_VideoController");

            foreach (var obj in searcher.Get())
            {
                using (obj)
                {
                    result.Add(new GpuInfo
                    {
                        Name = GetString(obj, "Name"),
                        DriverVersion = GetString(obj, "DriverVersion"),
                        DriverDate = GetDate(obj, "DriverDate"),
                        Status = GetString(obj, "Status"),
                        RefreshRate = GetInt(obj, "CurrentRefreshRate"),
                        HorizontalResolution = GetInt(obj, "CurrentHorizontalResolution"),
                        VerticalResolution = GetInt(obj, "CurrentVerticalResolution"),
                        DeviceId = GetString(obj, "DeviceID")
                    });
                }
            }
        }
        catch (Exception)
        {
            // WMI 不可用时返回空列表，由上层判定为"未检测到显卡"
            return Array.Empty<GpuInfo>();
        }
        return result;
    }

    private static string GetString(ManagementBaseObject obj, string name)
        => obj[name]?.ToString()?.Trim() ?? string.Empty;

    private static int GetInt(ManagementBaseObject obj, string name)
        => obj[name] is null ? 0 : Convert.ToInt32(obj[name]);

    private static DateTime? GetDate(ManagementBaseObject obj, string name)
    {
        var raw = obj[name]?.ToString();
        return DateTime.TryParse(raw, out var dt) ? dt : null;
    }
}
