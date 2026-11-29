using AmdDriverGuard.Fix;
using AmdDriverGuard.Storage;
using Xunit;

namespace AmdDriverGuard.Tests;

public class StorageAndFixTests
{
    [Fact]
    public void SQLite_CRUD正确()
    {
        var path = Path.Combine(Path.GetTempPath(), $"adg-test-{Guid.NewGuid():N}.db");
        try
        {
            using var store = new SqliteCrashStore(path);
            store.Add(new CrashRecord
            {
                EventTime = DateTime.Now.AddDays(-1),
                EventId = 4101,
                DriverName = "amdwddmg",
                DriverVersion = "31.0.21924.61"
            });
            Assert.Single(store.Query());
            Assert.Single(store.Query(driverVersion: "31.0.21924.61"));
            Assert.Empty(store.Query(driverVersion: "99.0"));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void 版本统计_按崩溃次数聚合()
    {
        var path = Path.Combine(Path.GetTempPath(), $"adg-test-{Guid.NewGuid():N}.db");
        try
        {
            using var store = new SqliteCrashStore(path);
            var now = DateTime.Now;
            store.Add(new CrashRecord { EventTime = now, DriverVersion = "v1", EventId = 4101 });
            store.Add(new CrashRecord { EventTime = now, DriverVersion = "v1", EventId = 4101 });
            store.Add(new CrashRecord { EventTime = now, DriverVersion = "v2", EventId = 4101 });

            var stats = store.GetVersionStats();
            Assert.Equal(2, stats.Count);
            Assert.Equal("v1", stats.First().DriverVersion);
            Assert.Equal(2, stats.First().CrashCount);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void 保留策略_清理过期记录()
    {
        var path = Path.Combine(Path.GetTempPath(), $"adg-test-{Guid.NewGuid():N}.db");
        try
        {
            using var store = new SqliteCrashStore(path);
            store.Add(new CrashRecord { EventTime = DateTime.Now.AddDays(-100), DriverVersion = "old", EventId = 4101 });
            store.Add(new CrashRecord { EventTime = DateTime.Now.AddDays(-1), DriverVersion = "new", EventId = 4101 });

            var removed = store.PurgeOlderThan(DateTime.Now.AddDays(-30));
            Assert.Equal(1, removed);
            Assert.Single(store.Query());
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void 版本推荐_崩溃明显更少时推荐()
    {
        var stats = new[]
        {
            new VersionStat { DriverVersion = "stable", CrashCount = 1 },
            new VersionStat { DriverVersion = "bad", CrashCount = 10 }
        };
        Assert.Equal("stable", FixGuidance.RecommendVersion(stats));
    }

    [Fact]
    public void 版本推荐_数据不足时不推荐()
    {
        var stats = new[] { new VersionStat { DriverVersion = "v1", CrashCount = 3 } };
        Assert.Null(FixGuidance.RecommendVersion(stats));
    }

    [Fact]
    public void DDU引导_步骤完整()
    {
        var steps = FixGuidance.DduSteps;
        Assert.True(steps.Count >= 5);
        Assert.Contains(steps, s => s.Contains("安全模式", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void 备份管理_增删查正确()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"adg-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var mgr = new BackupManager(dir);
            mgr.Add(new BackupEntry { OperationId = "wu-driver-lock", RegistryPath = "HKLM\\test", ValueName = "v", OriginalValue = 0, CreatedAt = DateTime.Now });
            Assert.NotNull(mgr.Find("wu-driver-lock"));
            mgr.Remove("wu-driver-lock");
            Assert.Null(mgr.Find("wu-driver-lock"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
