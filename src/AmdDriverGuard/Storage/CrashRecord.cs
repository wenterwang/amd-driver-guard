namespace AmdDriverGuard.Storage;

/// <summary>一条持久化到 SQLite 的崩溃记录。</summary>
public sealed record CrashRecord
{
    public long Id { get; init; }
    public DateTime EventTime { get; init; }
    public int EventId { get; init; }
    public string DriverName { get; init; } = string.Empty;
    public string DriverVersion { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
}

/// <summary>按驱动版本聚合的崩溃统计。</summary>
public sealed record VersionStat
{
    public string DriverVersion { get; init; } = string.Empty;
    public int CrashCount { get; init; }
    public DateTime FirstSeen { get; init; }
    public DateTime LastSeen { get; init; }
}
