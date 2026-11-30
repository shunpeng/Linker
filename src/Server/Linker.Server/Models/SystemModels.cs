using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace Linker.Server.Models;

/// <summary>节点初始化请求。</summary>
public sealed record SystemInitRequest
{
    [MaxLength(32)]
    public string Mode { get; init; } = "primary";
    [MaxLength(32)]
    public string? Role { get; init; }
    [MaxLength(255)]
    public string? ClusterAddress { get; init; }
    [Range(1, 65535)]
    public int? ClusterPort { get; init; }
    [MaxLength(128)]
    public string? NodeId { get; init; }
    [MaxLength(128)]
    public string? NodeName { get; init; }
    [MaxLength(1024)]
    public string? LeaderAddress { get; init; }
    [MaxLength(1024)]
    public string? DataDirectory { get; init; }
    [MaxLength(2048)]
    public string? PublicEndpoint { get; init; }
    [MaxLength(128)]
    public string? ClusterName { get; init; }
    [MaxLength(64)]
    public string? DefaultUserName { get; init; }
    [MaxLength(128)]
    public string? DefaultPassword { get; init; }
    public bool? Bootstrap { get; init; }
    [MaxLength(32)]
    public string? DatabaseType { get; init; }
    [MaxLength(255)]
    public string? DatabaseHost { get; init; }
    [Range(1, 65535)]
    public int? DatabasePort { get; init; }
    [MaxLength(128)]
    public string? DatabaseName { get; init; }
    [MaxLength(128)]
    public string? DatabaseUsername { get; init; }
    [MaxLength(128)]
    public string? DatabasePassword { get; init; }
}

/// <summary>业务命令提交请求。</summary>
public sealed record SubmitRaftCommandRequest
{
    [Required, MaxLength(128)]
    public required string RequestId { get; init; }
    [Required, MaxLength(64)]
    public required string Command { get; init; }
    [Required]
    public required string Payload { get; init; }
}

/// <summary>集群成员加入请求。</summary>
public sealed record AddClusterMemberRequest
{
    [Required, MaxLength(2048)]
    public required string MemberEndpoint { get; init; }
}

/// <summary>集群成员移除请求。</summary>
public sealed record RemoveClusterMemberRequest
{
    [Required, MaxLength(2048)]
    public required string MemberEndpoint { get; init; }
}

/// <summary>登录请求。</summary>
public sealed record LoginRequest
{
    [Required, MaxLength(128)]
    public string Username { get; init; } = string.Empty;
    [Required, MaxLength(256)]
    public string Password { get; init; } = string.Empty;
}

/// <summary>配置分组响应模型。</summary>
public sealed record ConfigGroupDto(string Id, string Name, string Description);

/// <summary>配置文件响应模型。</summary>
public sealed record ConfigItemDto(
    string Id,
    string GroupId,
    string Key,
    JsonElement Value,
    long Version,
    DateTimeOffset UpdatedAt,
    DateTimeOffset PublishedAt,
    string Status);

/// <summary>配置发布请求。</summary>
public sealed record PublishConfigRequest
{
    [MaxLength(128)]
    public string? Id { get; init; }
    [Required, MaxLength(128)]
    public string GroupId { get; init; } = string.Empty;
    [Required, MaxLength(256)]
    public string Key { get; init; } = string.Empty;
    [Required]
    public JsonElement Value { get; init; }
    [MaxLength(32)]
    public string Status { get; init; } = "normal";
}

/// <summary>动态加入集群请求。</summary>
public sealed record JoinClusterRequest
{
    [Required, MaxLength(2048)]
    public required string MemberEndpoint { get; init; }
    [MaxLength(128)]
    public string? NodeId { get; init; }
    [MaxLength(128)]
    public string? NodeName { get; init; }
}

/// <summary>退出集群请求。</summary>
public sealed record ExitClusterRequest
{
    [MaxLength(2048)]
    public string? MemberEndpoint { get; init; }
    [MaxLength(2048)]
    public string? LeaderAddress { get; init; }
}
