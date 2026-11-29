using System.Drawing;
using System.Windows.Forms;
using AmdDriverGuard.Detection;
using AmdDriverGuard.Logging;
using AmdDriverGuard.Monitoring;
using AmdDriverGuard.Reporting;
using AmdDriverGuard.Storage;

namespace AmdDriverGuard.UI;

/// <summary>
/// 托盘常驻应用（任务 4.2 / 7.1）：右下角图标 + 三色状态 + 悬停一句话摘要。
/// 点击托盘图标展开详情面板。参考 BatteryHub 的极简交互。
/// </summary>
public sealed class TrayApp : ApplicationContext
{
    // 缓存三种状态的图标（Icon.FromHandle 依赖句柄，静态持有避免被回收）
    private static readonly Icon IconNormal = ShieldIcon.Create(ShieldIcon.Tone.Normal);
    private static readonly Icon IconAttention = ShieldIcon.Create(ShieldIcon.Tone.Attention);
    private static readonly Icon IconAbnormal = ShieldIcon.Create(ShieldIcon.Tone.Abnormal);

    private readonly NotifyIcon _tray;
    private readonly HealthChecker _checker;
    private readonly FileReporter _reporter;
    private readonly Strings _strings;
    private readonly ICrashStore _store;
    private readonly TdrMonitor _monitor;
    private readonly DiagnosticExporter _exporter;
    private readonly RuntimeLogger _logger;
    private readonly AmdDriverGuard.Config.AppConfig _config;
    private readonly AmdDriverGuard.Fix.WuDriverLock _wuLock;
    private readonly SingleInstance.ShowListener? _showListener;
    private MainPanel? _panel;

    public TrayApp(HealthChecker checker, FileReporter reporter, Strings strings,
        ICrashStore store, TdrMonitor monitor, DiagnosticExporter exporter, RuntimeLogger logger,
        AmdDriverGuard.Config.AppConfig config, AmdDriverGuard.Fix.WuDriverLock wuLock)
    {
        _checker = checker;
        _reporter = reporter;
        _strings = strings;
        _store = store;
        _monitor = monitor;
        _exporter = exporter;
        _logger = logger;
        _config = config;
        _wuLock = wuLock;

        _tray = new NotifyIcon
        {
            Icon = IconNormal,
            Visible = true,
            Text = _strings.IsEnglish ? "AMD Driver Guard" : "AMD 驱动守护"
        };
        _tray.DoubleClick += (_, _) => OpenPanel();
        _tray.ContextMenuStrip = BuildMenu();

        // 监听重复启动实例的"显示面板"通知（失败不影响托盘主功能）
        try { _showListener = new SingleInstance.ShowListener(OpenPanel); }
        catch (Exception ex) { _logger.Warn("面板通知监听不可用", ex.Message); }

        // 启动常驻监控，捕获 TDR 时刷新托盘状态并记录日志
        _monitor.TdrCaptured += c =>
        {
            _logger.Warn("捕获 TDR", $"{c.EventTime:yyyy-MM-dd HH:mm:ss} {c.DriverName} 版本={c.DriverVersion}");
            UpdateTray(HealthStatus.Abnormal, _strings.IsEnglish ? "Driver error" : "驱动异常");
        };
        _monitor.Start();

        // 启动时做一次快速自检
        RefreshStatus();
    }

    private enum HealthStatus { Normal, Attention, Abnormal }

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(_strings.IsEnglish ? "Open panel" : "打开面板", null, (_, _) => OpenPanel());
        menu.Items.Add(_strings.IsEnglish ? "Run check" : "立即自检", null, (_, _) => RefreshStatus(showBalloon: true));
        menu.Items.Add(_strings.IsEnglish ? "Export diagnostics" : "导出诊断包", null, (_, _) => ExportDiagnostics());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_strings.IsEnglish ? "Exit" : "退出", null, (_, _) => Exit());
        return menu;
    }

    /// <summary>执行一次自检并刷新托盘图标颜色与提示文本。
    /// WMI 查询必须在 MTA 线程池执行：STA UI 线程与 EventLogWatcher 并存时，
    /// 同线程 WMI 查询会死锁/失败（真机验证：第一次成功、后续全失败）。
    /// showBalloon：手动"立即自检"时弹气泡反馈结果；启动例行自检保持安静。</summary>
    private async void RefreshStatus(bool showBalloon = false)
    {
        try
        {
            var report = await Task.Run(() => _checker.Check());
            var status = report.Verdict switch
            {
                "正常" => HealthStatus.Normal,
                "关注" => HealthStatus.Attention,
                _ => HealthStatus.Abnormal
            };
            // 悬停只给一句话结论：正常 → 驱动正常，其余 → 驱动异常
            var summary = report.Verdict == "正常"
                ? (_strings.IsEnglish ? "Driver OK" : "驱动正常")
                : (_strings.IsEnglish ? "Driver error" : "驱动异常");
            UpdateTray(status, summary);
            _reporter.Write(report, AppDataDir);

            if (showBalloon)
            {
                _tray.BalloonTipTitle = _strings.IsEnglish ? "AMD Driver Guard · Self check" : "AMD 驱动守护 · 立即自检";
                _tray.BalloonTipText = summary;
                _tray.ShowBalloonTip(2000);
            }
        }
        catch (Exception ex)
        {
            _logger.Warn("自检失败", ex.Message);
        }
    }

    private void UpdateTray(HealthStatus status, string summary)
    {
        _tray.Icon = status switch
        {
            HealthStatus.Normal => IconNormal,
            HealthStatus.Attention => IconAttention,
            _ => IconAbnormal
        };
        // 悬停一句话结论，不铺数据
        _tray.Text = $"{(_strings.IsEnglish ? "AMD Driver Guard" : "AMD 驱动守护")} · {summary}";
    }

    private void ExportDiagnostics()
    {
        var (ok, msg) = _exporter.ExportToDesktop();
        MessageBox.Show(msg,
            _strings.IsEnglish ? "Diagnostic package" : "诊断包",
            MessageBoxButtons.OK,
            ok ? MessageBoxIcon.Information : MessageBoxIcon.Error);
    }

    private void OpenPanel()
    {
        if (_panel is null || _panel.IsDisposed)
            _panel = new MainPanel(_checker, _store, _strings, _config, _wuLock, _exporter);
        if (_panel.WindowState == FormWindowState.Minimized)
            _panel.WindowState = FormWindowState.Normal;
        _panel.Show();
        _panel.BringToFront();
        _panel.Activate();
    }

    private static string AppDataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "AMD-Driver-Guard", "reports");

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _monitor.Dispose();
            _showListener?.Dispose();
            _tray.Visible = false;
            _tray.Dispose();
            _panel?.Dispose();
        }
        base.Dispose(disposing);
    }

    private void Exit()
    {
        Dispose();
        ExitThread();
    }
}
