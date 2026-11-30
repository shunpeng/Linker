using Linker.Server.Data;
using Linker.Server.Data.Raft;
using Linker.Server.Services;
using Microsoft.Data.Sqlite;
using SqlSugar;

namespace Linker.Server.Repositories;

/// <summary>集中负责 Raft 本地节点快照在 SQLite 或其他 SQL 数据库中的读写。</summary>
public sealed class RaftRepository
{
    private ISqlSugarClient _db;
    private readonly string _initialDbType;
    private readonly string _initialConnectionString;
    private string _currentDbType;
    private string _currentConnectionString;

    /// <summary>使用配置创建数据库客户端，并确保 SQLite 文件目录存在。</summary>
    public RaftRepository(IConfiguration configuration)
    {
        var dbTypeText = configuration.GetValue<string>("Database:Type") ?? "Sqlite";
        var connectionString = configuration.GetConnectionString("Default") ?? BuildDefaultSqliteConnectionString();

        _initialDbType = dbTypeText;
        _initialConnectionString = connectionString;
        _currentDbType = dbTypeText;
        _currentConnectionString = connectionString;

        if (string.Equals(dbTypeText, "Sqlite", StringComparison.OrdinalIgnoreCase))
        {
            EnsureSqliteDirectory(connectionString);
        }

        _db = CreateClient(dbTypeText, connectionString);
    }

    /// <summary>创建数据库并初始化 Raft 和登录用户表。</summary>
    public async Task EnsureDatabaseReadyAsync(bool seedDefaultUser = true)
    {
        _db.DbMaintenance.CreateDatabase();
        _db.CodeFirst.InitTables<RaftInfoRecord, DefaultUserRecord>();
        if (seedDefaultUser)
        {
            await EnsureUserAsync("admin", "admin123");
        }
    }

    /// <summary>切换到初始化流程选定的数据库连接。</summary>
    public void Reconfigure(string dbTypeText, string connectionString)
    {
        _currentDbType = dbTypeText;
        _currentConnectionString = connectionString;

        if (string.Equals(dbTypeText, "Sqlite", StringComparison.OrdinalIgnoreCase))
        {
            EnsureSqliteDirectory(connectionString);
        }

        _db = CreateClient(dbTypeText, connectionString);
    }

    /// <summary>读取本进程在数据库中的唯一节点快照。</summary>
    public async Task<RaftInfoRecord?> GetLocalAsync()
    {
        var record = await _db.Queryable<RaftInfoRecord>().FirstAsync(x => x.Id == 1);
        return record;
    }

    /// <summary>按用户名读取启用状态的登录用户。</summary>
    public async Task<DefaultUserRecord?> GetUserAsync(string username)
        => await _db.Queryable<DefaultUserRecord>()
            .FirstAsync(x => x.Username == username && x.IsActive);

    /// <summary>插入本进程的 Raft 节点快照。</summary>
    public Task<int> InsertAsync(RaftInfoRecord record)
        => _db.Insertable(record).ExecuteCommandAsync();

    /// <summary>更新本进程的 Raft 节点快照。</summary>
    public Task<int> UpdateAsync(RaftInfoRecord record)
        => _db.Updateable(record).ExecuteCommandAsync();

    /// <summary>新增或更新登录用户，并将密码以 SHA-256 哈希保存。</summary>
    public async Task EnsureUserAsync(string username, string password)
    {
        username = username.Trim();
        if (string.IsNullOrWhiteSpace(username))
        {
            throw new ArgumentException("用户名不能为空", nameof(username));
        }

        var passwordHash = PasswordHasher.HashSha256(password);
        var existing = await _db.Queryable<DefaultUserRecord>()
            .FirstAsync(x => x.Username == username);

        if (existing is null)
        {
            await _db.Insertable(new DefaultUserRecord
            {
                Username = username,
                Password = passwordHash,
                Nickname = "管理员",
                RolesJson = "[\"admin\"]",
                PermissionsJson = "[\"*:*:*\"]",
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow
            }).ExecuteCommandAsync();
            return;
        }

        existing.Password = passwordHash;
        existing.IsActive = true;
        existing.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.Updateable(existing).ExecuteCommandAsync();
    }

