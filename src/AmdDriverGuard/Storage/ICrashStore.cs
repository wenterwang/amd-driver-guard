namespace AmdDriverGuard.Storage;

/// <summary>崩溃历史存储抽象，便于测试。</summary>
public interface ICrashStore
{
    void Add(CrashRecord record);
    IReadOnlyList<CrashRecord> Query(DateTime? from = null, DateTime? to = null, string? driverVersion = null);
    IReadOnlyList<VersionStat> GetVersionStats();
    int PurgeOlderThan(DateTime cutoff);
    void Clear();
}
