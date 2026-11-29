using System.Diagnostics.Eventing.Reader;
using AmdDriverGuard.Detection;
using AmdDriverGuard.Storage;

namespace AmdDriverGuard.Monitoring;

/// <summary>
/// 常驻监控（任务 4.1/4.5）：用 EventLogWatcher 事件驱动订阅 TDR，
/// 空闲时无轮询，CPU 占用接近零。捕获后写入崩溃历史并触发通知回调。
/// </summary>
public sealed class TdrMonitor : IDisposable
{
    private readonly ICrashStore _store;
    private readonly string _driverVersion;
    private EventLogWatcher? _watcher;
    private bool _running;

    /// <summary>捕获到新 TDR 时触发，参数为事件记录。</summary>
    public event Action<CrashRecord>? TdrCaptured;

    public TdrMonitor(ICrashStore store, string driverVersion)
    {
        _store = store;
        _driverVersion = driverVersion;
    }

    public bool IsRunning => _running;

    /// <summary>启动常驻订阅。</summary>
    public void Start()
    {
        if (_running) return;
        try
        {
            var query = new EventLogQuery("System", PathType.LogName, "*[System[EventID=4101]]");
            _watcher = new EventLogWatcher(query);
            _watcher.EventRecordWritten += OnEvent;
            _watcher.Enabled = true;
            _running = true;
        }
        catch (Exception)
        {
            _running = false;
        }
    }

    public void Stop()
    {
        if (_watcher is not null)
        {
            _watcher.Enabled = false;
            _watcher.EventRecordWritten -= OnEvent;
            _watcher.Dispose();
            _watcher = null;
        }
        _running = false;
    }

    private void OnEvent(object? sender, EventRecordWrittenEventArgs e)
    {
        if (e.EventRecord is not { } record) return;
        using (record)
        {
            var crash = new CrashRecord
            {
                EventTime = record.TimeCreated ?? DateTime.Now,
                EventId = record.Id,
                DriverName = record.ProviderName ?? "amdwddmg",
                DriverVersion = _driverVersion,
                Message = record.FormatDescription() ?? string.Empty
            };
            _store.Add(crash);
            TdrCaptured?.Invoke(crash);
        }
    }

    public void Dispose() => Stop();
}
