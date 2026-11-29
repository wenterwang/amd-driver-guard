using AmdDriverGuard.Storage;

namespace AmdDriverGuard.Fix;

/// <summary>
/// DDU 清理引导（任务 6.4）与驱动版本推荐（任务 6.5）。
/// 只提供文字指引，不自动下载或安装驱动（design.md D8 / Non-Goals）。
/// </summary>
public static class FixGuidance
{
    /// <summary>DDU 分步骤清理指引。</summary>
    public static IReadOnlyList<string> DduSteps => new[]
    {
        "1. 从官网下载 DDU (Display Driver Uninstaller) 最新版",
        "2. 下载 AMD 官网稳定的 WHQL 驱动安装包，备用",
        "3. 断开网络（防止 WU 自动 reinstall）",
        "4. Windows 设置 → 恢复 → 高级启动 → 安全模式",
        "5. 在安全模式运行 DDU，选择「清除并重启」",
        "6. 重启后运行已下载的驱动安装包，完成安装",
        "7. 回到本工具，用「锁定驱动」防止 WU 覆盖"
    };

    /// <summary>
    /// 基于崩溃历史推荐：若某版本崩溃次数明显最少，推荐该版本。
    /// 无足够数据时返回空（不强行推荐）。
    /// </summary>
    public static string? RecommendVersion(IReadOnlyList<VersionStat> stats)
    {
        var meaningful = stats.Where(s => s.CrashCount > 0).ToList();
        if (meaningful.Count < 2) return null;

        var best = meaningful.OrderBy(s => s.CrashCount).First();
        var worst = meaningful.OrderByDescending(s => s.CrashCount).First();
        // 仅当最优版本崩溃数明显更少（< 一半）时才推荐
        return best.CrashCount * 2 < worst.CrashCount ? best.DriverVersion : null;
    }
}
