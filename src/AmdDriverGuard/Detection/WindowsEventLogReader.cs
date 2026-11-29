using System.Diagnostics.Eventing.Reader;

namespace AmdDriverGuard.Detection;

/// <summary>
/// 读取 Windows System 日志中的 TDR 事件。
/// 权威数据源：Event ID 4101（显示驱动停止响应并恢复）。
/// </summary>
public sealed class WindowsEventLogReader : IEventLogReader
{
    public IReadOnlyList<TdrEvent> ReadTdrEvents(DateTime since)
    {
        var result = new List<TdrEvent>();
        try
        {
            // 用 XPath 查询精确过滤 4101，避免全表扫描
            var xpath = $"*[System[EventID=4101] and TimeCreated[@SystemTime>='{since.ToUniversalTime():yyyy-MM-ddTHH:mm:ss.000Z}']]";
            var query = new EventLogQuery("System", PathType.LogName, xpath);
            using var reader = new EventLogReader(query);

            EventRecord? record;
            while ((record = reader.ReadEvent()) is not null)
            {
                using (record)
                {
                    result.Add(new TdrEvent
                    {
                        TimeCreated = record.TimeCreated ?? DateTime.MinValue,
                        EventId = record.Id,
                        Provider = record.ProviderName ?? string.Empty,
                        Message = record.FormatDescription() ?? string.Empty
                    });
                }
            }
        }
        catch (Exception)
        {
            // 日志不可读（权限不足等）时返回空列表，由上层标记"需确认"
            return Array.Empty<TdrEvent>();
        }
        return result.OrderByDescending(e => e.TimeCreated).ToList();
    }
}
