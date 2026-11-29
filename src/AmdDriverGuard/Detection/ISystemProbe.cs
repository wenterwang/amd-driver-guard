namespace AmdDriverGuard.Detection;

/// <summary>
/// 系统状态探测抽象（设备管理器状态、蓝屏转储、WU 驱动锁）。
/// 与显卡信息采集分离，便于测试注入。
/// </summary>
public interface ISystemProbe
{
    /// <summary>设备管理器 Display 类设备是否无异常（无黄色感叹号）。</summary>
    (bool ok, string detail) CheckDeviceStatus();

    /// <summary>指定时间窗内是否存在蓝屏转储。</summary>
    (bool exists, string detail) CheckMinidumps(DateTime since);

    /// <summary>Windows Update 是否已被阻止自动推送驱动。</summary>
    bool IsWuDriverUpdateBlocked();
}
