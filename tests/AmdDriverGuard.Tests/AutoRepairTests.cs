using AmdDriverGuard.Fix;
using Xunit;

namespace AmdDriverGuard.Tests;

public class AutoRepairTests
{
    [Fact]
    public void 设备异常时触发修复()
    {
        var (needs, reason) = AutoRepair.NeedsRepair(
            deviceOk: false, deviceDetail: "错误码 31（驱动加载失败）",
            amdPresent: true, refreshRate: 60, minRefreshRate: 59);

        Assert.True(needs);
        Assert.Contains("错误码 31", reason);
    }

    [Fact]
    public void 刷新率丢失时触发修复()
    {
        var (needs, reason) = AutoRepair.NeedsRepair(
            deviceOk: true, deviceDetail: "正常",
            amdPresent: true, refreshRate: 0, minRefreshRate: 59);

        Assert.True(needs);
        Assert.Contains("刷新率", reason);
    }

    [Fact]
    public void 设备与刷新率正常时不触发修复()
    {
        var (needs, _) = AutoRepair.NeedsRepair(
            deviceOk: true, deviceDetail: "正常",
            amdPresent: true, refreshRate: 60, minRefreshRate: 59);

        Assert.False(needs);
    }

    [Fact]
    public void 未检测到AMD显卡时触发修复()
    {
        var (needs, reason) = AutoRepair.NeedsRepair(
            deviceOk: true, deviceDetail: "正常",
            amdPresent: false, refreshRate: 60, minRefreshRate: 59);

        Assert.True(needs);
        Assert.Contains("AMD", reason);
    }
}
