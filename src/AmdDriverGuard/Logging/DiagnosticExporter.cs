using System.IO.Compression;
using System.Reflection;
using AmdDriverGuard.Detection;
using AmdDriverGuard.Storage;

namespace AmdDriverGuard.Logging;

/// <summary>
/// 一键导出诊断包：把运行日志 + 最近自检报告 + 崩溃历史 + 环境摘要打包成 zip。
/// 别人反馈时直接发这个包，开发者可快速定位问题。全程本地，脱敏处理。
/// </summary>
public sealed class DiagnosticExporter
{
    private readonly RuntimeLogger _logger;
    private readonly ICrashStore _store;
    private readonly Detection.IGpuInfoProvider _gpuProvider;
    private readonly string _dataDir;
    private readonly string _reportsDir;
    private readonly string _logDir;

    public DiagnosticExporter(string dataDir, RuntimeLogger logger, ICrashStore store,
        Detection.IGpuInfoProvider gpuProvider)
    {
        _dataDir = dataDir;
        _logger = logger;
        _store = store;
        _gpuProvider = gpuProvider;
        _reportsDir = Path.Combine(dataDir, "reports");
        _logDir = logger.LogDirectory;
    }

    /// <summary>导出到桌面，返回 (是否成功, zip路径或错误信息)。</summary>
    public (bool success, string message) ExportToDesktop()
    {
        try
        {
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrWhiteSpace(desktop))
                return (false, "无法定位桌面目录");

            var zipPath = Path.Combine(desktop, $"AMD诊断包-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
            Build(zipPath);
            _logger.Info("诊断包导出", zipPath);
            return (true, zipPath);
        }
        catch (Exception ex)
        {
            _logger.Error("诊断包导出失败", ex.Message, ex);
            return (false, $"导出失败: {ex.Message}");
        }
    }

    /// <summary>构建 zip 诊断包（供导出与测试共用）。</summary>
    internal string Build(string zipPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(zipPath)!);
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);

        // 1) 环境摘要（脱敏）
        AddText(zip, "环境摘要.txt", BuildEnvironmentSummary());

        // 2) 崩溃历史 CSV
        AddText(zip, "崩溃历史.csv", BuildCrashCsv());

        // 3) 运行日志（最近 7 天）
        AddFiles(zip, _logDir, "runtime-*.log", "logs/", 7);

        // 4) 自检报告（最近 10 份）
        AddFiles(zip, _reportsDir, "AMD自检-*.txt", "reports/", 10);

        return zipPath;
    }

    private string BuildEnvironmentSummary()
    {
        var gpu = _gpuProvider.GetAllGpus().FirstOrDefault(g => g.IsAmd);
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "0.1.0";
        var lines = new[]
        {
            $"导出时间: {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
            $"工具版本: {version}",
            $"操作系统: {Environment.OSVersion.VersionString}  (64位: {Environment.Is64BitOperatingSystem})",
            $"运行时: .NET {Environment.Version}",
            $"显卡: {gpu?.Name ?? "未检测到 AMD 显卡"}",
            $"驱动版本: {gpu?.DriverVersion ?? "-"}",
            $"驱动日期: {gpu?.DriverDate?.ToString("yyyy-MM-dd") ?? "-"}",
            $"刷新率: {gpu?.RefreshRate} Hz",
            $"分辨率: {gpu?.HorizontalResolution}x{gpu?.VerticalResolution}",
            $"设备状态: {gpu?.Status ?? "-"}",
            string.Empty,
            "反馈说明: 把本 zip 连同问题描述一起发给维护者，可附出现时间。"
        };
        return OutputSanitizer.Sanitize(string.Join(Environment.NewLine, lines));
    }

    private string BuildCrashCsv()
    {
        var lines = new List<string> { "时间,事件ID,驱动名,驱动版本,消息" };
        foreach (var c in _store.Query())
        {
            lines.Add(string.Join(",",
                Csv(c.EventTime.ToString("yyyy-MM-dd HH:mm:ss")),
                c.EventId,
                Csv(c.DriverName),
                Csv(c.DriverVersion),
                Csv(c.Message)));
        }
        return OutputSanitizer.Sanitize(string.Join(Environment.NewLine, lines));
    }

    private static string Csv(string value)
        => "\"" + value.Replace("\"", "\"\"") + "\"";

    private static void AddText(ZipArchive zip, string entryName, string content)
    {
        var entry = zip.CreateEntry(entryName);
        using var writer = new StreamWriter(entry.Open(), new System.Text.UTF8Encoding(true));
        writer.Write(content);
    }

    private static void AddFiles(ZipArchive zip, string dir, string pattern,
        string entryPrefix, int recentDays)
    {
        if (!Directory.Exists(dir)) return;
        var cutoff = DateTime.Now.AddDays(-recentDays);
        var files = new DirectoryInfo(dir)
            .GetFiles(pattern)
            .Where(f => f.LastWriteTime >= cutoff)
            .OrderByDescending(f => f.LastWriteTime);
        foreach (var file in files)
        {
            var entry = zip.CreateEntry(entryPrefix + file.Name);
            using var src = file.OpenRead();
            using var dst = entry.Open();
            src.CopyTo(dst);
        }
    }
}
