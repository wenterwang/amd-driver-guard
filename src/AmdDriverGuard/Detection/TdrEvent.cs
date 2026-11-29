namespace AmdDriverGuard.Detection;

/// <summary>一条 TDR（显示驱动停止响应）事件记录。</summary>
public sealed record TdrEvent
{
    public DateTime TimeCreated { get; init; }
    public int EventId { get; init; }
    public string Provider { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
}
