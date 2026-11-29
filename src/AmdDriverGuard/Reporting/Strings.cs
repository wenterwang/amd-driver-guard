using AmdDriverGuard.Detection;

namespace AmdDriverGuard.Reporting;

/// <summary>
/// 中英双语文案资源（任务 3.4）。所有面向用户的文案集中于此，避免硬编码。
/// </summary>
public sealed class Strings
{
    private readonly string _lang;
    public Strings(string language) => _lang = language == "en" ? "en" : "zh";
    public bool IsEnglish => _lang == "en";

    public string Header => IsEnglish ? "AMD Driver Guard - Self Check" : "AMD 显卡驱动自检";
    public string Mode => IsEnglish ? "Mode: read-only diagnostic" : "模式: 只读诊断，不修改系统设置";
    public string GpuLabel => IsEnglish ? "GPU" : "显卡";
    public string DriverLabel => IsEnglish ? "Driver" : "驱动";
    public string RefreshLabel => IsEnglish ? "Refresh" : "刷新率";
    public string AlertLabel => IsEnglish ? "Alert" : "感叹号";
    public string VerdictLabel => IsEnglish ? "Verdict" : "结论";
    public string Normal => IsEnglish ? "Normal" : "正常";
    public string Attention => IsEnglish ? "Attention" : "关注";
    public string Abnormal => IsEnglish ? "Abnormal" : "异常";
    public string None => IsEnglish ? "None" : "无";
    public string DetailLog => IsEnglish ? "Detail log" : "详细日志";
    public string CheckTime => IsEnglish ? "Check time" : "检查时间";
    public string Host => IsEnglish ? "Host" : "主机";
    public string FinalResult => IsEnglish ? "Final result" : "最终结果";
    public string Pass => IsEnglish ? "Pass" : "通过";
    public string Warning => IsEnglish ? "Warning" : "提示";
    public string Fail => IsEnglish ? "Fail" : "失败";
    public string SourceLabel => IsEnglish ? "Source" : "来源";
    public string DetailLabel => IsEnglish ? "Detail" : "详情";

    public string Info => IsEnglish ? "Info" : "提示";
    public string StatusText(CheckStatus status) => status switch
    {
        Detection.CheckStatus.Pass => Pass,
        Detection.CheckStatus.Warning => Warning,
        Detection.CheckStatus.Info => Info,
        _ => Fail
    };
}
