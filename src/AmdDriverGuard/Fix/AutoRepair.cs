using System.Diagnostics;
using System.Security;
using System.Text;
using System.Text.Json;
using AmdDriverGuard.Config;
using AmdDriverGuard.Detection;
using AmdDriverGuard.Logging;

namespace AmdDriverGuard.Fix;

/// <summary>
/// 防复发闭环：高权限计划任务每小时检查“无声掉驱动”特征，异常时用官方驱动静默重装。
/// 驱动优先取本机缓存，缓存没有再从 AMD 官方直链下载并校验，发布包不附带驱动。
/// 只在设备错误码或刷新率丢失时触发；不追驱动版本，不自动改用户主动升级的版本。
/// </summary>
public static class AutoRepair
{
    public const string TaskName = @"AMD-Driver-Guard-AutoRepair";
    public const string MutexName = @"Local\AMD-Driver-Guard-AutoRepair";
    private const string StateFileName = "autorepair-state.json";
    private const int MaxAttemptsPerDay = 3;

    private sealed class State
    {
        public string LastAttemptDate { get; set; } = string.Empty;
        public int AttemptsToday { get; set; }
        public bool PendingVerify { get; set; }
        public DateTime? LastAttempt { get; set; }
    }

    /// <summary>纯判定，便于单测：设备异常、无 AMD 显卡、刷新率丢失任一成立即需要修复。</summary>
    public static (bool needsRepair, string reason) NeedsRepair(
        bool deviceOk, string deviceDetail, bool amdPresent, int refreshRate, int minRefreshRate)
    {
        if (!deviceOk) return (true, deviceDetail);
        if (!amdPresent) return (true, "未检测到 AMD 显卡");
        if (refreshRate < minRefreshRate) return (true, $"刷新率 {refreshRate}Hz < {minRefreshRate}Hz");
        return (false, "设备与刷新率正常");
    }

    /// <summary>真实系统判定。放到线程池执行，避免 STA 线程上的 WMI 死锁。</summary>
    private static (bool needsRepair, string reason) Evaluate(AppConfig config)
    {
        var probe = new WindowsSystemProbe();
        var (deviceOk, deviceDetail) = probe.CheckDeviceStatus();
        var gpu = new WmiGpuInfoProvider().GetAllGpus().FirstOrDefault(g => g.IsAmd);
        return NeedsRepair(deviceOk, deviceDetail, gpu is not null,
            gpu?.RefreshRate ?? 0, config.MinRefreshRate);
    }

    /// <summary>安装/更新高权限计划任务：登录时 + 每小时各触发一次，隐藏运行。</summary>
    public static (bool ok, string message) InstallTask(string exePath)
    {
        if (!WuDriverLock.IsAdministrator())
            return (false, "需要管理员权限，请通过面板的 UAC 授权入口启用");

        try
        {
            var user = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
            var now = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
            var command = SecurityElement.Escape($"\"{exePath}\"");
            var userId = SecurityElement.Escape(user);
            var xml = $"""
                <?xml version="1.0" encoding="UTF-16"?>
                <Task version="1.4" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
                  <RegistrationInfo>
                    <Description>AMD Driver Guard 自动防复发：检测无声掉驱动并用 AMD 官方驱动修复</Description>
                  </RegistrationInfo>
                  <Triggers>
                    <LogonTrigger><Enabled>true</Enabled></LogonTrigger>
                    <TimeTrigger>
                      <StartBoundary>{now}</StartBoundary>
                      <Enabled>true</Enabled>
                      <Repetition><Interval>PT1H</Interval><StopAtDurationEnd>false</StopAtDurationEnd></Repetition>
                    </TimeTrigger>
                  </Triggers>
                  <Principals>
                    <Principal id="Author">
                      <UserId>{userId}</UserId>
                      <LogonType>InteractiveToken</LogonType>
                      <RunLevel>HighestAvailable</RunLevel>
                    </Principal>
                  </Principals>
                  <Settings>
                    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                    <AllowHardTerminate>true</AllowHardTerminate>
                    <StartWhenAvailable>true</StartWhenAvailable>
                    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                    <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>
                    <Enabled>true</Enabled>
                    <Hidden>true</Hidden>
                    <RunOnlyIfIdle>false</RunOnlyIfIdle>
                    <WakeToRun>false</WakeToRun>
                    <ExecutionTimeLimit>PT2H</ExecutionTimeLimit>
                    <Priority>7</Priority>
                  </Settings>
                  <Actions Context="Author">
                    <Exec>
                      <Command>{command}</Command>
                      <Arguments>--auto-repair</Arguments>
                    </Exec>
                  </Actions>
                </Task>
                """;

            var xmlPath = Path.Combine(Path.GetTempPath(), "amd-driver-guard-autorepair.xml");
            File.WriteAllText(xmlPath, xml, Encoding.Unicode);
            var result = RunProcess("schtasks.exe", $"/Create /TN \"{TaskName}\" /XML \"{xmlPath}\" /F", null, 60000);
            TryDelete(xmlPath);
            return result.exitCode == 0
                ? (true, "已启用自动防复发：登录后及每小时静默检查，异常时用 AMD 官方驱动修复（缓存优先）")
                : (false, $"启用失败：{Trim(result.output)}");
        }
        catch (Exception ex)
        {
            return (false, $"启用失败：{ex.Message}");
        }
    }

