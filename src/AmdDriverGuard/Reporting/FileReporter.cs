using AmdDriverGuard.Detection;

namespace AmdDriverGuard.Reporting;

/// <summary>
/// 详细文件报告（任务 3.2/3.3）：每项记录原始数据、判定、来源；
/// 结果状态写进文件名，用户无需打开即可判断。
/// </summary>
public sealed class FileReporter(Strings s)
{
    /// <summary>生成报告并返回文件路径。结果（正常/关注/异常）写入文件名。</summary>
    public string Write(HealthReport report, string outputDir)
    {
        Directory.CreateDirectory(outputDir);

        var lines = new List<string>
        {
            "==============================",
            s.Header,
            "==============================",
            $"{s.CheckTime}: {report.CheckedAt:yyyy-MM-dd HH:mm:ss}",
            $"{s.Host}: {report.ComputerModel}",
            $"{s.VerdictLabel}: {report.Verdict}   (健康 {report.HealthScore}/100)",
            string.Empty
        };

        foreach (var item in report.Items)
        {
            lines.Add($"[{item.DisplayName}]");
            lines.Add($"  {s.StatusText(item.Status)}: {item.Detail}");
            lines.Add($"  {s.SourceLabel}: {item.Source}");
            lines.Add(string.Empty);
        }

        lines.Add("==============================");
        lines.Add($"{s.FinalResult}: {report.Verdict}");
        lines.Add("==============================");

        var resultTag = report.Verdict switch
        {
            "正常" => "正常",
            "关注" => "关注",
            _ => "异常"
        };
        var fileName = $"AMD自检-{resultTag}-{report.CheckedAt:yyyyMMdd-HHmmss}.txt";
        var path = Path.Combine(outputDir, fileName);

        // GUI 程序使用 UTF-8（带 BOM 便于 Windows 记事本识别）
        File.WriteAllText(path, string.Join(Environment.NewLine, lines),
            new System.Text.UTF8Encoding(true));
        return path;
    }
}
