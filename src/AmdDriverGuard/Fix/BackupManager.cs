using System.Text.Json;

namespace AmdDriverGuard.Fix;

/// <summary>一条操作备份记录（任务 6.1）。</summary>
public sealed record BackupEntry
{
    public string OperationId { get; init; } = string.Empty;
    public string RegistryPath { get; init; } = string.Empty;
    public string ValueName { get; init; } = string.Empty;
    /// <summary>注册表原值。用强类型 int? 而非 object：object 经 JSON 往返会变成
    /// JsonElement，写回 Registry.SetValue(...DWord) 时报"值类型不匹配"。</summary>
    public int? OriginalValue { get; init; }
    public DateTime CreatedAt { get; init; }
}

/// <summary>
/// 操作前备份管理（任务 6.1/6.3）：系统级修改前保存原值，
/// 回滚时读取备份恢复，并校验当前基线是否与备份一致。
/// </summary>
public sealed class BackupManager
{
    private readonly string _filePath;

    public BackupManager(string baseDir)
    {
        _filePath = Path.Combine(baseDir, "backups.json");
    }

    public IReadOnlyList<BackupEntry> Load()
    {
        if (!File.Exists(_filePath)) return Array.Empty<BackupEntry>();
        try
        {
            return JsonSerializer.Deserialize<List<BackupEntry>>(File.ReadAllText(_filePath),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? new List<BackupEntry>();
        }
        catch (Exception)
        {
            return Array.Empty<BackupEntry>();
        }
    }

    public void Save(IReadOnlyList<BackupEntry> entries)
    {
        var json = JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(_filePath, json);
    }

    public void Add(BackupEntry entry)
    {
        var entries = Load().ToList();
        entries.Add(entry);
        Save(entries);
    }

    /// <summary>同 OperationId 只保留一条：手动备份/重新备份时覆盖旧快照。</summary>
    public void Upsert(BackupEntry entry)
    {
        var entries = Load().Where(e => e.OperationId != entry.OperationId).ToList();
        entries.Add(entry);
        Save(entries);
    }

    public BackupEntry? Find(string operationId)
        => Load().FirstOrDefault(e => e.OperationId == operationId);

    public void Remove(string operationId)
    {
        var entries = Load().Where(e => e.OperationId != operationId).ToList();
        Save(entries);
    }
}