    public static (bool ok, string message) UninstallTask()
    {
        if (!WuDriverLock.IsAdministrator())
            return (false, "需要管理员权限，请通过面板的 UAC 授权入口关闭");

        var result = RunProcess("schtasks.exe", $"/Delete /TN \"{TaskName}\" /F", null, 60000);
        return result.exitCode == 0
            ? (true, "已关闭自动防复发（计划任务已删除，已下载的驱动缓存保留）")
            : (false, $"关闭失败：{Trim(result.output)}");
    }

    public static bool IsTaskInstalled()
    {
        var result = RunProcess("schtasks.exe", $"/Query /TN \"{TaskName}\"", null, 30000);
        return result.exitCode == 0;
    }

    /// <summary>计划任务入口：检查 → 修复 → 写待复检标记；下一轮验证后清标记。</summary>
    public static int Run(string dataDir, AppConfig config, RuntimeLogger logger)
    {
        using var mutex = new Mutex(true, MutexName, out var createdNew);
        if (!createdNew)
        {
            logger.Info("自动防复发", "已有实例在运行，跳过本轮");
            return 0;
        }

        var state = LoadState(dataDir);
        var (needsRepair, reason) = Task.Run(() => Evaluate(config)).GetAwaiter().GetResult();

        if (state.PendingVerify)
        {
            if (!needsRepair)
            {
                state.PendingVerify = false;
                SaveState(dataDir, state);
                logger.Info("自动防复发", "复检通过，设备与刷新率已恢复");
                return 0;
            }
            logger.Warn("自动防复发", $"复检仍异常：{reason}");
        }

        if (!needsRepair)
        {
            logger.Info("自动防复发", "本轮正常，无需修复");
            return 0;
        }

        var today = DateTime.Now.ToString("yyyy-MM-dd");
        if (state.LastAttemptDate != today)
        {
            state.LastAttemptDate = today;
            state.AttemptsToday = 0;
        }
        if (state.AttemptsToday >= MaxAttemptsPerDay)
        {
            logger.Warn("自动防复发", $"今日已尝试 {MaxAttemptsPerDay} 次仍异常，停止自动重装以免反复重启");
            return 0;
        }

        string installer;
        try
        {
            installer = DriverInstaller.EnsureCachedInstallerAsync().GetAwaiter().GetResult();
            logger.Info("自动防复发", $"安装器就绪：{installer}");
        }
        catch (Exception ex)
        {
            logger.Error("自动防复发", $"获取 AMD 官方驱动失败：{ex.Message}；请检查网络或手动到官网下载");
            return 1;
        }

        state.AttemptsToday++;
        state.LastAttempt = DateTime.Now;
        state.PendingVerify = true;
        SaveState(dataDir, state);

        logger.Warn("自动防复发", $"触发修复：{reason}；安装器：{installer}");
        var silentOk = TrySilentInstall(installer, dataDir, logger);
        if (!silentOk)
        {
            logger.Warn("自动防复发", "静默安装失败，回退到已提权的可见安装向导");
            var (ok, msg) = DriverInstaller.InstallFromLocal(installer);
            logger.Info("自动防复发", $"可见安装向导启动：{ok} {msg}");
        }
        return 0;
    }

