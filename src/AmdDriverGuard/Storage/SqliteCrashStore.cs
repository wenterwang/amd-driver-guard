using Microsoft.Data.Sqlite;

namespace AmdDriverGuard.Storage;

/// <summary>
/// 基于 SQLite 的崩溃历史存储（任务 5.1-5.4）。
/// 纯本地文件，无任何网络行为（任务 5.5）。
/// </summary>
public sealed class SqliteCrashStore : ICrashStore, IDisposable
{
    private readonly string _connectionString;

    public SqliteCrashStore(string dbPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            // 关闭连接池：按需开关连接，关闭时立即释放文件句柄（Windows 上可删除/移动数据库文件）
            Pooling = false
        }.ToString();
        Initialize();
    }

    private void Initialize()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS Crashes (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                EventTime TEXT NOT NULL,
                EventId INTEGER NOT NULL,
                DriverName TEXT NOT NULL DEFAULT '',
                DriverVersion TEXT NOT NULL DEFAULT '',
                Message TEXT NOT NULL DEFAULT ''
            );
            CREATE INDEX IF NOT EXISTS IX_Crashes_EventTime ON Crashes(EventTime);
            CREATE INDEX IF NOT EXISTS IX_Crashes_DriverVersion ON Crashes(DriverVersion);
            """;
        cmd.ExecuteNonQuery();
    }

    public void Add(CrashRecord record)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Crashes (EventTime, EventId, DriverName, DriverVersion, Message)
            VALUES ($time, $eid, $name, $ver, $msg)
            """;
        cmd.Parameters.AddWithValue("$time", record.EventTime.ToString("yyyy-MM-dd HH:mm:ss"));
        cmd.Parameters.AddWithValue("$eid", record.EventId);
        cmd.Parameters.AddWithValue("$name", record.DriverName);
        cmd.Parameters.AddWithValue("$ver", record.DriverVersion);
        cmd.Parameters.AddWithValue("$msg", record.Message);
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<CrashRecord> Query(DateTime? from = null, DateTime? to = null, string? driverVersion = null)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        var sql = "SELECT Id, EventTime, EventId, DriverName, DriverVersion, Message FROM Crashes WHERE 1=1";
        if (from.HasValue)
        {
            sql += " AND EventTime >= $from";
            cmd.Parameters.AddWithValue("$from", from.Value.ToString("yyyy-MM-dd HH:mm:ss"));
        }
        if (to.HasValue)
        {
            sql += " AND EventTime <= $to";
            cmd.Parameters.AddWithValue("$to", to.Value.ToString("yyyy-MM-dd HH:mm:ss"));
        }
        if (!string.IsNullOrWhiteSpace(driverVersion))
        {
            sql += " AND DriverVersion = $ver";
            cmd.Parameters.AddWithValue("$ver", driverVersion);
        }
        sql += " ORDER BY EventTime DESC";
        cmd.CommandText = sql;

        var result = new List<CrashRecord>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            result.Add(new CrashRecord
            {
                Id = reader.GetInt64(0),
                EventTime = DateTime.TryParse(reader.GetString(1), out var t) ? t : DateTime.MinValue,
                EventId = reader.GetInt32(2),
                DriverName = reader.GetString(3),
                DriverVersion = reader.GetString(4),
                Message = reader.GetString(5)
            });
        }
        return result;
    }

    public IReadOnlyList<VersionStat> GetVersionStats()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT DriverVersion, COUNT(*), MIN(EventTime), MAX(EventTime)
            FROM Crashes
            GROUP BY DriverVersion
            ORDER BY COUNT(*) DESC
            """;
        var result = new List<VersionStat>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            result.Add(new VersionStat
            {
                DriverVersion = reader.GetString(0),
                CrashCount = reader.GetInt32(1),
                FirstSeen = DateTime.TryParse(reader.GetString(2), out var f) ? f : DateTime.MinValue,
                LastSeen = DateTime.TryParse(reader.GetString(3), out var l) ? l : DateTime.MinValue
            });
        }
        return result;
    }

    public int PurgeOlderThan(DateTime cutoff)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Crashes WHERE EventTime < $cutoff";
        cmd.Parameters.AddWithValue("$cutoff", cutoff.ToString("yyyy-MM-dd HH:mm:ss"));
        return cmd.ExecuteNonQuery();
    }

    public void Clear()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Crashes";
        cmd.ExecuteNonQuery();
    }

    public void Dispose()
    {
        // SqliteConnection 按需打开关闭，无需持有长连接
    }
}
