using AmdDriverGuard.Detection;

namespace AmdDriverGuard.Reporting;

/// <summary>控制台精简结论输出（任务 3.1）——只给关键状态，不铺数据。</summary>
public sealed class ConsoleReporter(Strings s)
{
    public void Report(HealthReport report)
    {
        var gpu = report.Gpu;
        var consoleColor = report.Verdict switch
        {
            "正常" => ConsoleColor.Green,
            "关注" => ConsoleColor.Yellow,
            _ => ConsoleColor.Red
        };

        Console.WriteLine();
        Console.WriteLine($"  {s.Header}");
        if (gpu is not null)
        {
            Console.WriteLine($"  {s.GpuLabel}: {gpu.Name}");
            Console.WriteLine($"  {s.DriverLabel}: {gpu.DriverVersion}");
            Console.WriteLine($"  {s.RefreshLabel}: {gpu.RefreshRate} Hz  {gpu.HorizontalResolution}x{gpu.VerticalResolution}");
        }

        var item = report.Items.FirstOrDefault(i => i.Key == "device");
        Console.WriteLine($"  {s.AlertLabel}: {(item?.Status == CheckStatus.Pass ? s.None : item?.Detail ?? "-")}");
        Console.WriteLine();
        Console.ForegroundColor = consoleColor;
        Console.WriteLine($"  ==> {report.Verdict}   (健康 {report.HealthScore}/100)");
        Console.ResetColor();
        Console.WriteLine();
    }
}
