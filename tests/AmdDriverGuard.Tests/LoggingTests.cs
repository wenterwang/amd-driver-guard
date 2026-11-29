using System.IO.Compression;
using AmdDriverGuard.Detection;
using AmdDriverGuard.Logging;
using AmdDriverGuard.Storage;
using Xunit;

namespace AmdDriverGuard.Tests;

public class LoggingTests
{
    [Fact]
    public void 脱敏_隐藏用户名与机器名()
    {
        var path = @"C:\Users\someone\AppData\Roaming\AMD-Driver-Guard";
        var masked = OutputSanitizer.Sanitize(path);
        Assert.DoesNotContain("someone", masked, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("<USER>", masked);
        Assert.DoesNotContain(Environment.MachineName, masked, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void 运行日志_按天落盘且含关键事件()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"adg-log-{Guid.NewGuid():N}");
        try
        {
            var logger = new RuntimeLogger(dir);
            logger.Info("程序启动", "test");
            logger.Error("捕获异常", "boom");

            var file = Path.Combine(dir, "logs", $"runtime-{DateTime.Now:yyyyMMdd}.log");
            Assert.True(File.Exists(file));
            var text = File.ReadAllText(file);
            Assert.Contains("程序启动", text);
            Assert.Contains("ERROR", text);
            Assert.Contains("boom", text);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void 诊断包_含环境摘要与日志()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"adg-diag-{Guid.NewGuid():N}");
        try
        {
            var logger = new RuntimeLogger(dir);
            logger.Info("程序启动", "test");
            using var store = new SqliteCrashStore(Path.Combine(dir, "crashes.db"));
            store.Add(new CrashRecord { EventTime = DateTime.Now, EventId = 4101, DriverVersion = "31.0", DriverName = "amdwddmg" });

            var gpu = new FakeGpuProvider(new GpuInfo
            {
                Name = "AMD Radeon RX 580 2048SP", DriverVersion = "31.0.21924.61",
                RefreshRate = 60, Status = "OK"
            });
            var exporter = new DiagnosticExporter(dir, logger, store, gpu);
            var zipPath = Path.Combine(dir, "diag.zip");
            exporter.Build(zipPath);

            Assert.True(File.Exists(zipPath));
            using var zip = ZipFile.OpenRead(zipPath);
            var names = zip.Entries.Select(e => e.FullName).ToList();
            Assert.Contains("环境摘要.txt", names);
            Assert.Contains("崩溃历史.csv", names);
            Assert.Contains(names, n => n.StartsWith("logs/") && n.EndsWith(".log"));

            var envEntry = zip.GetEntry("环境摘要.txt")!;
            using var reader = new StreamReader(envEntry.Open());
            var env = reader.ReadToEnd();
            Assert.Contains("RX 580", env);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
