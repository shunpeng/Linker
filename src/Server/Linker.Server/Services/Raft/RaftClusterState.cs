namespace Linker.Server.Services;

public enum RaftRole
{
    Follower,
    Candidate,
    Leader
}

public sealed record RaftLogEntry(long Index, long Term, string Command, string Payload);

public sealed record RaftClusterSnapshot(
    string NodeId,
    string Address,
    int Port,
    RaftRole Role,
    long CurrentTerm,
    long VotedFor,
    long CommitIndex,
    long LastApplied,
    long LastLogIndex,
    long LastLogTerm,
    IReadOnlyCollection<string> Peers);

/// <summary>兼容展示用的本地 Raft 状态模型；真实选举和复制由 DotNext 完成。</summary>
public sealed class RaftClusterState
{
    private readonly object _sync = new();
    private readonly List<RaftLogEntry> _log = [];
    private readonly HashSet<string> _peers = [];

    public string NodeId { get; private set; } = "node-primary";
    public string Address { get; private set; } = "127.0.0.1";
    public int Port { get; private set; } = 5001;
    public RaftRole Role { get; private set; } = RaftRole.Follower;
    public long CurrentTerm { get; private set; }
    public long VotedFor { get; private set; }
    public long CommitIndex { get; private set; }
    public long LastApplied { get; private set; }
    public long LastLogIndex => _log.Count;
    public long LastLogTerm => _log.Count == 0 ? 0 : _log[^1].Term;
    public int PeerCount => _peers.Count;
    public IReadOnlyCollection<string> Peers => _peers.ToList();

    /// <summary>初始化本地兼容状态、节点地址和对等节点集合。</summary>
    public void Initialize(string address, int port, IEnumerable<string> peers)
    {
        lock (_sync)
        {
            Address = address;
            Port = port;
            NodeId = $"node-{address}:{port}";
            _peers.Clear();
            foreach (var peer in peers.Where(x => !string.IsNullOrWhiteSpace(x)))
            {
                _peers.Add(peer.Trim());
            }

            if (_peers.Count == 0)
            {
                _peers.Add($"{address}:{port}");
            }

            Role = RaftRole.Follower;
            CurrentTerm = 0;
            VotedFor = -1;
            CommitIndex = 0;
            LastApplied = 0;
            _log.Clear();
        }
    }

    /// <summary>在兼容状态中启动模拟选举流程。</summary>
    public void StartElection()
    {
        lock (_sync)
        {
            CurrentTerm += 1;
            VotedFor = 1;
            Role = RaftRole.Candidate;

            if (_peers.Count <= 1)
            {
                BecomeLeader();
                return;
            }

            var quorum = GetQuorumSize();
            if (quorum <= 1)
            {
                BecomeLeader();
            }
        }
    }

    /// <summary>追加一条兼容展示日志；真实提交应通过 DotNext 日志管道完成。</summary>
    public void AppendLog(string command, string payload)
    {
        lock (_sync)
        {
            if (Role != RaftRole.Leader)
            {
                throw new InvalidOperationException("Only the leader can append to the Raft log.");
            }

            var index = _log.Count + 1;
            var term = CurrentTerm;
            _log.Add(new RaftLogEntry(index, term, command, payload));
            CommitIndex = index;
        }
    }

    /// <summary>获取当前兼容日志副本。</summary>
    public IReadOnlyList<RaftLogEntry> GetLog()
    {
        lock (_sync)
        {
            return _log.ToList();
        }
    }

    /// <summary>将兼容状态切换为 Leader。</summary>
    public void BecomeLeader()
    {
        lock (_sync)
        {
            Role = RaftRole.Leader;
            VotedFor = 0;
        }
    }

    /// <summary>将兼容状态切换为指定任期的 Follower。</summary>
    public void BecomeFollower(long term)
    {
        lock (_sync)
        {
            if (term > CurrentTerm)
            {
                CurrentTerm = term;
            }

            Role = RaftRole.Follower;
            VotedFor = -1;
        }
    }

    /// <summary>获取兼容集群版本号。</summary>
    public long GetClusterVersion()
    {
        lock (_sync)
        {
            return CurrentTerm;
        }
    }

    /// <summary>生成兼容状态快照。</summary>
    public RaftClusterSnapshot GetSnapshot()
    {
        lock (_sync)
        {
            return new RaftClusterSnapshot(
                NodeId,
                Address,
                Port,
                Role,
                CurrentTerm,
                VotedFor,
                CommitIndex,
                LastApplied,
                LastLogIndex,
                LastLogTerm,
                _peers.ToList());
        }
    }

    /// <summary>从快照和日志副本恢复兼容状态。</summary>
    public void RestoreFromSnapshot(RaftClusterSnapshot snapshot, IReadOnlyCollection<RaftLogEntry>? logs = null)
    {
        lock (_sync)
        {
            NodeId = snapshot.NodeId;
            Address = snapshot.Address;
            Port = snapshot.Port;
            Role = snapshot.Role;
            CurrentTerm = snapshot.CurrentTerm;
            VotedFor = snapshot.VotedFor;
            CommitIndex = snapshot.CommitIndex;
            LastApplied = snapshot.LastApplied;
            _peers.Clear();
            foreach (var peer in snapshot.Peers)
            {
                if (!string.IsNullOrWhiteSpace(peer))
                {
                    _peers.Add(peer.Trim());
                }
            }

            _log.Clear();
            if (logs is not null)
            {
                foreach (var entry in logs.OrderBy(x => x.Index))
                {
                    _log.Add(entry);
                }
            }
        }
    }

    private int GetQuorumSize()
    {
        var size = _peers.Count + 1;
        return Math.Max(1, (size / 2) + 1);
    }
}
