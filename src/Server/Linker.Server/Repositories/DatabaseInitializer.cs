using Linker.Server.Data;
using Linker.Server.Data.Raft;
using Linker.Server.Services;
using Microsoft.Data.Sqlite;
using SqlSugar;

namespace Linker.Server.Repositories;

/// <summary>负责创建数据库并初始化所有系统、用户、配置和 Raft 数据表。</summary>
public sealed class DatabaseInitializer
{
    private ISqlSugarClient _db;

    public DatabaseInitializer(IConfiguration configuration)
    {
        var dbType = configuration.GetValue<string>("Database:Type") ?? "Sqlite";
        var connectionString = configuration.GetConnectionString("Default")
            ?? BuildDefaultSqliteConnectionString();

        if (string.Equals(dbType, "Sqlite", StringComparison.OrdinalIgnoreCase))
        {
            EnsureSqliteDirectory(connectionString);
        }

        _db = new SqlSugarClient(new ConnectionConfig
        {
            ConnectionString = connectionString,
            DbType = ParseDbType(dbType),
            IsAutoCloseConnection = true,
            InitKeyType = InitKeyType.Attribute
        });
    }

    public void Reconfigure(string dbType, string connectionString)
    {
        _db = new SqlSugarClient(new ConnectionConfig
        {
            ConnectionString = connectionString,
            DbType = ParseDbType(dbType),
            IsAutoCloseConnection = true,
            InitKeyType = InitKeyType.Attribute
        });
    }

    /// <summary>创建数据库并初始化表结构及必要的系统用户。</summary>
    public async Task InitializeAsync()
    {
        _db.DbMaintenance.CreateDatabase();
        _db.CodeFirst.InitTables<
            RaftInfoRecord,
            SystemBootstrapRecord,
            DefaultUserRecord,
            ConfigGroupRecord,
            ConfigItemRecord>();
        _db.CodeFirst.InitTables<ServiceRegistrationRecord, ServiceConfigRecord>();

        await SeedUserAsync();
        await SeedConfigAsync();
    }

    private async Task SeedConfigAsync()
    {
        var defaults = new[]
        {
            new { Id = "default", Name = "DEFAULT_GROUP", Description = "默认公共配置" },
            new { Id = "order", Name = "ORDER_GROUP", Description = "订单域配置" },
            new { Id = "user", Name = "USER_GROUP", Description = "用户域配置" }
        };

        foreach (var item in defaults)
        {
            var existing = await _db.Queryable<ConfigGroupRecord>().FirstAsync(x => x.GroupId == item.Id);
            if (existing is null)
            {
                await _db.Insertable(new ConfigGroupRecord
                {
                    GroupId = item.Id,
                    Name = item.Name,
                    Description = item.Description,
                    CreatedAt = DateTimeOffset.UtcNow,
                    UpdatedAt = DateTimeOffset.UtcNow
                }).ExecuteCommandAsync();
            }
        }

        await EnsureConfigItemAsync("cfg-001", "default", "system.redis.pool.json", "{\"max\":200,\"min\":20,\"timeout\":3000}");
        await EnsureConfigItemAsync("cfg-002", "order", "order.pay.callbackUrl.json", "{\"url\":\"https://pay.example.com/callback\",\"enabled\":true,\"retries\":3}", "warning");
        await EnsureConfigItemAsync("cfg-003", "user", "user.login.limit.json", "{\"maxAttempts\":5,\"lockMinutes\":15,\"captchaEnabled\":true}");
    }

    private async Task EnsureConfigItemAsync(string itemId, string groupId, string key, string payload, string status = "normal")
    {
        var existing = await _db.Queryable<ConfigItemRecord>().FirstAsync(x => x.ItemId == itemId);
        if (existing is not null)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        await _db.Insertable(new ConfigItemRecord
        {
            ItemId = itemId,
            GroupId = groupId,
            ConfigKey = key,
            PayloadJson = payload,
            Version = 1,
            Status = status,
            UpdatedAt = now,
            PublishedAt = now
        }).ExecuteCommandAsync();
    }

    private async Task SeedUserAsync()
    {
        var existing = await _db.Queryable<DefaultUserRecord>()
            .FirstAsync(x => x.Username == "admin");
        if (existing is not null)
        {
            return;
        }

        await _db.Insertable(new DefaultUserRecord
        {
            Id = 1,
            Username = "admin",
            Password = PasswordHasher.HashSha256("admin123"),
            Nickname = "管理员",
            RolesJson = "[\"admin\"]",
            PermissionsJson = "[\"*:*:*\"]",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        }).ExecuteCommandAsync();
    }

    private static DbType ParseDbType(string dbType)
    {
        return dbType.Trim() switch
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
        return new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "linker.db")
        }.ConnectionString;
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
