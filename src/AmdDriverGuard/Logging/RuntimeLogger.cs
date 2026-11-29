using System.Text;
using System.Text.RegularExpressions;

namespace AmdDriverGuard.Logging;

/// <summary>
/// 运行诊断日志（任务：反馈定位）。按天滚动，只记关键事件与错误，不记每条 WMI 查询。
/// 敏感信息脱敏；日志写入失败绝不影响主程序。
/// </summary>
public sealed class RuntimeLogger
{
    private readonly string _logDir;
    private readonly object _gate = new();

    public RuntimeLogger(string baseDir)
    {
        _logDir = Path.Combine(baseDir, "logs");
        Directory.CreateDirectory(_logDir);
    }

    public string LogDirectory => _logDir;

    public void Info(string eventName, string detail = "") => Write("INFO", eventName, detail);

    public void Warn(string eventName, string detail = "") => Write("WARN", eventName, detail);

    public void Error(string eventName, string detail = "", Exception? ex = null)
        => Write("ERROR", eventName, detail, ex);

    private void Write(string level, string eventName, string detail, Exception? ex = null)
    {
        var sb = new StringBuilder();
        sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"));
        sb.Append(" | ").Append(level.PadRight(5));
        sb.Append(" | ").Append(eventName);
        if (!string.IsNullOrWhiteSpace(detail))
            sb.Append(" | ").Append(OutputSanitizer.Sanitize(detail));
        if (ex is not null)
            sb.Append(" | EX: ").Append(OutputSanitizer.Sanitize(ex.ToString()));
        sb.Append(Environment.NewLine);

        lock (_gate)
        {
            try
            {
                File.AppendAllText(CurrentLogPath, sb.ToString(), Encoding.UTF8);
            }
            catch
            {
                // 诊断日志失败不应导致功能中断
            }
        }
    }

    private string CurrentLogPath => Path.Combine(_logDir, $"runtime-{DateTime.Now:yyyyMMdd}.log");
}

/// <summary>反馈日志脱敏：去掉用户名、机器名，避免泄露隐私。</summary>
internal static class OutputSanitizer
{
    public static string Sanitize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var s = Regex.Replace(text, @"(?i)([a-z]:\\users\\)[^\\]+", "$1<USER>");
        var machine = Environment.MachineName;
        if (!string.IsNullOrWhiteSpace(machine))
            s = Regex.Replace(s, Regex.Escape(machine), "<HOST>", RegexOptions.IgnoreCase);
        return s;
    }
}
