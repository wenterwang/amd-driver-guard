namespace AmdDriverGuard.Detection;

/// <summary>检测项状态。</summary>
public enum CheckStatus
{
    Pass,
    Fail,
    Warning,
    /// <summary>信息性提示：仅供参考，不影响健康结论与托盘颜色（老卡/WU 提示）。</summary>
    Info
}

/// <summary>单项检测结果，含原始数据、判定与来源（供详细报告使用）。</summary>
public sealed record CheckItem
{
    public string Key { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public CheckStatus Status { get; init; }
    public string Detail { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
    /// <summary>鼠标悬停在检测项上时显示的名词解释（面板用）。</summary>
    public string Tip { get; init; } = string.Empty;
}

/// <summary>一次完整检测的结果。</summary>
public sealed record HealthReport
{
    public DateTime CheckedAt { get; init; } = DateTime.Now;
    public string ComputerModel { get; init; } = string.Empty;
    public GpuInfo? Gpu { get; init; }
    public IReadOnlyList<CheckItem> Items { get; init; } = Array.Empty<CheckItem>();
    public int HealthScore { get; init; }
    public string Verdict { get; init; } = string.Empty;

    public bool IsNormal => Verdict == "正常";
}
