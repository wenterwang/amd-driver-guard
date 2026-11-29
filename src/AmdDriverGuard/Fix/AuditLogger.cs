namespace AmdDriverGuard.Fix;

/// <summary>操作审计日志（任务 6.6）：记录每次修复操作的类型、时间与结果。</summary>
public sealed class AuditLogger
{
    private readonly string _filePath;

    public AuditLogger(string baseDir)
    {
        _filePath = Path.Combine(baseDir, "audit.log");
    }

    public void Log(string operation, string result, bool success)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} | {(success ? "OK" : "FAIL")} | {operation} | {result}";
        File.AppendAllText(_filePath, line + Environment.NewLine);
    }
}
