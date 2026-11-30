using Linker.Server.Data.Raft;

namespace Linker.Server.Services;

public sealed record ClusterNodeInfo(
    string Id,
    string Address,
    int Port,
    string Role,
    string Status = "active");

/// <summary>维护兼容展示用的集群节点、角色、Raft 快照和日志状态。</summary>
public sealed class ClusterRegistry
{
    private readonly object _sync = new();
    private readonly List<ClusterNodeInfo> _nodes = [];
    private readonly RaftClusterState _raftState;
    private readonly SystemInitializationService? _systemInitializationService;

    public ClusterRegistry(IConfiguration configuration, SystemInitializationService? systemInitializationService = null)
    {
        _systemInitializationService = systemInitializationService;
        var seedNodes = Array.Empty<string>();
        _raftState = new RaftClusterState();

        if (_systemInitializationService is not null)
        {
            _systemInitializationService.EnsureDatabaseReady();
            var persistedState = _systemInitializationService.GetStoredRaftStateAsync().GetAwaiter().GetResult();
            var persistedLogs = persistedState is null
                ? new List<RaftLogRecord>()
                : _systemInitializationService.GetStoredRaftLogsAsync(persistedState.NodeId).GetAwaiter().GetResult();

            if (persistedState is not null)
            {
                _raftState.RestoreFromSnapshot(
                    new RaftClusterSnapshot(
                        persistedState.NodeId,
                        persistedState.Address,
                        persistedState.Port,
                        Enum.TryParse<RaftRole>(persistedState.Role, ignoreCase: true, out var role) ? role : RaftRole.Leader,
                        persistedState.CurrentTerm,
                        persistedState.VotedFor,
                        persistedState.CommitIndex,
                        persistedState.LastApplied,
                        persistedState.LastLogIndex,
                        persistedState.LastLogTerm,
                        persistedState.Peers.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList()),
                    persistedLogs.Select(x => new RaftLogEntry(x.Index, x.Term, x.Command, x.Payload)).ToList());
            }
            else
            {
                _raftState.Initialize("127.0.0.1", 5001, seedNodes);
                _raftState.StartElection();
            }
        }
        else
        {
            var address = configuration["Linker:Cluster:Address"] ?? "127.0.0.1";
            var portText = configuration["Linker:Cluster:Port"];
            var port = int.TryParse(portText, out var parsedPort) ? parsedPort : 5001;
            _raftState.Initialize(address, port, seedNodes);
            _raftState.StartElection();
        }

        PersistState();
    }

    /// <summary>获取所有已注册的集群节点视图。</summary>
    public IReadOnlyCollection<ClusterNodeInfo> GetAll()
    {
        lock (_sync)
        {
            return _nodes.ToList();
        }
    }

    /// <summary>获取默认节点，优先返回 Leader。</summary>
    public ClusterNodeInfo GetDefaultNode()
    {
        lock (_sync)
        {
            var leader = _nodes.FirstOrDefault(x => x.Role == "leader");
            return leader ?? _nodes.FirstOrDefault() ?? new ClusterNodeInfo("local", "127.0.0.1", 5001, "leader");
        }
    }

    /// <summary>新增或更新一个集群节点视图。</summary>
    public void AddOrUpdateNode(string address, int port, string role)
    {
        lock (_sync)
        {
            var existing = _nodes.FirstOrDefault(x => x.Address == address && x.Port == port);
            if (existing is not null)
            {
                var index = _nodes.IndexOf(existing);
                _nodes[index] = existing with { Role = role, Status = "active" };
                PersistState();
                if (_systemInitializationService is not null)
                {
                    _systemInitializationService.UpsertRaftMemberAsync($"node-{address}:{port}", address, port, role).GetAwaiter().GetResult();
                }
                return;
            }

            _nodes.Add(new ClusterNodeInfo(
                Id: $"node-{Guid.NewGuid():N}",
                Address: address,
                Port: port,
                Role: role,
                Status: "active"));
            PersistState();
            if (_systemInitializationService is not null)
            {
                _systemInitializationService.UpsertRaftMemberAsync($"node-{address}:{port}", address, port, role).GetAwaiter().GetResult();
            }
        }
    }

    /// <summary>从本地节点视图移除指定地址和端口的节点。</summary>
    public bool RemoveNode(string address, int port)
    {
        lock (_sync)
        {
            var existing = _nodes.FirstOrDefault(x => x.Address == address && x.Port == port);
            if (existing is null)
            {
                return false;
            }

            _nodes.Remove(existing);
            PersistState();
            if (_systemInitializationService is not null)
            {
                _systemInitializationService.RemoveRaftMemberAsync($"node-{address}:{port}").GetAwaiter().GetResult();
            }
            return true;
        }
    }

    /// <summary>从持久化快照和日志恢复兼容集群状态。</summary>
    public void RestorePersistedState(RaftClusterStateRecord record, IReadOnlyCollection<RaftLogRecord> logs)
    {
        var peers = record.Peers.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var snapshot = new RaftClusterSnapshot(
            record.NodeId,
            record.Address,
            record.Port,
            Enum.TryParse<RaftRole>(record.Role, ignoreCase: true, out var role) ? role : RaftRole.Follower,
            record.CurrentTerm,
            record.VotedFor,
            record.CommitIndex,
            record.LastApplied,
            record.LastLogIndex,
            record.LastLogTerm,
            peers.ToList());

        _raftState.RestoreFromSnapshot(snapshot, logs.Select(x => new RaftLogEntry(x.Index, x.Term, x.Command, x.Payload)).ToList());
    }

    private void PersistState()
    {
        if (_systemInitializationService is not null)
        {
            _systemInitializationService.UpsertRaftStateAsync(_raftState).GetAwaiter().GetResult();
        }
    }

    /// <summary>获取兼容集群版本号。</summary>
    public long GetClusterVersion()
    {
        return _raftState.GetClusterVersion();
    }

    /// <summary>获取内部兼容 Raft 状态实例。</summary>
    public RaftClusterState GetRaftState()
    {
        return _raftState;
    }

    private static (string address, int port) ParseSeedNode(string seedNode)
    {
        var segments = seedNode.Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (segments.Length < 2)
        {
            return ("127.0.0.1", 5001);
        }

        return (segments[0], int.Parse(segments[1]));
    }

    public void SynchronizeLocalRole(bool isLeader)
    {
        lock (_sync)
        {
            var role = isLeader ? "leader" : "follower";
            if (isLeader)
            {
                _raftState.BecomeLeader();
            }
            else
            {
                _raftState.BecomeFollower(_raftState.CurrentTerm);
            }

            var address = _raftState.Address;
            var port = _raftState.Port;
            var existing = _nodes.FirstOrDefault(x => x.Address == address && x.Port == port);
            if (existing is null)
            {
                _nodes.Add(new ClusterNodeInfo($"node-{Guid.NewGuid():N}", address, port, role));
            }
            else
            {
                var index = _nodes.IndexOf(existing);
                _nodes[index] = existing with { Role = role, Status = "active" };
            }

            PersistState();
        }

        if (_systemInitializationService is not null)
        {
            _systemInitializationService.UpdateClusterRoleAsync(isLeader).GetAwaiter().GetResult();
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _nodes.Clear();
        }
    }
}
