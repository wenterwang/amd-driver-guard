using System.Text.Json;

namespace AmdDriverGuard.Config;

/// <summary>
/// 应用配置模型。所有检测阈值、时间窗口、语言、通知开关集中于此。
/// 配置文件缺失或字段缺省时使用默认值，保证程序不崩溃。
/// </summary>
public sealed class AppConfig
{
    /// <summary>配置文件路径（相对于程序目录）。</summary>
    public const string ConfigFileName = "appsettings.json";

    /// <summary>界面语言：zh / en。</summary>
    public string Language { get; set; } = "zh";

    /// <summary>刷新率最低阈值（Hz）。低于此值判定为不通过。</summary>
    public int MinRefreshRate { get; set; } = 59;

    /// <summary>TDR 事件扫描时间窗口（天）。</summary>
    public int TdrScanDays { get; set; } = 30;

    /// <summary>是否启用桌面通知。</summary>
    public bool EnableNotification { get; set; } = true;

    /// <summary>是否开机自启动。</summary>
    public bool LaunchAtStartup { get; set; } = false;

    /// <summary>崩溃历史保留天数。</summary>
    public int HistoryRetentionDays { get; set; } = 365;

    /// <summary>是否常驻托盘监控。</summary>
    public bool TrayMode { get; set; } = false;

    /// <summary>驱动版本规则文件（相对于程序目录）。</summary>
    public string RulesFileName { get; set; } = "driver-rules.json";

    /// <summary>是否启用运行诊断日志（供用户反馈问题时导出）。</summary>
    public bool EnableDiagnostics { get; set; } = true;

    /// <summary>从指定目录加载配置；文件不存在或解析失败时返回默认配置。</summary>
    public static AppConfig Load(string baseDir)
    {
        var path = Path.Combine(baseDir, ConfigFileName);
        if (!File.Exists(path))
            return new AppConfig();

        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<AppConfig>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? new AppConfig();
        }
        catch (Exception)
        {
            // 配置损坏时静默回退默认值，保证程序可用
            return new AppConfig();
        }
    }

    /// <summary>将当前配置保存为 JSON。</summary>
    public void Save(string baseDir)
    {
        var path = Path.Combine(baseDir, ConfigFileName);
        var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
    }
}
