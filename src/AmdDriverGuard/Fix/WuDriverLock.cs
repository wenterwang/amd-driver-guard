using AmdDriverGuard.Detection;
using Microsoft.Win32;

namespace AmdDriverGuard.Fix;

/// <summary>
/// 禁用/恢复 Windows Update 自动推送显卡驱动（任务 6.2/6.3）。
/// 所有修改先备份原值，可回滚；非管理员权限时拒绝修改。
/// </summary>
public sealed class WuDriverLock
{
    private const string KeyPath = @"SOFTWARE\Policies\Microsoft\Windows\DeviceDriverUpdate";
    private const string ValueName = "ExcludeWUDriversInQualityUpdate";
    public const string OperationId = "wu-driver-lock";

    private readonly BackupManager _backups;
    private readonly AuditLogger _audit;

    public WuDriverLock(BackupManager backups, AuditLogger audit)
    {
        _backups = backups;
        _audit = audit;
    }

    /// <summary>手动备份：把当前 WU 驱动设置原值存为回滚点。
    /// 只读注册表，不需要管理员权限。回滚时优先恢复到该快照。</summary>
    public (bool success, string message) Snapshot()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(KeyPath);
            var original = key?.GetValue(ValueName) as int?;
            _backups.Upsert(new BackupEntry
            {
                OperationId = OperationId,
                RegistryPath = $@"HKLM\{KeyPath}",
                ValueName = ValueName,
                OriginalValue = original,
                CreatedAt = DateTime.Now
            });
            var shown = original is null ? "（默认值/未设置）" : original.ToString();
            return (true, $"已备份当前设置：{ValueName} = {shown}");
        }
        catch (Exception ex)
        {
            return (false, $"备份失败: {ex.Message}");
        }
    }

    /// <summary>锁定 WU 驱动更新。返回是否成功。</summary>
    public (bool success, string message) Lock()
    {
        if (!IsAdministrator())
            return (false, "需要管理员权限，请以管理员身份运行");

        try
        {
            using var key = Registry.LocalMachine.CreateSubKey(KeyPath, true);
            var original = key?.GetValue(ValueName) as int?;
            _backups.Add(new BackupEntry
            {
                OperationId = OperationId,
                RegistryPath = $@"HKLM\{KeyPath}",
                ValueName = ValueName,
                OriginalValue = original,
                CreatedAt = DateTime.Now
            });

            key?.SetValue(ValueName, 1, RegistryValueKind.DWord);
            _audit.Log("lock-wu-driver", "ExcludeWUDriversInQualityUpdate=1", true);
            return (true, "已禁用 WU 自动更新显卡驱动");
        }
        catch (Exception ex)
        {
            _audit.Log("lock-wu-driver", ex.Message, false);
            return (false, $"修改失败: {ex.Message}");
        }
    }

    /// <summary>回滚到修改前的状态。</summary>
    public (bool success, string message) Rollback()
    {
        var backup = _backups.Find(OperationId);
        if (backup is null)
            return (false, "无备份可恢复");

        if (!IsAdministrator())
            return (false, "需要管理员权限，请以管理员身份运行");

        try
        {
            using var key = Registry.LocalMachine.CreateSubKey(KeyPath, true);
            if (backup.OriginalValue is null)
                key?.DeleteValue(ValueName, false);
            else
                key?.SetValue(ValueName, backup.OriginalValue, RegistryValueKind.DWord);

            _backups.Remove(OperationId);
            _audit.Log("rollback-wu-driver", "restored from backup", true);
            return (true, "已恢复原始设置");
        }
        catch (Exception ex)
        {
            _audit.Log("rollback-wu-driver", ex.Message, false);
            return (false, $"回滚失败: {ex.Message}");
        }
    }

    public static bool IsAdministrator()
    {
        try
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            var principal = new System.Security.Principal.WindowsPrincipal(identity);
            return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
