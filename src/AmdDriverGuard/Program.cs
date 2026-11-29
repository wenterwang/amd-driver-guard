using System.Runtime.InteropServices;
using System.Windows.Forms;
using AmdDriverGuard.Config;
using AmdDriverGuard.Detection;
using AmdDriverGuard.Fix;
using AmdDriverGuard.Logging;
using AmdDriverGuard.Monitoring;
using AmdDriverGuard.Notification;
using AmdDriverGuard.Reporting;
using AmdDriverGuard.Storage;
using AmdDriverGuard.UI;

namespace AmdDriverGuard;

/// <summary>程序入口：支持 --check（单次自检）与 --tray（常驻托盘）两种模式。</summary>
public static class Program
{
    private static string BaseDir => AppContext.BaseDirectory;
    private static string DataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AMD-Driver-Guard");

    // 双击（无参数）时隐藏控制台窗口；命令行模式保留控制台输出
    [DllImport("kernel32.dll")]
    private static extern IntPtr GetConsoleWindow();
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    private const int SwHide = 0;

    [STAThread]
    public static int Main(string[] args)
    {
        // 无参数 = 双击托盘常驻：隐藏黑框；带参数 = 命令行：保留控制台
        if (args.Length == 0)
        {
            var consoleWnd = GetConsoleWindow();
            if (consoleWnd != IntPtr.Zero) ShowWindow(consoleWnd, SwHide);
        }

        // 顶层兜底：任何未处理异常写入日志，避免静默崩溃无法定位
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            try
            {
                var dir = Path.Combine(Environment.GetFolderPath(
                    Environment.SpecialFolder.ApplicationData), "AMD-Driver-Guard", "logs");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, $"crash-{DateTime.Now:yyyyMMdd}.log"),
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} | FATAL | {e.ExceptionObject}" + Environment.NewLine);
            }
            catch { /* 忽略 */ }
        };

        // 加载配置与规则（缺失时用默认值，不崩溃）
        var config = AppConfig.Load(BaseDir);
        var rules = DriverRules.Load(BaseDir);
        var strings = new Strings(config.Language);
        var logger = new RuntimeLogger(DataDir);
        logger.Info("程序启动", $"参数: {string.Join(" ", args)}");

        // 依赖组装（任务 1.2：分层 + 依赖注入）
        var gpuProvider = new WmiGpuInfoProvider();
        var eventReader = new WindowsEventLogReader();
        var probe = new WindowsSystemProbe();
        var checker = new HealthChecker(gpuProvider, eventReader, probe, rules, config);
        var console = new ConsoleReporter(strings);
        var fileReporter = new FileReporter(strings);

        // --check：单次自检模式
        if (args.Contains("--check"))
        {
            var report = checker.Check();
            console.Report(report);
            var path = fileReporter.Write(report, Path.Combine(DataDir, "reports"));
            Console.WriteLine($"  {strings.DetailLog}: {path}");
            logger.Info("单次自检", $"结论={report.Verdict} 评分={report.HealthScore} TDR={report.Items.FirstOrDefault(i => i.Key == "tdr")?.Detail}");
            return report.IsNormal ? 0 : 1;
        }

        // --export-diag：一键导出诊断包到桌面
        if (args.Contains("--export-diag"))
        {
            using var diagStore = new SqliteCrashStore(Path.Combine(DataDir, "crashes.db"));
            var diagExporter = new DiagnosticExporter(DataDir, logger, diagStore, gpuProvider);
            var (diagOk, diagMsg) = diagExporter.ExportToDesktop();
            Console.WriteLine(diagMsg);
            return diagOk ? 0 : 1;
        }

        // 修复子命令（面板 UAC 提权时以 runas 调起）：结果用弹窗展示，
        // WinExe 无控制台，Console 输出用户根本看不到。此分支在单实例锁之前，
        // 提权实例不会被已有实例的 Mutex 拦截。
        if (args.Contains("--lock-wu-driver") || args.Contains("--rollback-wu-driver"))
        {
            Application.EnableVisualStyles();
            var fix = new WuDriverLock(new BackupManager(DataDir), new AuditLogger(DataDir));
            var lockOp = args.Contains("--lock-wu-driver");
            var (ok, msg) = lockOp ? fix.Lock() : fix.Rollback();
            logger.Info(lockOp ? "锁定WU驱动(提权)" : "回滚WU驱动(提权)", $"{(ok ? "成功" : "失败")} {msg}");
            MessageBox.Show(msg, strings.IsEnglish ? "AMD Driver Guard · Fix result" : "AMD 驱动守护 · 修复结果",
                MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            return ok ? 0 : 1;
        }
        if (args.Contains("--ddu-guide"))
        {
            Console.WriteLine(strings.IsEnglish ? "DDU cleanup steps:" : "DDU 清理引导步骤：");
            foreach (var step in FixGuidance.DduSteps) Console.WriteLine("  " + step);
            return 0;
        }

        // --tray 或无参数：托盘常驻模式
        // 单实例：已有实例时不再新开托盘，改为通知已有实例弹出面板
        var instanceLock = SingleInstance.Acquire();
        if (instanceLock is null)
        {
            logger.Info("重复启动", "已有实例在运行，已通知其显示面板并退出");
            SingleInstance.NotifyExisting();
            return 0;
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        using var store = new SqliteCrashStore(Path.Combine(DataDir, "crashes.db"));
        var driverVersion = new WmiGpuInfoProvider().GetAllGpus()
            .FirstOrDefault(g => g.IsAmd)?.DriverVersion ?? string.Empty;
        var monitor = new TdrMonitor(store, driverVersion);
        var notifier = new TrayNotifier(config.EnableNotification);
        monitor.TdrCaptured += c => notifier.Notify(
            strings.IsEnglish ? "Driver crash detected" : "检测到掉驱动",
            $"{c.EventTime:HH:mm}  TDR  ({c.DriverName})");

        var exporter = new DiagnosticExporter(DataDir, logger, store, gpuProvider);
        var wuLock = new WuDriverLock(new BackupManager(DataDir), new AuditLogger(DataDir));
        Application.Run(new TrayApp(checker, fileReporter, strings, store, monitor, exporter, logger, config, wuLock));
        return 0;
    }
}
