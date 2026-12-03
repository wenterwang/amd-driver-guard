using System.Management;
using AmdDriverGuard.Config;

namespace AmdDriverGuard.Detection;

/// <summary>
/// 检测引擎：聚合所有检测项，计算健康评分，生成结构化报告。
/// 依赖全部通过接口注入，便于单元测试（任务 2.2/2.6）。
/// </summary>
public sealed class HealthChecker
{
    private readonly IGpuInfoProvider _gpuProvider;
    private readonly IEventLogReader _eventReader;
    private readonly ISystemProbe _probe;
    private readonly DriverRules _rules;
    private readonly AppConfig _config;

    public HealthChecker(
        IGpuInfoProvider gpuProvider,
        IEventLogReader eventReader,
        ISystemProbe probe,
        DriverRules rules,
        AppConfig config)
    {
        _gpuProvider = gpuProvider;
        _eventReader = eventReader;
        _probe = probe;
        _rules = rules;
        _config = config;
    }

    /// <summary>执行一次完整检测。</summary>
    public HealthReport Check()
    {
        var items = new List<CheckItem>();
        var gpus = _gpuProvider.GetAllGpus();
        var amdGpu = gpus.FirstOrDefault(g => g.IsAmd);

        // [1] 驱动是否存在（面向 AMD 显卡；无 AMD 卡时给出明确提示）
        if (amdGpu is null)
        {
            items.Add(new CheckItem
            {
                Key = "driver",
                DisplayName = "驱动是否存在",
                Status = CheckStatus.Fail,
                Detail = "未检测到 AMD 显卡驱动",
                Source = "Win32_VideoController -> DriverVersion"
            });
        }
        else
        {
            var driverOk = !string.IsNullOrWhiteSpace(amdGpu.DriverVersion);
            items.Add(new CheckItem
            {
                Key = "driver",
                DisplayName = "驱动是否存在",
                Status = driverOk ? CheckStatus.Pass : CheckStatus.Fail,
                Detail = driverOk ? $"{amdGpu.DriverVersion}" : "驱动版本号为空",
                Source = "Win32_VideoController -> DriverVersion"
            });
        }

        // [3] 设备管理器识别（先查，刷新率判定要引用其结果）
        var (deviceOk, deviceDetail) = _probe.CheckDeviceStatus();
        items.Add(new CheckItem
        {
            Key = "device",
            DisplayName = "设备管理器识别",
            Tip = "设备管理器中显卡是否有黄色感叹号/错误码。错误码 15=加载失败、28=未装驱动、31=设备异常，均属'无声掉驱动'，不会触发 TDR 事件。",
            Status = deviceOk ? CheckStatus.Pass : CheckStatus.Fail,
            Detail = deviceOk ? "正常" : deviceDetail,
            Source = "Win32_PnPEntity -> ConfigManagerErrorCode"
        });

        // [2] 刷新率 >= 阈值
        // 设备加载失败（CM_PROB_*）时 WMI 读不到刷新率返回 0，这是连带症状，
        // 不重复判为独立故障（设备项已重扣 20 分），标 Info 并说明原因。
        var rates = gpus.Where(g => g.IsAmd).Select(g => g.RefreshRate).ToList();
        var refreshOk = rates.Count > 0 && rates.Any(r => r >= _config.MinRefreshRate);
        var refreshStatus = refreshOk ? CheckStatus.Pass
            : !deviceOk ? CheckStatus.Info : CheckStatus.Fail;
        var refreshDetail = rates.Count > 0 && rates.Any(r => r > 0)
            ? string.Join(", ", rates.Where(r => r > 0)) + " Hz"
            : !deviceOk ? "读不到（设备异常，见设备管理器识别）" : "无数据";
        items.Add(new CheckItem
        {
            Key = "refresh",
            DisplayName = $"刷新率 >= {_config.MinRefreshRate}Hz",
            Status = refreshStatus,
            Detail = refreshDetail,
            Source = "Win32_VideoController -> CurrentRefreshRate"
        });

        // [4] TDR 事件扫描
        var since = DateTime.Now.AddDays(-_config.TdrScanDays);
        var tdrEvents = _eventReader.ReadTdrEvents(since);
        items.Add(new CheckItem
        {
            Key = "tdr",
            DisplayName = $"TDR 崩溃（近 {_config.TdrScanDays} 天）",
            Status = tdrEvents.Count == 0 ? CheckStatus.Pass : CheckStatus.Fail,
            Detail = tdrEvents.Count == 0
                ? "0 次"
                : $"{tdrEvents.Count} 次，最近 {tdrEvents[0].TimeCreated:MM-dd HH:mm}",
            Source = "System 日志 Event ID 4101"
        });

        // [5] 蓝屏转储
        var (dumpExists, dumpDetail) = _probe.CheckMinidumps(since);
        items.Add(new CheckItem
        {
            Key = "dump",
            DisplayName = "蓝屏转储",
            Tip = "系统蓝屏时自动保存的内存转储文件（C:\\Windows\\Minidump）。有记录说明近期发生过蓝屏，常与驱动稳定性相关",
            Status = dumpExists ? CheckStatus.Warning : CheckStatus.Pass,
            Detail = dumpExists ? dumpDetail : "无",
            Source = "%WINDIR%\\Minidump\\*.dmp"
        });

        // [6] WU 驱动覆盖风险（信息性提示：未锁定不判为风险，不影响结论与托盘颜色）
        var wuBlocked = _probe.IsWuDriverUpdateBlocked();
        items.Add(new CheckItem
        {
            Key = "wu",
            DisplayName = "WU 自动更新驱动",
            Status = wuBlocked ? CheckStatus.Pass : CheckStatus.Info,
            Detail = wuBlocked ? "已锁定" : "未锁定（可选：一键修复中可锁定）",
            Source = "HKLM\\...\\DeviceDriverUpdate"
        });

        // [7] 架构提示（信息性：本工具本就面向老卡，不作为风险，不影响结论与托盘颜色）
        var rule = amdGpu is null ? null : _rules.Match(amdGpu.Name);
        items.Add(new CheckItem
        {
            Key = "arch",
            DisplayName = "架构提示",
            Status = rule is null ? CheckStatus.Pass : CheckStatus.Info,
            Detail = rule?.Note ?? "无已知风险",
            Source = $"{_config.RulesFileName} -> {rule?.Id ?? "-"}"
        });

        // 计算健康评分与结论
        var score = CalculateScore(items);
        var verdict = DetermineVerdict(items);

        return new HealthReport
        {
            CheckedAt = DateTime.Now,
            ComputerModel = GetComputerModel(),
            Gpu = amdGpu,
            Items = items,
            HealthScore = score,
            Verdict = verdict
        };
    }

