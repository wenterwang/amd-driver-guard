namespace AmdDriverGuard.Detection;

/// <summary>
/// 显卡信息采集抽象。真实实现走 WMI，测试可实现为内存数据。
/// 通过依赖注入解耦，便于单元测试（任务 2.1）。
/// </summary>
public interface IGpuInfoProvider
{
    IReadOnlyList<GpuInfo> GetAllGpus();
}
