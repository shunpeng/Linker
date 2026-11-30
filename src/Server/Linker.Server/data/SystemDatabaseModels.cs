using SqlSugar;

namespace Linker.Server.Data;

/// <summary>系统初始化及数据库配置持久化记录。</summary>
[SugarTable("SystemBootstrap")]
public sealed class SystemBootstrapRecord
{
    [SugarColumn(IsPrimaryKey = true, IsIdentity = false)]
    public int Id { get; set; }
    public bool IsInitialized { get; set; }
    public string Mode { get; set; } = "primary";
    public string Role { get; set; } = "primary";
    public string ClusterAddress { get; set; } = "127.0.0.1";
    public int ClusterPort { get; set; } = 5001;
    public string NodeId { get; set; } = "node-primary";
    public string NodeName { get; set; } = "primary-node";
    public string? LeaderAddress { get; set; }
    public string DataDirectory { get; set; } = "data";
    public string PublicEndpoint { get; set; } = "http://127.0.0.1:5001";
    public string ClusterName { get; set; } = "linker-cluster";
    public bool Bootstrap { get; set; } = true;
    public string DatabaseType { get; set; } = "Sqlite";
    public string DatabaseHost { get; set; } = "127.0.0.1";
    public int DatabasePort { get; set; } = 3306;
    public string DatabaseName { get; set; } = "linker";
    public string DatabaseUsername { get; set; } = "root";
    public string DatabasePassword { get; set; } = "root";
    public string DatabaseConnectionString { get; set; } = "Data Source=data/linker.db";
    public string Status { get; set; } = "offline";
    public string ProcessId { get; set; } = string.Empty;
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? StoppedAt { get; set; }
    public DateTimeOffset LastHeartbeat { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>登录用户持久化记录。</summary>
[SugarTable("Users")]
public sealed class DefaultUserRecord
{
    [SugarColumn(IsPrimaryKey = true, IsIdentity = true)]
    public int Id { get; set; }
    [SugarColumn(Length = 128, IsNullable = false)]
    public string Username { get; set; } = "admin";
    [SugarColumn(Length = 256, IsNullable = false)]
    public string Password { get; set; } = "admin123";
    [SugarColumn(Length = 64)]
    public string Nickname { get; set; } = "管理员";
    [SugarColumn(Length = 512)]
    public string RolesJson { get; set; } = "[\"admin\"]";
    [SugarColumn(Length = 512)]
    public string PermissionsJson { get; set; } = "[\"*:*:*\"]";
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>服务实例注册持久化记录。</summary>
[SugarTable("ServiceRegistrations", TableDescription = "服务实例注册发现表")]
public sealed class ServiceRegistrationRecord
{
    [SugarColumn(IsPrimaryKey = true, IsIdentity = true, ColumnDescription = "主键编号")]
    public int Id { get; set; }
    [SugarColumn(Length = 128, IsNullable = false, ColumnDescription = "服务名称")]
    public string ServiceName { get; set; } = string.Empty;
    [SugarColumn(Length = 128, IsNullable = false, ColumnDescription = "实例编号")]
    public string InstanceId { get; set; } = string.Empty;
    [SugarColumn(Length = 255, IsNullable = false, ColumnDescription = "实例地址")]
    public string NodeAddress { get; set; } = "127.0.0.1";
    [SugarColumn(ColumnDescription = "实例端口")]
    public int Port { get; set; }
    [SugarColumn(Length = 32, ColumnDescription = "实例状态：active/offline")]
    public string Status { get; set; } = "active";
    [SugarColumn(Length = 128, ColumnDescription = "进程编号")]
    public string ProcessId { get; set; } = string.Empty;
    [SugarColumn(IsNullable = true, ColumnDescription = "启动时间")]
    public DateTimeOffset? StartedAt { get; set; }
    [SugarColumn(IsNullable = true, ColumnDescription = "停止时间")]
    public DateTimeOffset? StoppedAt { get; set; }
    [SugarColumn(ColumnDescription = "最后心跳时间")]
    public DateTimeOffset LastHeartbeat { get; set; } = DateTimeOffset.UtcNow;
    [SugarColumn(ColumnDescription = "创建时间")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    [SugarColumn(ColumnDescription = "更新时间")]
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>服务配置版本持久化记录。</summary>
public sealed class ServiceConfigRecord
{
    public int Id { get; set; }
    public string ServiceName { get; set; } = string.Empty;
    public string ConfigKey { get; set; } = string.Empty;
    public long Version { get; set; }
    public string Payload { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>配置分组持久化记录。</summary>
[SugarTable("ConfigGroups", TableDescription = "配置分组表：管理配置文件所属分组")]
public sealed class ConfigGroupRecord
{
    [SugarColumn(IsPrimaryKey = true, IsIdentity = true, ColumnDescription = "主键编号")]
    public int Id { get; set; }
    [SugarColumn(Length = 128, IsNullable = false, ColumnDescription = "分组业务编号")]
    public string GroupId { get; set; } = string.Empty;
    [SugarColumn(Length = 128, IsNullable = false, ColumnDescription = "分组名称")]
    public string Name { get; set; } = string.Empty;
    [SugarColumn(Length = 512, ColumnDescription = "分组描述")]
    public string Description { get; set; } = string.Empty;
    [SugarColumn(ColumnDescription = "创建时间")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    [SugarColumn(ColumnDescription = "更新时间")]
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>配置文件及参数化 JSON 内容持久化记录。</summary>
[SugarTable("ConfigItems", TableDescription = "配置文件表：保存配置分组中的 JSON 配置及版本")]
public sealed class ConfigItemRecord
{
    [SugarColumn(IsPrimaryKey = true, IsIdentity = true, ColumnDescription = "主键编号")]
    public int Id { get; set; }
    [SugarColumn(Length = 128, IsNullable = false, ColumnDescription = "配置文件业务编号")]
    public string ItemId { get; set; } = string.Empty;
    [SugarColumn(Length = 128, IsNullable = false, ColumnDescription = "所属分组编号")]
    public string GroupId { get; set; } = string.Empty;
    [SugarColumn(Length = 256, IsNullable = false, ColumnDescription = "配置文件名称或键")]
    public string ConfigKey { get; set; } = string.Empty;
    [SugarColumn(ColumnDataType = "text", ColumnDescription = "配置 JSON 内容，支持 ${参数名|默认值} 占位符")]
    public string PayloadJson { get; set; } = "{}";
    [SugarColumn(ColumnDescription = "配置版本号，每次修改自动递增")]
    public long Version { get; set; } = 1;
    [SugarColumn(Length = 32, ColumnDescription = "配置状态")]
    public string Status { get; set; } = "normal";
    [SugarColumn(ColumnDescription = "最后保存时间")]
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    [SugarColumn(ColumnDescription = "最后发布时间")]
    public DateTimeOffset PublishedAt { get; set; } = DateTimeOffset.UtcNow;
}