    /// <summary>
    /// 尝试 AMD 官方静默安装：先 -extract 解包，再 Setup.exe -INSTALL -LOG。
    /// 任一步失败即返回 false，由调用方回退可见向导。
    /// </summary>
    private static bool TrySilentInstall(string installer, string dataDir, RuntimeLogger logger)
    {
        var driverDir = Path.GetDirectoryName(installer) ?? DriverInstaller.DriverCacheDirectory;
        var extractRoot = Path.Combine(driverDir, "extracted");
        Directory.CreateDirectory(extractRoot);
        var started = DateTime.Now.AddMinutes(-2);

        var extract = RunProcess(installer, "-extract", driverDir, 300000);
        if (extract.exitCode != 0 && !Directory.Exists(Path.Combine(driverDir, "Packages")))
        {
            logger.Warn("自动防复发", $"静默解包失败：{Trim(extract.output)}");
            return false;
        }

        var candidates = Directory.EnumerateFiles(extractRoot, "Setup.exe", SearchOption.AllDirectories);
        if (Directory.Exists(@"C:\AMD"))
            candidates = candidates.Concat(Directory.EnumerateFiles(@"C:\AMD", "Setup.exe", SearchOption.AllDirectories));

        var setup = candidates
            .Where(f => File.GetLastWriteTime(f) >= started)
            .OrderByDescending(File.GetLastWriteTime)
            .FirstOrDefault();
        if (setup is null)
        {
            logger.Warn("自动防复发", "解包后未找到 Setup.exe");
            return false;
        }

        var logPath = Path.Combine(dataDir, "logs", $"amd-install-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        var install = RunProcess(setup, $"-INSTALL -LOG \"{logPath}\"",
            Path.GetDirectoryName(setup), 600000);
        if (install.exitCode != 0)
        {
            logger.Warn("自动防复发", $"静默安装失败：{Trim(install.output)}");
            return false;
        }

        logger.Info("自动防复发", $"静默安装完成，日志：{logPath}");
        return true;
    }

    private static (int exitCode, string output) RunProcess(
        string file, string arguments, string? workingDirectory, int timeoutMs)
    {
        try
        {
            var psi = new ProcessStartInfo(file, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            if (!string.IsNullOrWhiteSpace(workingDirectory)) psi.WorkingDirectory = workingDirectory;
            using var process = Process.Start(psi);
            if (process is null) return (-1, "进程未启动");
            var outTask = process.StandardOutput.ReadToEndAsync();
            var errTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeoutMs))
            {
                try { process.Kill(); } catch { /* 忽略 */ }
                return (-2, "执行超时");
            }
            var output = (outTask.GetAwaiter().GetResult() + Environment.NewLine +
                          errTask.GetAwaiter().GetResult()).Trim();
            return (process.ExitCode, output);
        }
        catch (Exception ex)
        {
            return (-3, ex.Message);
        }
    }

    private static State LoadState(string dataDir)
    {
        var path = Path.Combine(dataDir, StateFileName);
        try
        {
            if (!File.Exists(path)) return new State();
            return JsonSerializer.Deserialize<State>(File.ReadAllText(path)) ?? new State();
        }
        catch { return new State(); }
    }

    private static void SaveState(string dataDir, State state)
    {
        try
        {
            Directory.CreateDirectory(dataDir);
            File.WriteAllText(Path.Combine(dataDir, StateFileName), JsonSerializer.Serialize(state));
        }
        catch { /* 状态写失败不应影响主流程 */ }
    }

    private static string Trim(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "无输出";
        return text.Length > 300 ? text[..300] : text;
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* 忽略 */ }
    }
}