    /// <summary>清除当前初始化状态和应用数据，并恢复到程序初始数据库连接。</summary>
    public async Task ResetDatabaseAsync()
    {
        var isSqlite = string.Equals(_currentDbType, "Sqlite", StringComparison.OrdinalIgnoreCase)
            || string.Equals(_currentDbType, "SQLite", StringComparison.OrdinalIgnoreCase);

        if (!isSqlite)
        {
            await _db.Deleteable<RaftInfoRecord>().ExecuteCommandAsync();
            await _db.Deleteable<DefaultUserRecord>().ExecuteCommandAsync();
            await _db.Deleteable<ConfigGroupRecord>().ExecuteCommandAsync();
            await _db.Deleteable<ConfigItemRecord>().ExecuteCommandAsync();
        }

        try
        {
            _db.Ado.Close();
        }
        catch
        {
        }

        if (_db is IDisposable disposableDb)
        {
            disposableDb.Dispose();
        }

        if (isSqlite)
        {
            SqliteConnection.ClearAllPools();

            var builder = new SqliteConnectionStringBuilder(_currentConnectionString);
            var target = builder.DataSource;
            if (!string.IsNullOrWhiteSpace(target))
            {
                var filePath = Path.IsPathRooted(target)
                    ? target
                    : Path.Combine(Directory.GetCurrentDirectory(), target);

                foreach (var sidecarPath in new[] { filePath, filePath + "-wal", filePath + "-shm" })
                {
                    if (!File.Exists(sidecarPath))
                    {
                        continue;
                    }

                    try
                    {
                        File.Delete(sidecarPath);
                    }
                    catch (IOException)
                    {
                        Thread.Sleep(100);
                        SqliteConnection.ClearAllPools();
                        try
                        {
                            File.Delete(sidecarPath);
                        }
                        catch (IOException) when (sidecarPath != filePath)
                        {
                        }
                        catch (IOException)
                        {
                        }
                    }
                }
            }
        }

        Reconfigure(_initialDbType, _initialConnectionString);
        await EnsureDatabaseReadyAsync(seedDefaultUser: false);
    }

    private static ISqlSugarClient CreateClient(string dbTypeText, string connectionString)
    {
        return new SqlSugarClient(new ConnectionConfig
        {
            ConnectionString = connectionString,
            DbType = ParseDbType(dbTypeText),
            IsAutoCloseConnection = true,
            InitKeyType = InitKeyType.Attribute
        });
    }

    private static DbType ParseDbType(string dbTypeText)
    {
        return dbTypeText.Trim() switch
        {
            "MySql" => DbType.MySql,
            "MSSql" or "SqlServer" => DbType.SqlServer,
            "PostgreSQL" => DbType.PostgreSQL,
            "Sqlite" => DbType.Sqlite,
            _ => DbType.Sqlite
        };
    }

    private static string BuildDefaultSqliteConnectionString()
    {
        var directory = Path.Combine(Directory.GetCurrentDirectory(), "data");
        Directory.CreateDirectory(directory);
        var filePath = Path.Combine(directory, "linker.db");
        return new SqliteConnectionStringBuilder { DataSource = filePath }.ConnectionString;
    }

    private static void EnsureSqliteDirectory(string connectionString)
    {
        var builder = new SqliteConnectionStringBuilder(connectionString);
        var target = builder.DataSource;
        if (string.IsNullOrWhiteSpace(target))
        {
            return;
        }

        var filePath = Path.IsPathRooted(target)
            ? target
            : Path.Combine(Directory.GetCurrentDirectory(), target);
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }
}
