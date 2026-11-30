using SqlSugar;

namespace Linker.Server.Data.Raft;

/// <summary>本地 Raft 节点持久化快照，集中保存节点、角色、日志和成员信息。</summary>
[SugarTable("RaftInfo")]
public sealed class RaftInfoRecord
{
    [SugarColumn(IsPrimaryKey = true, IsIdentity = false)]
    public int Id { get; set; } = 1;
    public bool IsInitialized { get; set; }
    public string Mode { get; set; } = "primary";
    public string Role { get; set; } = "follower";
    public bool IsLeader { get; set; }
    public string Status { get; set; } = "offline";
    public string NodeId { get; set; } = "node-primary";
    public string NodeName { get; set; } = "primary-node";
    public string Address { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 5001;
    public string LeaderAddress { get; set; } = string.Empty;
    public string PublicEndpoint { get; set; } = "http://127.0.0.1:5001";
    public string ClusterName { get; set; } = "linker-cluster";
    public bool Bootstrap { get; set; } = true;
    public string DataDirectory { get; set; } = "data/raft";
    public string ProcessId { get; set; } = string.Empty;
    public string DatabaseType { get; set; } = "Sqlite";
    public string DatabaseHost { get; set; } = "127.0.0.1";
    public int DatabasePort { get; set; } = 3306;
    public string DatabaseName { get; set; } = "linker";
    public string DatabaseUsername { get; set; } = "root";
    public string DatabasePassword { get; set; } = "root";
    public string DatabaseConnectionString { get; set; } = "Data Source=data/linker.db";
    public string DefaultUserName { get; set; } = "admin";
    public string DefaultPassword { get; set; } = "admin123";
    public long CurrentTerm { get; set; }
    public long VotedFor { get; set; }
    public long CommitIndex { get; set; }
    public long LastApplied { get; set; }
    public long LastLogIndex { get; set; }
    public long LastLogTerm { get; set; }
    public int PeerCount { get; set; }
    public string PeersJson { get; set; } = "[]";
    public string ClusterMembersJson { get; set; } = "[]";
    public string ServiceRegistrationsJson { get; set; } = "[]";
    public string ServiceConfigsJson { get; set; } = "[]";
    public string RaftLogsJson { get; set; } = "[]";
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset StoppedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastHeartbeat { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>单个集群成员在数据库中的持久化视图。</summary>
public sealed class RaftMemberRecord
{
    public string NodeId { get; set; } = string.Empty;
    public string Address { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 5001;
    public string Role { get; set; } = "follower";
    public bool IsLeader { get; set; }
    public string Status { get; set; } = "active";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>持久化的 Raft 快照状态。</summary>
public sealed class RaftClusterStateRecord
{
    public int Id { get; set; } = 1;
    public string NodeId { get; set; } = "node-primary";
    public string Address { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 5001;
    public string Role { get; set; } = "Leader";
    public long CurrentTerm { get; set; }
    public long VotedFor { get; set; }
    public long CommitIndex { get; set; }
    public long LastApplied { get; set; }
    public long LastLogIndex { get; set; }
    public long LastLogTerm { get; set; }
    public int PeerCount { get; set; }
    public string Peers { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>持久化的单条 Raft 日志记录。</summary>
public sealed class RaftLogRecord
{
    public int Id { get; set; }
    public string NodeId { get; set; } = "node-primary";
    public long Index { get; set; }
    public long Term { get; set; }
    public string Command { get; set; } = string.Empty;
    public string Payload { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
