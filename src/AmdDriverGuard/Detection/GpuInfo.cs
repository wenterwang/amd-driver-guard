namespace AmdDriverGuard.Detection;

/// <summary>显卡基础信息（从 WMI/CIM 采集）。</summary>
public sealed record GpuInfo
{
    public string Name { get; init; } = string.Empty;
    public string DriverVersion { get; init; } = string.Empty;
    public DateTime? DriverDate { get; init; }
    public string Status { get; init; } = string.Empty;
    public int RefreshRate { get; init; }
    public int HorizontalResolution { get; init; }
    public int VerticalResolution { get; init; }
    public string DeviceId { get; init; } = string.Empty;

    public bool IsAmd =>
        Name.Contains("AMD", StringComparison.OrdinalIgnoreCase) ||
        Name.Contains("Radeon", StringComparison.OrdinalIgnoreCase);
}
