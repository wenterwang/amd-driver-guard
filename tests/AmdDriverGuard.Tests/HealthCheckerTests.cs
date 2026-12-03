using AmdDriverGuard.Config;
using AmdDriverGuard.Detection;
using Xunit;

namespace AmdDriverGuard.Tests;

/// <summary>测试用的内存显卡信息提供者。</summary>
internal sealed class FakeGpuProvider(params GpuInfo[] gpus) : IGpuInfoProvider
{
    public IReadOnlyList<GpuInfo> GetAllGpus() => gpus;
}

internal sealed class FakeEventReader(params TdrEvent[] events) : IEventLogReader
{
    public IReadOnlyList<TdrEvent> ReadTdrEvents(DateTime since) => events;
}

internal sealed class FakeProbe(
    bool deviceOk = true, string deviceDetail = "OK",
    bool dumpExists = false, string dumpDetail = "",
    bool wuBlocked = true) : ISystemProbe
{
    public (bool, string) CheckDeviceStatus() => (deviceOk, deviceDetail);
    public (bool, string) CheckMinidumps(DateTime since) => (dumpExists, dumpDetail);
    public bool IsWuDriverUpdateBlocked() => wuBlocked;
}

public class HealthCheckerTests
{
    private static HealthChecker Create(
        IGpuInfoProvider? gpu = null,
        IEventLogReader? events = null,
        ISystemProbe? probe = null,
        AppConfig? config = null)
        => new(
            gpu ?? new FakeGpuProvider(new GpuInfo { Name = "AMD Radeon RX 6600", DriverVersion = "31.0.21924.61", RefreshRate = 60, Status = "OK" }),
            events ?? new FakeEventReader(),
            probe ?? new FakeProbe(),
            DriverRules.CreateDefault(),
            config ?? new AppConfig());

    [Fact]
    public void 全部正常_结论为正常且满分()
    {
        var report = Create().Check();
        Assert.Equal("正常", report.Verdict);
        Assert.Equal(100, report.HealthScore);
        Assert.All(report.Items, i => Assert.NotEqual(CheckStatus.Fail, i.Status));
    }

    [Fact]
    public void TDR事件存在_结论为异常且扣分()
    {
        var tdr = new TdrEvent { TimeCreated = DateTime.Now.AddHours(-1), EventId = 4101, Message = "amdwddmg stopped" };
        var report = Create(events: new FakeEventReader(tdr)).Check();
        Assert.Equal("异常", report.Verdict);
        Assert.True(report.HealthScore < 100);
        Assert.Equal(CheckStatus.Fail, report.Items.First(i => i.Key == "tdr").Status);
    }

    [Fact]
    public void 驱动缺失_结论为异常()
    {
        var report = Create(gpu: new FakeGpuProvider()).Check();
        Assert.Equal("异常", report.Verdict);
        Assert.Equal(CheckStatus.Fail, report.Items.First(i => i.Key == "driver").Status);
    }

    [Fact]
    public void 刷新率不足_该项失败()
    {
        var gpu = new FakeGpuProvider(new GpuInfo { Name = "AMD Radeon RX 580", DriverVersion = "31.0", RefreshRate = 30, Status = "OK" });
        var report = Create(gpu: gpu).Check();
        Assert.Equal(CheckStatus.Fail, report.Items.First(i => i.Key == "refresh").Status);
    }

    [Fact]
    public void WU未锁定_仅信息提示不影响结论()
    {
        var report = Create(probe: new FakeProbe(wuBlocked: false)).Check();
        Assert.Equal("正常", report.Verdict);
        Assert.Equal(100, report.HealthScore);
        Assert.Equal(CheckStatus.Info, report.Items.First(i => i.Key == "wu").Status);
    }

    [Fact]
    public void 老卡加WU未锁定_仍为正常绿盾()
    {
        var gpu = new FakeGpuProvider(new GpuInfo { Name = "AMD Radeon RX 580 2048SP", DriverVersion = "31.0.21924.61", RefreshRate = 60, Status = "OK" });
        var report = Create(gpu: gpu, probe: new FakeProbe(wuBlocked: false)).Check();
        Assert.Equal("正常", report.Verdict);
        Assert.Equal(100, report.HealthScore);
    }

    [Fact]
    public void 仅蓝屏转储警告_结论为关注()
    {
        var report = Create(probe: new FakeProbe(dumpExists: true, dumpDetail: "2 个转储")).Check();
        Assert.Equal("关注", report.Verdict);
    }

    [Fact]
    public void 蓝屏转储_标记为Warning()
    {
        var report = Create(probe: new FakeProbe(dumpExists: true, dumpDetail: "2 个转储")).Check();
        Assert.Equal(CheckStatus.Warning, report.Items.First(i => i.Key == "dump").Status);
    }

    [Fact]
    public void 老卡架构_给出信息性提示不影响结论()
    {
        var gpu = new FakeGpuProvider(new GpuInfo { Name = "AMD Radeon RX 580", DriverVersion = "31.0", RefreshRate = 60, Status = "OK" });
        var report = Create(gpu: gpu).Check();
        var arch = report.Items.First(i => i.Key == "arch");
        Assert.Equal(CheckStatus.Info, arch.Status);
        Assert.Contains("legacy", arch.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("正常", report.Verdict);
    }

    [Fact]
    public void 设备加载失败CM_PROB_判异常且设备项失败()
    {
        var probe = new FakeProbe(deviceOk: false,
            deviceDetail: "AMD Radeon RX 580 2048SP · CM_PROB_FAILED_ADD（加载失败）");
        var report = Create(probe: probe).Check();
        Assert.Equal("异常", report.Verdict);
        Assert.Equal(CheckStatus.Fail, report.Items.First(i => i.Key == "device").Status);
        Assert.Contains("FAILED_ADD", report.Items.First(i => i.Key == "device").Detail);
    }

    [Fact]
    public void 设备失败且刷新率读不到_刷新率不重复扣分()
    {
        // 设备加载失败时 WMI 刷新率为 0，属连带症状，标 Info 不重复扣 10 分
        var gpu = new FakeGpuProvider(new GpuInfo
        {
            Name = "AMD Radeon RX 580 2048SP",
            DriverVersion = "31.0.21924.61",
            RefreshRate = 0,
            Status = "Error"
        });
        var probe = new FakeProbe(deviceOk: false, deviceDetail: "CM_PROB_FAILED_ADD");
        var report = Create(gpu: gpu, probe: probe).Check();
        Assert.Equal(CheckStatus.Info, report.Items.First(i => i.Key == "refresh").Status);
        Assert.Contains("设备异常", report.Items.First(i => i.Key == "refresh").Detail);
        // 100 - device(20) = 80，不再扣 refresh(10)
        Assert.Equal(80, report.HealthScore);
    }

    [Fact]
    public void 评分下限为0()
    {
        var items = new[]
        {
            new CheckItem { Key = "tdr", Status = CheckStatus.Fail },
            new CheckItem { Key = "driver", Status = CheckStatus.Fail },
            new CheckItem { Key = "device", Status = CheckStatus.Fail }
        };
        Assert.True(HealthChecker.CalculateScore(items) >= 0);
    }
}
