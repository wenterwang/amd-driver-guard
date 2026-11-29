using System.Text.Json;

namespace AmdDriverGuard.Config;

/// <summary>
/// 驱动版本规则集，外置为可编辑 JSON，便于社区更新而无需改代码。
/// 仅做信息性提示，不强制回退（见 design.md D8）。
/// </summary>
public sealed class DriverRules
{
    public const string DefaultFileName = "driver-rules.json";

    /// <summary>按架构分组的规则。</summary>
    public List<ArchitectureRule> Architectures { get; set; } = new();

    /// <summary>加载规则；文件缺失/损坏时返回内置默认规则。</summary>
    public static DriverRules Load(string baseDir)
    {
        var path = Path.Combine(baseDir, DefaultFileName);
        if (!File.Exists(path))
            return CreateDefault();

        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<DriverRules>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? CreateDefault();
        }
        catch (Exception)
        {
            return CreateDefault();
        }
    }

    /// <summary>内置默认规则：标注老卡架构，供提示使用。</summary>
    public static DriverRules CreateDefault() => new()
    {
        Architectures = new List<ArchitectureRule>
        {
            new()
            {
                Id = "gcn-legacy",
                Name = "GCN 老架构",
                GpuNamePatterns = new List<string> { "R9", "R7", "RX 4", "RX 5", "Vega", "HD 7", "HD 8" },
                Note = "该显卡为 GCN 老架构，已进入 legacy 支持。部分新驱动分支可能出现稳定性问题，建议关注崩溃历史。",
                RiskLevel = "info"
            }
        }
    };

    /// <summary>根据显卡型号查找匹配架构规则。</summary>
    public ArchitectureRule? Match(string gpuName)
    {
        if (string.IsNullOrWhiteSpace(gpuName))
            return null;

        return Architectures.FirstOrDefault(rule =>
            rule.GpuNamePatterns.Any(p =>
                gpuName.Contains(p, StringComparison.OrdinalIgnoreCase)));
    }
}

/// <summary>单个架构的规则定义。</summary>
public sealed class ArchitectureRule
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public List<string> GpuNamePatterns { get; set; } = new();
    public string Note { get; set; } = string.Empty;
    public string RiskLevel { get; set; } = "info";
}