    /// <summary>加权扣分模型：TDR/驱动缺失/设备异常重扣，Warning 轻扣；Info 不扣分。</summary>
    internal static int CalculateScore(IReadOnlyList<CheckItem> items)
    {
        var score = 100;
        foreach (var item in items)
        {
            var weight = item.Key switch
            {
                "tdr" => 40,
                "driver" => 25,
                "device" => 20,
                "refresh" => 10,
                "dump" => 10,
                "wu" => 5,
                "arch" => 5,
                _ => 5
            };
            if (item.Status == CheckStatus.Fail) score -= weight;
            else if (item.Status == CheckStatus.Warning) score -= (int)Math.Ceiling(weight * 0.4);
            // Info（老卡/WU 提示）仅供参考，不扣分
        }
        return Math.Clamp(score, 0, 100);
    }

    /// <summary>结论判定：Fail 为异常；Warning 为关注；Info（老卡/WU 提示）不影响结论，仍为正常。</summary>
    internal static string DetermineVerdict(IReadOnlyList<CheckItem> items)
    {
        if (items.Any(i => i.Status == CheckStatus.Fail))
            return "异常";
        if (items.Any(i => i.Status == CheckStatus.Warning))
            return "关注";
        return "正常";
    }

    private static string GetComputerModel()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Model FROM Win32_ComputerSystem");
            foreach (var obj in searcher.Get())
            {
                using (obj)
                    return obj["Model"]?.ToString()?.Trim() ?? string.Empty;
            }
        }
        catch (Exception)
        {
            // 忽略
        }
        return string.Empty;
    }
}
