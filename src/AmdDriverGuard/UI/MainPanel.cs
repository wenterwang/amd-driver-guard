using System.Diagnostics;
using System.Windows.Forms;
using AmdDriverGuard.Config;
using AmdDriverGuard.Detection;
using AmdDriverGuard.Fix;
using AmdDriverGuard.Logging;
using AmdDriverGuard.Reporting;
using AmdDriverGuard.Storage;

namespace AmdDriverGuard.UI;

/// <summary>
/// 二级详情面板：左侧导航 + 右侧内容，铺满窗口。
/// 四页（自上而下）：概览 / 一键修复 / 设置 / 崩溃历史（对应 design.md UI Design）。
/// </summary>
public sealed class MainPanel : Form
{
    private readonly HealthChecker _checker;
    private readonly ICrashStore _store;
    private readonly Strings _s;
    private readonly AppConfig _config;
    private readonly WuDriverLock _wuLock;
    private readonly DiagnosticExporter _exporter;

    private readonly Panel _pageOverview = new();
    private readonly Panel _pageHistory = new();
    private readonly Panel _pageFix = new();
    private readonly Panel _pageSettings = new();
    private readonly Dictionary<string, (Panel page, Button nav)> _pages = new();

    private readonly DataGridView _overviewGrid = NewGrid();
    private readonly Label _statusLabel = new();
    private readonly Label _gpuLabel = new();
    private readonly Label _scoreLabel = new();
    // 底部横向详情条：点选明细行时展示该项完整信息
    private readonly Label _detailTitle = new();
    private readonly TextBox _detailBody = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None };
    private HealthReport? _report;

    private readonly DataGridView _historyGrid = NewGrid();
    private readonly TextBox _statsBox = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };

    public MainPanel(HealthChecker checker, ICrashStore store, Strings s, AppConfig config, WuDriverLock wuLock, DiagnosticExporter exporter)
    {
        _checker = checker;
        _store = store;
        _s = s;
        _config = config;
        _wuLock = wuLock;
        _exporter = exporter;

        Text = _s.IsEnglish ? "AMD Driver Guard" : "AMD 驱动守护";
        Width = 880;
        Height = 540;
        MinimumSize = new Size(760, 440);
        StartPosition = FormStartPosition.CenterScreen;

        BuildShell();
        BuildOverview();
        BuildHistory();
        BuildFix();
        BuildSettings();
        LoadData();
        ShowPage("overview");
    }

    private static DataGridView NewGrid() => new()
    {
        Dock = DockStyle.Fill,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        ReadOnly = true,
        AllowUserToAddRows = false,
        RowHeadersVisible = false,
        BackgroundColor = Color.White,
        BorderStyle = BorderStyle.FixedSingle
    };

    /// <summary>外层骨架：左导航 130px + 右内容区 Fill。</summary>
    private void BuildShell()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 1, ColumnCount = 2, Margin = Padding.Empty };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var nav = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(32, 36, 44), Padding = new Padding(0, 12, 0, 0) };
        var content = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14) };

        // Dock.Top 后加的显示在上面，因此按视觉顺序的倒序添加：
        // 崩溃历史 → 设置 → 一键修复 → 概览，最终自上而下为 概览/一键修复/设置/崩溃历史
        var items = new (string key, string zh, string en)[]
        {
            ("history", "崩溃历史", "Crash history"),
            ("settings", "设置", "Settings"),
            ("fix", "一键修复", "One-click fix"),
            ("overview", "概览", "Overview")
        };
        foreach (var (key, zh, en) in items)
        {
            var btn = new Button
            {
                Text = _s.IsEnglish ? en : zh,
                Dock = DockStyle.Top,
                Height = 46,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(32, 36, 44),
                ForeColor = Color.FromArgb(210, 214, 220),
                Font = new Font("Segoe UI", 10),
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(14, 0, 0, 0)
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.Click += (_, _) => ShowPage(key);
            nav.Controls.Add(btn);
            // Dock.Top 后加的在上面，用 BringToFront 保证顺序（倒序添加）
            _pages[key] = (key switch
            {
                "history" => _pageHistory,
                "fix" => _pageFix,
                "settings" => _pageSettings,
                _ => _pageOverview
            }, btn);
        }

        foreach (var page in new[] { _pageOverview, _pageHistory, _pageFix, _pageSettings })
        {
            page.Dock = DockStyle.Fill;
            page.Visible = false;
            content.Controls.Add(page);
        }

        root.Controls.Add(nav, 0, 0);
        root.Controls.Add(content, 1, 0);
        Controls.Add(root);
    }

    private void ShowPage(string key)
    {
        foreach (var (k, (page, nav)) in _pages)
        {
            page.Visible = k == key;
            var active = k == key;
            nav.BackColor = active ? Color.FromArgb(58, 76, 108) : Color.FromArgb(32, 36, 44);
            nav.ForeColor = active ? Color.White : Color.FromArgb(210, 214, 220);
        }
        if (key == "history") LoadHistory();
        if (key == "overview") LoadData();
    }

    /// <summary>概览页：左侧（状态表头 + 明细表格）+ 右侧方形详情框。</summary>
    private void BuildOverview()
    {
        var header = new TableLayoutPanel { Dock = DockStyle.Top, RowCount = 3, ColumnCount = 2, Height = 116, Margin = new Padding(0, 0, 0, 10) };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        header.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        header.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));

        _statusLabel.Font = new Font("Segoe UI", 12, FontStyle.Bold);
        _statusLabel.Dock = DockStyle.Fill;
        _statusLabel.TextAlign = ContentAlignment.MiddleLeft;
        _scoreLabel.Font = new Font("Segoe UI", 11, FontStyle.Bold);
        _scoreLabel.Dock = DockStyle.Fill;
        _scoreLabel.TextAlign = ContentAlignment.MiddleLeft;
        _gpuLabel.Dock = DockStyle.Fill;
        _gpuLabel.TextAlign = ContentAlignment.MiddleLeft;

        header.Controls.Add(LabelOf(_s.IsEnglish ? "Status" : "状态"), 0, 0);
        header.Controls.Add(_statusLabel, 1, 0);
        header.Controls.Add(LabelOf(_s.IsEnglish ? "Score" : "健康"), 0, 1);
        header.Controls.Add(_scoreLabel, 1, 1);
        header.Controls.Add(LabelOf(_s.IsEnglish ? "GPU" : "显卡"), 0, 2);
        header.Controls.Add(_gpuLabel, 1, 2);

        var title = LabelOf(_s.IsEnglish ? "  Check details (click a row for details)" : "  检测明细（点击行查看详情）");
        title.Dock = DockStyle.Top;
        title.Height = 24;
        title.Font = new Font("Segoe UI", 9, FontStyle.Bold);

        _overviewGrid.Columns.Add("name", _s.IsEnglish ? "Check" : "检测项");
        _overviewGrid.Columns.Add("status", _s.IsEnglish ? "Status" : "判定");
        _overviewGrid.Columns.Add("detail", _s.IsEnglish ? "Detail" : "详情");
        // 检测项/判定按内容自适应（包裹文字），详情列吃掉剩余宽度
        _overviewGrid.Columns[0].AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells;
        _overviewGrid.Columns[1].AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells;
        foreach (DataGridViewColumn col in _overviewGrid.Columns)
        {
            col.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            col.SortMode = DataGridViewColumnSortMode.NotSortable;
        }
        _overviewGrid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
        _overviewGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _overviewGrid.SelectionChanged += (_, _) => UpdateDetailBox();

        // 底部横向详情条：宽度和表格完全一致，紧贴表格下边缘，零割裂
        var barBack = Color.FromArgb(247, 248, 250);
        var detailBar = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 150,
            BackColor = barBack,
            BorderStyle = BorderStyle.FixedSingle,
            Padding = new Padding(10, 6, 10, 6)
        };
        _detailTitle.Dock = DockStyle.Top;
        _detailTitle.Height = 28;
        _detailTitle.Font = new Font("Segoe UI", 11, FontStyle.Bold);
        _detailTitle.TextAlign = ContentAlignment.MiddleLeft;
        _detailTitle.BackColor = barBack;
        _detailBody.BackColor = barBack;
        _detailBody.Font = new Font("Segoe UI", 9);
        detailBar.Controls.Add(_detailBody);   // Fill
        detailBar.Controls.Add(_detailTitle);  // Top

        // 后加的先布局：详情条占底部，header/title 依次占顶部，表格填满中间
        _pageOverview.Controls.Add(_overviewGrid);
        _pageOverview.Controls.Add(title);
        _pageOverview.Controls.Add(header);
        _pageOverview.Controls.Add(detailBar);
    }

    /// <summary>底部横向详情条：随明细表选中行刷新（标题=项目·判定，正文=结果/说明/建议/来源）。</summary>
    private void UpdateDetailBox()
    {
        var item = SelectedItem();
        if (item is null)
        {
            _detailTitle.Text = _s.IsEnglish ? "Details" : "详情";
            _detailTitle.ForeColor = SystemColors.ControlText;
            _detailBody.Text = _s.IsEnglish ? "Click a row in the check table above to see details." : "点击上方检测明细中的某一行，这里会显示该项目的完整信息。";
            return;
        }

        var statusText = _s.StatusText(item.Status);
        _detailTitle.Text = $"{item.DisplayName} · {statusText}";
        // 标题按判定状态着色：通过=绿、提示/警告=黄、失败=红
        _detailTitle.ForeColor = item.Status switch
        {
            CheckStatus.Pass => Color.FromArgb(46, 160, 67),
            CheckStatus.Warning or CheckStatus.Info => Color.FromArgb(190, 138, 20),
            _ => Color.FromArgb(207, 34, 46)
        };
        var parts = new List<string>
        {
            (_s.IsEnglish ? "Result: " : "结果：") + (string.IsNullOrWhiteSpace(item.Detail) ? "-" : item.Detail)
        };
        if (!string.IsNullOrWhiteSpace(item.Tip))
            parts.Add((_s.IsEnglish ? "About: " : "说明：") + item.Tip);
        var suggestion = SuggestionFor(item);
        if (!string.IsNullOrWhiteSpace(suggestion))
            parts.Add((_s.IsEnglish ? "Suggestion: " : "建议：") + suggestion);
        parts.Add((_s.IsEnglish ? "Data source: " : "数据来源：") + item.Source);
        _detailBody.Text = string.Join(Environment.NewLine, parts);
    }

    private CheckItem? SelectedItem()
    {
        if (_report is null || _overviewGrid.SelectedRows.Count == 0) return null;
        var idx = _overviewGrid.SelectedRows[0].Index;
        if (idx < 0 || idx >= _report.Items.Count) return null;
        return _report.Items[idx];
    }

    /// <summary>按检测项给出下一步建议（面向普通用户，不出现术语）。</summary>
    private string SuggestionFor(CheckItem item) => item.Key switch
    {
        "driver" => _s.IsEnglish
            ? "Reinstall the driver for your card from the AMD official site."
            : "建议到 AMD 官网下载对应型号的驱动重新安装。",
        "refresh" => _s.IsEnglish
            ? "Raise the refresh rate in Windows display settings and check the cable."
            : "在 Windows 显示设置中调高刷新率，并检查视频连接线。",
        "device" => _s.IsEnglish
            ? "Use One-click fix -> Reinstall driver; it downloads the official installer from AMD and caches it locally."
            : "到“一键修复 → 重装驱动”，程序会从 AMD 官网下载官方驱动并缓存到本地，校验后安装。",
        "tdr" => _s.IsEnglish
            ? "Lock WU driver updates in One-click fix to keep the current stable driver."
            : "建议在“一键修复”页锁定 WU 驱动更新，保持当前稳定驱动。",
        "dump" => _s.IsEnglish
            ? "Recent blue screens found; export the diagnostics package for feedback."
            : "近期发生过蓝屏，可导出诊断包反馈给维护者分析。",
        "wu" => _s.IsEnglish
            ? "Optional: lock WU driver updates in One-click fix."
            : "可选：在“一键修复”页锁定 WU 自动更新驱动，防止驱动被偷偷换掉。",
        "arch" => _s.IsEnglish
            ? "Keep the current stable driver version; avoid chasing new releases."
            : "老架构显卡，建议保持当前稳定驱动版本，不追新。",
        _ => string.Empty
    };

    /// <summary>崩溃历史：崩溃记录 + 版本统计，底部一键打包日志（诊断包）。</summary>
    private void BuildHistory()
    {
        _historyGrid.Columns.Add("time", _s.IsEnglish ? "Time" : "时间");
        _historyGrid.Columns.Add("version", _s.IsEnglish ? "Driver" : "驱动版本");
        _historyGrid.Columns.Add("event", _s.IsEnglish ? "Event" : "事件");

        var btnExport = new Button
        {
            Text = _s.IsEnglish ? "Export diagnostics (zip logs)" : "打包日志 · 导出诊断包",
            Dock = DockStyle.Bottom,
            Height = 38,
            FlatStyle = FlatStyle.Flat
        };
        btnExport.Click += (_, _) =>
        {
            var (ok, msg) = _exporter.ExportToDesktop();
            MessageBox.Show(msg, _s.IsEnglish ? "Diagnostic package" : "诊断包",
                MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Error);
        };

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 68));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 32));
        layout.Controls.Add(_historyGrid, 0, 0);
        layout.Controls.Add(_statsBox, 0, 1);
        _pageHistory.Controls.Add(layout);
        _pageHistory.Controls.Add(btnExport);
    }

    /// <summary>一键修复：每个修复项独立一行、独立执行按钮，不再多选。</summary>
    private void BuildFix()
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 12, ColumnCount = 1, Padding = new Padding(4) };
        for (var i = 0; i < 11; i++) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        Control FixRow(string title, string buttonText, Action run)
        {
            var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
            var lbl = new Label { Text = title, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
            var btn = new Button { Text = buttonText, Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat };
            btn.Click += (_, _) => run();
            row.Controls.Add(lbl, 0, 0);
            row.Controls.Add(btn, 1, 0);
            return row;
        }

        var rowLock = FixRow(
            _s.IsEnglish ? "Lock driver - block WU auto update (recommended)" : "锁定驱动 · 禁止 WU 自动更新（推荐）",
            _s.IsEnglish ? "Run" : "执行", RunWuLock);
        var rowDdu = FixRow(
            _s.IsEnglish ? "DDU cleanup guide (recommended)" : "DDU 清理引导（推荐）",
            _s.IsEnglish ? "View" : "查看", ShowDduGuide);
        var rowRollback = FixRow(
            _s.IsEnglish ? "Rollback WU lock" : "回滚 WU 锁定",
            _s.IsEnglish ? "Run" : "执行", RunWuRollback);

        // 一键下载修复：从 AMD 官方直链下载到本机缓存，校验后安装；发布包不带驱动
        var rowInstallDriver = FixRow(
            _s.IsEnglish ? "Download & reinstall driver from AMD official (fix silent driver failure)" : "重装驱动 · 从 AMD 官网下载官方驱动（修复无声掉驱动）",
            _s.IsEnglish ? "Download" : "下载安装", RunInstallDriver);
        var rowOfficial = FixRow(
            _s.IsEnglish ? "Open AMD official driver page (manual fallback)" : "打开 AMD 官网驱动页（手动兜底）",
            _s.IsEnglish ? "Open" : "打开", RunOpenOfficialDriver);
        var rowDriverFolder = FixRow(
            _s.IsEnglish ? "Open local driver cache folder" : "打开本机驱动缓存目录",
            _s.IsEnglish ? "Open" : "打开", RunOpenDriverFolder);

        var rowManualBackup = FixRow(
            _s.IsEnglish ? "Back up current WU setting now (restore point, no admin needed)" : "手动备份当前 WU 设置（建立回滚点，无需管理员）",
            _s.IsEnglish ? "Back up" : "立即备份", RunManualBackup);
        var rowEnableAutoRepair = FixRow(
            _s.IsEnglish ? "Enable auto repair - silent fix for silent driver failure (one-time UAC)" : "启用自动防复发 · 无声掉驱动时静默修复（一次 UAC）",
            _s.IsEnglish ? "Enable" : "启用", RunEnableAutoRepair);
        var rowDisableAutoRepair = FixRow(
            _s.IsEnglish ? "Disable auto repair (remove scheduled task)" : "关闭自动防复发（删除计划任务）",
            _s.IsEnglish ? "Disable" : "关闭", RunDisableAutoRepair);

        var btnBackup = new Button { Text = _s.IsEnglish ? "View backups" : "查看备份", Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat };
        btnBackup.Click += (_, _) => ShowBackups();

        var note = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            Dock = DockStyle.Fill,
            Text = _s.IsEnglish
                ? "Each fix runs separately. If admin rights are needed, a UAC prompt appears automatically.\nAll changes are backed up first and can be rolled back anytime.\nDriver is downloaded from AMD official site into a local cache (verified by SHA256); the release package does NOT bundle it.\nAuto repair installs a hidden high-privilege task: it only checks device errors and refresh rate, then uses the cached driver. Disable it to remove the task.\nDriver versions are informational only, no forced recommendation."
                : "每个修复项单独执行，互不影响。\n需要管理员权限时会自动弹出 UAC 授权，修改前自动备份，可随时回滚。\n驱动从 AMD 官网直链下载到本机缓存并通过 SHA256 校验，发布包不含驱动；下载一次后可反复使用。\n自动防复发会安装一个隐藏的高权限计划任务：只看设备错误码和刷新率，异常时用缓存驱动静默修复；点“关闭”即可删除任务。\n驱动版本仅作信息提示，不强制指定。"
        };

        layout.Controls.Add(rowLock, 0, 0);
        layout.Controls.Add(rowDdu, 0, 1);
        layout.Controls.Add(rowRollback, 0, 2);
        layout.Controls.Add(rowInstallDriver, 0, 3);
        layout.Controls.Add(rowOfficial, 0, 4);
        layout.Controls.Add(rowDriverFolder, 0, 5);
        layout.Controls.Add(rowManualBackup, 0, 6);
        layout.Controls.Add(rowEnableAutoRepair, 0, 7);
        layout.Controls.Add(rowDisableAutoRepair, 0, 8);
        layout.Controls.Add(btnBackup, 0, 9);
        layout.Controls.Add(note, 0, 11);
        _pageFix.Controls.Add(layout);
    }

    private void BuildSettings()
    {
        var box = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            Dock = DockStyle.Fill,
            Text =
                (_s.IsEnglish ? "Current configuration (edit appsettings.json then restart):" : "当前配置（修改 appsettings.json 后重启生效）：") + Environment.NewLine +
                Environment.NewLine +
                $"  Language / 语言: {_config.Language}" + Environment.NewLine +
                $"  MinRefreshRate / 最低刷新率: {_config.MinRefreshRate} Hz" + Environment.NewLine +
                $"  TdrScanDays / TDR 扫描天数: {_config.TdrScanDays}" + Environment.NewLine +
                $"  EnableNotification / 通知: {_config.EnableNotification}" + Environment.NewLine +
                $"  LaunchAtStartup / 开机自启: {_config.LaunchAtStartup}" + Environment.NewLine +
                Environment.NewLine +
                (_s.IsEnglish ? "Rules file / 规则文件: " : "规则文件: ") + _config.RulesFileName
        };
        var btnOpen = new Button
        {
            Text = _s.IsEnglish ? "Open program folder" : "打开程序目录",
            Dock = DockStyle.Bottom,
            Height = 36,
            FlatStyle = FlatStyle.Flat
        };
        btnOpen.Click += (_, _) =>
        {
            try { Process.Start("explorer.exe", AppContext.BaseDirectory); }
            catch { /* 忽略 */ }
        };
        _pageSettings.Controls.Add(box);
        _pageSettings.Controls.Add(btnOpen);
    }

    private Label LabelOf(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = Color.FromArgb(110, 116, 124)
    };

    /// <summary>检测在 MTA 线程池执行，避免 STA UI 线程的 WMI 死锁（与 TrayApp 同理）。</summary>
    private async void LoadData()
    {
        var report = await Task.Run(() => _checker.Check());
        _statusLabel.Text = report.Verdict switch
        {
            "正常" => _s.IsEnglish ? "Normal" : "正常",
            "关注" => _s.IsEnglish ? "Attention" : "关注",
            _ => _s.IsEnglish ? "Abnormal" : "异常"
        };
        _statusLabel.ForeColor = report.Verdict switch
        {
            "正常" => Color.FromArgb(46, 160, 67),
            "关注" => Color.FromArgb(214, 158, 24),
            _ => Color.FromArgb(207, 34, 46)
        };
        _scoreLabel.Text = $"{report.HealthScore}/100";
        var gpu = report.Gpu;
        _gpuLabel.Text = gpu is null
            ? (_s.IsEnglish ? "Not detected" : "未检测到")
            : $"{gpu.Name}  ·  {gpu.DriverVersion}  ·  {gpu.RefreshRate}Hz";

        _report = null;
        _overviewGrid.Rows.Clear();
        foreach (var item in report.Items)
        {
            var idx = _overviewGrid.Rows.Add(item.DisplayName, _s.StatusText(item.Status), item.Detail);
            if (!string.IsNullOrEmpty(item.Tip))
                _overviewGrid.Rows[idx].Cells[0].ToolTipText = item.Tip;
        }
        _report = report;
        // 默认选中第一行，右侧详情框同步显示
        if (_overviewGrid.Rows.Count > 0)
            _overviewGrid.Rows[0].Selected = true;
        else
            UpdateDetailBox();

        Text = $"{(_s.IsEnglish ? "AMD Driver Guard" : "AMD 驱动守护")} - {report.Verdict} ({report.HealthScore}/100)";
    }

    private void LoadHistory()
    {
        _historyGrid.Rows.Clear();
        foreach (var c in _store.Query())
            _historyGrid.Rows.Add(c.EventTime.ToString("MM-dd HH:mm"), c.DriverVersion, c.EventId);

        var stats = _store.GetVersionStats();
        _statsBox.Text = stats.Count == 0
            ? (_s.IsEnglish ? "No crash records yet." : "暂无崩溃记录。")
            : string.Join(Environment.NewLine,
                stats.Select(v => $"{v.DriverVersion} : {v.CrashCount} " +
                    (_s.IsEnglish ? "crashes" : "次") +
                    $" ({v.FirstSeen:yyyy-MM-dd} ~ {v.LastSeen:yyyy-MM-dd})"));
    }

    private void RunWuLock() => RunElevatedFix(
        () => _wuLock.Lock(),
        "--lock-wu-driver",
        _s.IsEnglish ? "Lock WU driver" : "锁定 WU 驱动");

    private void RunWuRollback() => RunElevatedFix(
        () => _wuLock.Rollback(),
        "--rollback-wu-driver",
        _s.IsEnglish ? "Rollback WU lock" : "回滚 WU 锁定");

    /// <summary>需要管理员的修复项统一入口：已是管理员直接执行；
    /// 否则弹确认后通过 UAC 提权重启执行（提权实例完成后弹结果窗）。</summary>
    private void RunElevatedFix(Func<(bool ok, string msg)> action, string subCommand, string title)
    {
        if (WuDriverLock.IsAdministrator())
        {
            var (ok, msg) = action();
            MessageBox.Show(msg, _s.IsEnglish ? "Fix result" : "修复结果",
                MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            LoadData();
            return;
        }

        var confirm = MessageBox.Show(
            _s.IsEnglish
                ? "This action requires administrator rights.\nContinue with UAC elevation? A backup is created automatically before any change."
                : "此操作需要管理员权限，是否通过 UAC 授权执行？\n\n执行修改前会自动建立备份（成功后可在“查看备份”中确认）。",
            title, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (confirm != DialogResult.Yes) return;

        try
        {
            var exe = Environment.ProcessPath ?? Application.ExecutablePath;
            // runas 触发 UAC；提权实例执行完自动弹结果窗。回到概览页即可刷新状态。
            // CreateNoWindow + WindowStyle.Hidden：避免提权子进程闪黑框
            Process.Start(new ProcessStartInfo(exe, subCommand)
            {
                Verb = "runas",
                UseShellExecute = true,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(_s.IsEnglish ? "Cancelled. No changes were made." : "已取消授权，未做任何修改。",
                title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void ShowDduGuide()
    {
        MessageBox.Show(string.Join(Environment.NewLine, FixGuidance.DduSteps),
            _s.IsEnglish ? "DDU cleanup guide" : "DDU 清理引导",
            MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    /// <summary>一键下载安装：缓存命中直接用，否则从 AMD 官网下载并校验，再提权安装。</summary>
    private async void RunInstallDriver()
    {
        var cachedReady = File.Exists(DriverInstaller.CachedInstallerPath)
            && await DriverInstaller.VerifySha256Async(DriverInstaller.CachedInstallerPath);
        var legacyReady = DriverInstaller.FindBundledInstaller() is not null;

        if (!cachedReady && !legacyReady)
        {
            var needDownload = MessageBox.Show(
                _s.IsEnglish
                    ? "No cached driver found. Download the official AMD RX 580 driver (about 700 MB) now?\nIt will be cached at: " + DriverInstaller.DriverCacheDirectory + "\n\nDownloaded once, reused afterwards."
                    : "本机还没有缓存的驱动。现在从 AMD 官网下载官方 RX 580 驱动（约 700 MB）吗？\n下载后缓存在：" + DriverInstaller.DriverCacheDirectory + "\n\n只下载一次，以后直接复用。",
                _s.IsEnglish ? "Download driver" : "下载驱动",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
            if (needDownload != DialogResult.OK) return;
        }

        using var downloadDialog = new DriverDownloadDialog(_s.IsEnglish);
        if (!cachedReady && !legacyReady) downloadDialog.Show(this);
        var progress = new Progress<DriverDownloadProgress>(p => downloadDialog.Report(p));

        string installer;
        try
        {
            installer = await DriverInstaller.EnsureCachedInstallerAsync(progress);
        }
        catch (Exception ex)
        {
            downloadDialog.Hide();
            var fallback = MessageBox.Show(
                (_s.IsEnglish ? "Download failed: " : "下载失败：") + ex.Message + Environment.NewLine + Environment.NewLine +
                (_s.IsEnglish ? "Open the AMD official page to download manually?" : "是否打开 AMD 官网手动下载？"),
                _s.IsEnglish ? "Download failed" : "下载失败",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (fallback == DialogResult.Yes) RunOpenOfficialDriver();
            return;
        }
        downloadDialog.Hide();

        var confirm = MessageBox.Show(
            _s.IsEnglish
                ? "Install driver from:\n" + installer + "\n\nThe installer will be launched with administrator rights. Finish the wizard, then reboot and re-run the check."
                : "将使用驱动安装器：\n" + installer + "\n\n安装器会以管理员权限启动。请在向导中完成安装，之后重启电脑并重新自检。",
            _s.IsEnglish ? "Reinstall driver" : "重装驱动",
            MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
        if (confirm != DialogResult.OK) return;

        var (ok, msg) = DriverInstaller.InstallFromLocal(installer);
        MessageBox.Show(msg, _s.IsEnglish ? "Install driver" : "安装驱动",
            MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    /// <summary>打开本机驱动缓存目录，方便用户查看已下载的安装器。</summary>
    private void RunOpenDriverFolder()
    {
        var (ok, msg) = DriverInstaller.OpenDriverCacheFolder();
        MessageBox.Show(msg, _s.IsEnglish ? "Local driver cache" : "本机驱动缓存",
            MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    /// <summary>下载进度对话框：非模态显示百分比与已下载大小，不阻塞 UI。</summary>
    private sealed class DriverDownloadDialog : Form
    {
        private readonly ProgressBar _bar = new() { Dock = DockStyle.Top, Height = 26, Maximum = 100 };
        private readonly Label _label = new()
        {
            Dock = DockStyle.Top, Height = 46, TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(8, 0, 8, 0)
        };
        private readonly bool _english;

        public DriverDownloadDialog(bool english)
        {
            _english = english;
            Text = english ? "Downloading AMD driver..." : "正在下载 AMD 官方驱动...";
            Width = 480;
            Height = 148;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            _label.Text = english ? "Connecting to AMD official site..." : "正在连接 AMD 官网...";
            Controls.Add(_bar);    // 下方的 top-dock
            Controls.Add(_label);  // 后加的显示在上方
        }

        public void Report(DriverDownloadProgress p)
        {
            _bar.Value = (int)Math.Round(p.Percent);
            var size = p.TotalBytes.HasValue
                ? $"{p.BytesReceived / 1048576.0:F0} / {p.TotalBytes.Value / 1048576.0:F0} MB"
                : $"{p.BytesReceived / 1048576.0:F0} MB";
            _label.Text = (_english
                ? "Downloading from AMD official site (resume supported): "
                : "正在从 AMD 官网下载（支持断点续传）：") + size;
        }
    }

    /// <summary>手动兜底：打开 AMD 官方驱动页。</summary>
    private void RunOpenOfficialDriver()
    {
        var (ok, msg) = AmdDriverGuard.Fix.DriverInstaller.OpenOfficialDownload();
        MessageBox.Show(msg, _s.IsEnglish ? "Official driver" : "官网驱动",
            MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    /// <summary>启用自动防复发：一次 UAC 安装高权限计划任务，之后无声掉驱动自动下载/用缓存修复。</summary>
    private void RunEnableAutoRepair() => RunElevatedFix(
        () => AutoRepair.InstallTask(Environment.ProcessPath ?? Application.ExecutablePath),
        "--install-autorepair",
        _s.IsEnglish ? "Enable auto repair" : "启用自动防复发");

    private void RunDisableAutoRepair() => RunElevatedFix(
        () => AutoRepair.UninstallTask(),
        "--uninstall-autorepair",
        _s.IsEnglish ? "Disable auto repair" : "关闭自动防复发");

    /// <summary>手动备份当前 WU 设置为回滚点（只读注册表，无需管理员）。</summary>
    private void RunManualBackup()
    {
        var (ok, msg) = _wuLock.Snapshot();
        MessageBox.Show(msg, _s.IsEnglish ? "Backup" : "备份结果",
            MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    private void ShowBackups()
    {
        var backups = new BackupManager(AppDataRoot).Load();
        var text = backups.Count == 0
            ? (_s.IsEnglish ? "No backups yet." : "暂无备份记录。")
            : string.Join(Environment.NewLine, backups.Select(b =>
                $"{b.CreatedAt:yyyy-MM-dd HH:mm}  {b.OperationId}  {b.RegistryPath}"));
        MessageBox.Show(text, _s.IsEnglish ? "Backups" : "备份记录", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private static string AppDataRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AMD-Driver-Guard");
}
