using Linker.Server.Data;
using Microsoft.Data.Sqlite;
using SqlSugar;

namespace Linker.Server.Repositories;

/// <summary>集中负责登录用户和配置中心的 SqlSugar 数据操作。</summary>
public sealed class SystemRepository
{
    private ISqlSugarClient _db;

    public SystemRepository(IConfiguration configuration)
    {
        var dbType = configuration.GetValue<string>("Database:Type") ?? "Sqlite";
        var connectionString = configuration.GetConnectionString("Default")
            ?? BuildDefaultSqliteConnectionString();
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

    /// <summary>按用户名查询启用状态的登录用户。</summary>
    public async Task<DefaultUserRecord?> GetUserAsync(string username)
        => await _db.Queryable<DefaultUserRecord>()
            .FirstAsync(x => x.Username == username && x.IsActive);

    /// <summary>获取全部配置分组。</summary>
    public Task<List<ConfigGroupRecord>> GetGroupsAsync()
        => _db.Queryable<ConfigGroupRecord>()
            .OrderBy(x => x.Id)
            .ToListAsync();

    /// <summary>获取全部配置文件，可按分组筛选。</summary>
    public Task<List<ConfigItemRecord>> GetItemsAsync(string? groupId = null)
    {
        var query = _db.Queryable<ConfigItemRecord>();
        if (!string.IsNullOrWhiteSpace(groupId) && !string.Equals(groupId, "all", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(x => x.GroupId == groupId);
        }
        return query.OrderByDescending(x => x.UpdatedAt).ToListAsync();
    }

    /// <summary>按配置项 ID 获取配置文件。</summary>
    public async Task<ConfigItemRecord?> GetItemAsync(string itemId)
        => await _db.Queryable<ConfigItemRecord>().FirstAsync(x => x.ItemId == itemId);

    /// <summary>新增或更新配置文件并递增版本号。</summary>
    public async Task<ConfigItemRecord> UpsertItemAsync(ConfigItemRecord item)
    {
        var existing = await _db.Queryable<ConfigItemRecord>()
            .FirstAsync(x => x.ItemId == item.ItemId);
        item.UpdatedAt = DateTimeOffset.UtcNow;
        item.PublishedAt = item.PublishedAt == default ? item.UpdatedAt : item.PublishedAt;

        if (existing is null)
        {
            item.Id = 0;
            item.Version = 1;
            await _db.Insertable(item).ExecuteCommandAsync();
        }
        else
        {
            item.Id = existing.Id;
            item.Version = existing.Version + 1;
            await _db.Updateable(item).ExecuteCommandAsync();
        }

        return item;
    }

    /// <summary>删除配置文件。</summary>
    public Task<int> DeleteItemAsync(string itemId)
        => _db.Deleteable<ConfigItemRecord>()
            .Where(x => x.ItemId == itemId)
            .ExecuteCommandAsync();

    /// <summary>按分组 ID 获取分组，不存在时创建自定义分组。</summary>
    public async Task<ConfigGroupRecord> EnsureGroupAsync(string groupId, string? name = null)
    {
        groupId = groupId.Trim();
        var existing = await _db.Queryable<ConfigGroupRecord>()
            .FirstAsync(x => x.GroupId == groupId);
        if (existing is not null)
        {
            return existing;
        }

        var record = new ConfigGroupRecord
        {
            GroupId = groupId,
            Name = string.IsNullOrWhiteSpace(name) ? groupId.ToUpperInvariant() : name.Trim(),
            Description = "自定义分组",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        record.Id = (int)await _db.Insertable(record).ExecuteCommandAsync();
        return record;
    }

    /// <summary>查询服务注册实例，缓存未命中时由服务发现接口回源数据库。</summary>
    public Task<List<ServiceRegistrationRecord>> GetServiceRegistrationsAsync(string? serviceName = null)
    {
        var query = _db.Queryable<ServiceRegistrationRecord>();
        if (!string.IsNullOrWhiteSpace(serviceName))
        {
            query = query.Where(x => x.ServiceName == serviceName);
        }
        return query.OrderBy(x => x.ServiceName).OrderBy(x => x.InstanceId).ToListAsync();
    }

    /// <summary>新增或更新服务注册实例到独立数据库表。</summary>
    public async Task UpsertServiceRegistrationAsync(string serviceName, string instanceId, string nodeAddress, int port, string status = "active")
    {
        var now = DateTimeOffset.UtcNow;
        var existing = await _db.Queryable<ServiceRegistrationRecord>()
            .FirstAsync(x => x.ServiceName == serviceName && x.InstanceId == instanceId);
        if (existing is null)
        {
            await _db.Insertable(new ServiceRegistrationRecord
            {
                ServiceName = serviceName,
                InstanceId = instanceId,
                NodeAddress = nodeAddress,
                Port = port,
                Status = status,
                LastHeartbeat = now,
                StartedAt = status == "active" ? now : null,
                CreatedAt = now,
                UpdatedAt = now
            }).ExecuteCommandAsync();
            return;
        }

        existing.NodeAddress = nodeAddress;
        existing.Port = port;
        existing.Status = status;
        existing.LastHeartbeat = now;
        existing.StoppedAt = status == "offline" ? now : null;
        existing.UpdatedAt = now;
        await _db.Updateable(existing).ExecuteCommandAsync();
    }

    /// <summary>将双向流断开的服务实例标记为离线。</summary>
    public async Task<bool> MarkServiceInstanceOfflineAsync(string serviceName, string instanceId)
    {
        var existing = await _db.Queryable<ServiceRegistrationRecord>()
            .FirstAsync(x => x.ServiceName == serviceName && x.InstanceId == instanceId);
        if (existing is null)
        {
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        existing.Status = "offline";
        existing.StoppedAt = now;
        existing.LastHeartbeat = now;
        existing.UpdatedAt = now;
        await _db.Updateable(existing).ExecuteCommandAsync();
        return true;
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
}
