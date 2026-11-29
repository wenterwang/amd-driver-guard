namespace AmdDriverGuard.Detection;

/// <summary>事件日志读取抽象，便于测试时注入模拟事件。</summary>
public interface IEventLogReader
{
    /// <summary>读取指定时间窗内的 TDR 事件（System 日志 Event ID 4101）。</summary>
    IReadOnlyList<TdrEvent> ReadTdrEvents(DateTime since);
}
