using Linker.Server.Data;
using Linker.Server.Data.Raft;
using Linker.Server.Repositories;

namespace Linker.Server.Services;

/// <summary>负责系统初始化、内存预热、业务规则和 Raft 状态编排，不直接操作 SQL 数据库。</summary>
public sealed class SystemInitializationService
{
    private readonly RaftRepository _raftRepository;

    /// <summary>注入统一 Raft 持久化仓储。</summary>
    public SystemInitializationService(RaftRepository raftRepository)
    {
        _raftRepository = raftRepository;
    }

    public void EnsureDatabaseReady()
    {
        EnsureDatabaseReadyAsync().GetAwaiter().GetResult();
    }

    public Task EnsureDatabaseReadyAsync()
    {
        return _raftRepository.EnsureDatabaseReadyAsync();
    }

    public async Task<bool> IsInitializedAsync()
    {
        var local = await GetLocalRaftInfoAsync();
        return local?.IsInitialized == true;
    }

    public async Task<bool> UpsertServiceRegistrationAsync(string serviceName, string instanceId, string nodeAddress, int port, string status = "active")
    {
        var local = await GetOrCreateLocalRaftInfoAsync();
        var services = DeserializeJson<List<ServiceRegistrationRecord>>(local.ServiceRegistrationsJson) ?? [];
        var now = DateTimeOffset.UtcNow;
        var existing = services.FirstOrDefault(x => x.ServiceName == serviceName && x.InstanceId == instanceId);

        if (existing is null)
        {
            services.Add(new ServiceRegistrationRecord
            {
                ServiceName = serviceName,
                InstanceId = instanceId,
                NodeAddress = nodeAddress,
                Port = port,
                Status = status,
                LastHeartbeat = now,
                CreatedAt = now,
                UpdatedAt = now
            });
        }
        else
        {
            existing.NodeAddress = nodeAddress;
            existing.Port = port;
            existing.Status = status;
            existing.LastHeartbeat = now;
            existing.UpdatedAt = now;
        }

        local.ServiceRegistrationsJson = SerializeJson(services);
        local.UpdatedAt = now;
        await SaveRaftInfoAsync(local);
        return true;
    }

    public async Task<List<ServiceRegistrationRecord>> GetStoredServiceRegistrationsAsync(string? serviceName = null)
    {
        var local = await GetLocalRaftInfoAsync();
        if (local is null)
        {
            return [];
        }

        var services = DeserializeJson<List<ServiceRegistrationRecord>>(local.ServiceRegistrationsJson) ?? [];
        return string.IsNullOrWhiteSpace(serviceName)
            ? services.OrderBy(x => x.ServiceName).ThenBy(x => x.InstanceId).ToList()
            : services.Where(x => x.ServiceName == serviceName).OrderBy(x => x.InstanceId).ToList();
    }

    public async Task<long> GetNextConfigVersionAsync(string serviceName, string configKey)
    {
        var local = await GetLocalRaftInfoAsync();
        var configs = local is null
            ? []
            : DeserializeJson<List<ServiceConfigRecord>>(local.ServiceConfigsJson) ?? [];
        var latest = configs
            .Where(x => x.ServiceName == serviceName && x.ConfigKey == configKey)
            .OrderByDescending(x => x.Version)
            .FirstOrDefault();
        return latest is null ? 1 : latest.Version + 1;
    }

    public async Task<bool> UpsertConfigRecordAsync(string serviceName, string configKey, string payload, long version = 0)
    {
        var safeVersion = version > 0 ? version : await GetNextConfigVersionAsync(serviceName, configKey);
        var now = DateTimeOffset.UtcNow;
        var local = await GetOrCreateLocalRaftInfoAsync();
        var configs = DeserializeJson<List<ServiceConfigRecord>>(local.ServiceConfigsJson) ?? [];
        var existing = configs.FirstOrDefault(x => x.ServiceName == serviceName && x.ConfigKey == configKey && x.Version == safeVersion);

        if (existing is null)
        {
            configs.Add(new ServiceConfigRecord
            {
                ServiceName = serviceName,
                ConfigKey = configKey,
                Version = safeVersion,
                Payload = payload,
                UpdatedAt = now,
                CreatedAt = now
            });
        }
        else
        {
            existing.Payload = payload;
            existing.UpdatedAt = now;
        }

        local.ServiceConfigsJson = SerializeJson(configs);
        local.UpdatedAt = now;
        await SaveRaftInfoAsync(local);
        return true;
    }

    public async Task<ServiceConfigRecord?> GetStoredConfigAsync(string serviceName, string configKey, long version)
    {
        var local = await GetLocalRaftInfoAsync();
        if (local is null)
        {
            return null;
        }

        var configs = DeserializeJson<List<ServiceConfigRecord>>(local.ServiceConfigsJson) ?? [];
        var query = configs.Where(x => x.ServiceName == serviceName && x.ConfigKey == configKey);
        return version > 0
            ? query.Where(x => x.Version <= version).OrderByDescending(x => x.Version).FirstOrDefault()
            : query.OrderByDescending(x => x.Version).FirstOrDefault();
    }

    public async Task WarmUpMemoryAsync(MemoryServiceController memoryServiceController)
    {
        var services = await GetStoredServiceRegistrationsAsync();
        foreach (var service in services)
        {
            memoryServiceController.RegisterServiceInstance(
                service.ServiceName,
                service.InstanceId,
                service.NodeAddress,
                service.Port,
                service.Status,
                persistToDatabase: false);
        }

        var local = await GetLocalRaftInfoAsync();
        if (local is null)
        {
            return;
        }

        var configs = DeserializeJson<List<ServiceConfigRecord>>(local.ServiceConfigsJson) ?? [];
        foreach (var config in configs.OrderBy(x => x.ServiceName).ThenBy(x => x.ConfigKey).ThenBy(x => x.Version))
        {
            memoryServiceController.UpsertConfig(config.ServiceName, config.ConfigKey, config.Payload, config.Version);
        }
    }

    public async Task UpsertRaftStateAsync(RaftClusterState state)
    {
        var snapshot = state.GetSnapshot();
        var local = await GetOrCreateLocalRaftInfoAsync();
        var now = DateTimeOffset.UtcNow;

        local.NodeId = snapshot.NodeId;
        local.Address = snapshot.Address;
        local.Port = snapshot.Port;
        local.Role = snapshot.Role.ToString();
        local.IsLeader = snapshot.Role == RaftRole.Leader;
        local.Status = "running";
        local.CurrentTerm = snapshot.CurrentTerm;
        local.VotedFor = snapshot.VotedFor;
        local.CommitIndex = snapshot.CommitIndex;
        local.LastApplied = snapshot.LastApplied;
        local.LastLogIndex = snapshot.LastLogIndex;
        local.LastLogTerm = snapshot.LastLogTerm;
        local.PeerCount = snapshot.Peers.Count;
        local.PeersJson = SerializeJson(snapshot.Peers.ToList());
        local.RaftLogsJson = SerializeJson(state.GetLog().Select(x => new RaftLogRecord
        {
            NodeId = snapshot.NodeId,
            Index = x.Index,
            Term = x.Term,
            Command = x.Command,
            Payload = x.Payload,
            CreatedAt = now,
            UpdatedAt = now
        }).ToList());
        local.UpdatedAt = now;
        await SaveRaftInfoAsync(local);
    }

    public async Task<RaftClusterStateRecord?> GetStoredRaftStateAsync()
    {
        var local = await GetLocalRaftInfoAsync();
        if (local is null)
        {
            return null;
        }

        return new RaftClusterStateRecord
        {
            Id = 1,
            NodeId = local.NodeId,
            Address = local.Address,
            Port = local.Port,
            Role = local.Role,
            CurrentTerm = local.CurrentTerm,
            VotedFor = local.VotedFor,
            CommitIndex = local.CommitIndex,
            LastApplied = local.LastApplied,
            LastLogIndex = local.LastLogIndex,
            LastLogTerm = local.LastLogTerm,
            PeerCount = local.PeerCount,
            Peers = string.Join("|", DeserializeJson<List<string>>(local.PeersJson) ?? []),
            CreatedAt = local.CreatedAt,
            UpdatedAt = local.UpdatedAt
        };
    }

    public async Task<List<RaftLogRecord>> GetStoredRaftLogsAsync(string? nodeId = null)
    {
        var local = await GetLocalRaftInfoAsync();
        if (local is null)
        {
            return [];
        }

        var logs = DeserializeJson<List<RaftLogRecord>>(local.RaftLogsJson) ?? [];
        return string.IsNullOrWhiteSpace(nodeId)
            ? logs.OrderBy(x => x.Index).ToList()
            : logs.Where(x => x.NodeId == nodeId).OrderBy(x => x.Index).ToList();
    }

    public async Task WarmUpRaftStateAsync(ClusterRegistry clusterRegistry)
    {
        var persistedState = await GetStoredRaftStateAsync();
        if (persistedState is null)
        {
            return;
        }

        var logs = await GetStoredRaftLogsAsync(persistedState.NodeId);
        clusterRegistry.RestorePersistedState(persistedState, logs);
    }

    public async Task<SystemBootstrapRecord> InitializeAsync(
        string mode,
        string role,
        string clusterAddress,
        int clusterPort,
        string defaultUserName,
        string defaultPassword,
        string? nodeId = null,
        string? nodeName = null,
        string? leaderAddress = null,
        string? dataDirectory = null,
        string? publicEndpoint = null,
        string? clusterName = null,
        bool bootstrap = true,
        string? databaseType = null,
        string? databaseHost = null,
        int? databasePort = null,
        string? databaseName = null,
        string? databaseUsername = null,
        string? databasePassword = null)
    {
        var normalizedRole = string.Equals(role, "leader", StringComparison.OrdinalIgnoreCase)
            ? "leader"
            : string.Equals(role, "follower", StringComparison.OrdinalIgnoreCase)
                ? "follower"
                : string.Equals(mode, "secondary", StringComparison.OrdinalIgnoreCase)
                    ? "follower"
                    : "leader";

        var isFollowerRole = string.Equals(normalizedRole, "follower", StringComparison.OrdinalIgnoreCase);
        var options = DatabaseBootstrapOptions.From(databaseType, databaseHost, databasePort, databaseName, databaseUsername, databasePassword, dataDirectory);
        _raftRepository.Reconfigure(options.Type, options.ConnectionString);
        await _raftRepository.EnsureDatabaseReadyAsync(seedDefaultUser: false);
        await _raftRepository.EnsureUserAsync(defaultUserName, defaultPassword);

        var local = await GetOrCreateLocalRaftInfoAsync();
        var now = DateTimeOffset.UtcNow;

        var persistedDatabaseType = local.DatabaseType;
        var persistedDatabaseHost = local.DatabaseHost;
        var persistedDatabasePort = local.DatabasePort;
        var persistedDatabaseName = local.DatabaseName;
        var persistedDatabaseUsername = local.DatabaseUsername;
        var persistedDatabasePassword = local.DatabasePassword;
        var persistedConnectionString = local.DatabaseConnectionString;

        var effectiveType = isFollowerRole ? persistedDatabaseType : options.Type;
        var effectiveHost = isFollowerRole ? persistedDatabaseHost : options.Host;
        var effectivePort = isFollowerRole ? persistedDatabasePort : options.Port;
        var effectiveDatabaseName = isFollowerRole ? persistedDatabaseName : options.DatabaseName;
        var effectiveUsername = isFollowerRole ? persistedDatabaseUsername : options.Username;
        var effectivePassword = isFollowerRole ? persistedDatabasePassword : options.Password;
        var effectiveConnectionString = isFollowerRole ? persistedConnectionString : options.ConnectionString;

        if (isFollowerRole)
        {
            var hasLeaderDatabase = !string.IsNullOrWhiteSpace(databaseType)
                && (options.ConnectionString.Length > 0);
            if (hasLeaderDatabase)
            {
                effectiveType = options.Type;
                effectiveHost = options.Host;
                effectivePort = options.Port;
                effectiveDatabaseName = options.DatabaseName;
                effectiveUsername = options.Username;
                effectivePassword = options.Password;
                effectiveConnectionString = options.ConnectionString;
            }
        }

        local.IsInitialized = true;
        local.Mode = mode;
        local.Role = normalizedRole;
        local.IsLeader = normalizedRole == "leader";
        local.Status = "running";
        local.Address = clusterAddress;
        local.Port = clusterPort;
        local.NodeId = nodeId ?? local.NodeId;
        local.NodeName = nodeName ?? local.NodeName;
        local.LeaderAddress = leaderAddress ?? string.Empty;
        local.DataDirectory = dataDirectory ?? options.DataDirectory;
        local.PublicEndpoint = publicEndpoint ?? "http://127.0.0.1:8001/";
        local.ClusterName = clusterName ?? "linker-cluster";
        local.Bootstrap = bootstrap;
        local.DatabaseType = effectiveType;
        local.DatabaseHost = effectiveHost;
        local.DatabasePort = effectivePort;
        local.DatabaseName = effectiveDatabaseName;
        local.DatabaseUsername = effectiveUsername;
        local.DatabasePassword = effectivePassword;
        local.DatabaseConnectionString = effectiveConnectionString;
        local.DefaultUserName = defaultUserName;
        local.DefaultPassword = defaultPassword;
        local.StartedAt = now;
        local.StoppedAt = now;
        local.LastHeartbeat = now;
        local.UpdatedAt = now;
        await SaveRaftInfoAsync(local);
        await UpsertRaftMemberAsync(local.NodeId, local.Address, local.Port, local.Role, local.Status);

        var existing = new SystemBootstrapRecord
        {
            Id = 1,
            IsInitialized = true,
            Mode = mode,
            Role = normalizedRole,
            ClusterAddress = clusterAddress,
            ClusterPort = clusterPort,
            NodeId = local.NodeId,
            NodeName = local.NodeName,
            LeaderAddress = leaderAddress,
            DataDirectory = local.DataDirectory,
            PublicEndpoint = local.PublicEndpoint,
            ClusterName = local.ClusterName,
            Bootstrap = bootstrap,
            DatabaseType = effectiveType,
            DatabaseHost = effectiveHost,
            DatabasePort = effectivePort,
            DatabaseName = effectiveDatabaseName,
            DatabaseUsername = effectiveUsername,
            DatabasePassword = effectivePassword,
            DatabaseConnectionString = effectiveConnectionString,
            Status = "running",
            ProcessId = Environment.ProcessId.ToString(),
            StartedAt = now,
            CreatedAt = local.CreatedAt,
            UpdatedAt = now
        };

        return existing;
    }

    public async Task<SystemBootstrapRecord?> GetCurrentStateAsync()
    {
        var local = await GetLocalRaftInfoAsync();
        if (local is null)
        {
            return null;
        }

        return new SystemBootstrapRecord
        {
            Id = 1,
            IsInitialized = local.IsInitialized,
            Mode = local.Mode,
            Role = local.Role,
            ClusterAddress = local.Address,
            ClusterPort = local.Port,
            NodeId = local.NodeId,
            NodeName = local.NodeName,
            LeaderAddress = local.LeaderAddress,
            DataDirectory = local.DataDirectory,
            PublicEndpoint = local.PublicEndpoint,
            ClusterName = local.ClusterName,
            Bootstrap = local.Bootstrap,
            DatabaseType = local.DatabaseType,
            DatabaseHost = local.DatabaseHost,
            DatabasePort = local.DatabasePort,
            DatabaseName = local.DatabaseName,
            DatabaseUsername = local.DatabaseUsername,
            DatabasePassword = local.DatabasePassword,
            DatabaseConnectionString = local.DatabaseConnectionString,
            Status = local.Status,
            ProcessId = local.ProcessId,
            StartedAt = local.StartedAt,
            StoppedAt = local.StoppedAt,
            LastHeartbeat = local.LastHeartbeat,
            CreatedAt = local.CreatedAt,
            UpdatedAt = local.UpdatedAt
        };
    }

    public async Task<bool> MarkServiceRegistrationOfflineAsync(string serviceName, string instanceId)
    {
        var local = await GetLocalRaftInfoAsync();
        if (local is null)
        {
            return false;
        }

        var services = DeserializeJson<List<ServiceRegistrationRecord>>(local.ServiceRegistrationsJson) ?? [];
        var existing = services.FirstOrDefault(x => x.ServiceName == serviceName && x.InstanceId == instanceId);
        if (existing is null)
        {
            return false;
        }

        existing.Status = "offline";
        existing.UpdatedAt = DateTimeOffset.UtcNow;
        local.ServiceRegistrationsJson = SerializeJson(services);
        local.UpdatedAt = existing.UpdatedAt;
        await SaveRaftInfoAsync(local);
        return true;
    }

    public async Task MarkAllServiceRegistrationsOfflineAsync()
    {
        var local = await GetLocalRaftInfoAsync();
        if (local is null)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var services = DeserializeJson<List<ServiceRegistrationRecord>>(local.ServiceRegistrationsJson) ?? [];
        foreach (var service in services)
        {
            service.Status = "offline";
            service.UpdatedAt = now;
        }
        local.ServiceRegistrationsJson = SerializeJson(services);
        local.UpdatedAt = now;
        await SaveRaftInfoAsync(local);
    }

    public async Task MarkRuntimeStatusAsync(string status, string? processId = null)
    {
        var local = await GetOrCreateLocalRaftInfoAsync();
        var now = DateTimeOffset.UtcNow;
        local.Status = status;
        local.LastHeartbeat = now;
        local.UpdatedAt = now;
        if (!string.IsNullOrWhiteSpace(processId))
        {
            local.ProcessId = processId;
        }
        if (status == "running")
        {
            local.StartedAt = now;
            local.StoppedAt = now;
        }
        else if (status == "offline")
        {
            local.StoppedAt = now;
        }
        await SaveRaftInfoAsync(local);
    }

    public async Task UpdateClusterRoleAsync(bool isLeader)
    {
        var local = await GetOrCreateLocalRaftInfoAsync();
        local.IsLeader = isLeader;
        local.Role = isLeader ? "leader" : "follower";
        local.LastHeartbeat = DateTimeOffset.UtcNow;
        local.UpdatedAt = local.LastHeartbeat;
        await SaveRaftInfoAsync(local);
        await UpsertRaftMemberAsync(local.NodeId, local.Address, local.Port, local.Role, local.Status);
    }

    public async Task UpsertRaftMemberAsync(string nodeId, string address, int port, string role, string status = "active")
    {
        var local = await GetOrCreateLocalRaftInfoAsync();
        var members = DeserializeJson<List<RaftMemberRecord>>(local.ClusterMembersJson) ?? [];
        var existing = members.FirstOrDefault(x => x.NodeId == nodeId);
        var now = DateTimeOffset.UtcNow;
        if (existing is null)
        {
            members.Add(new RaftMemberRecord
            {
                NodeId = nodeId,
                Address = address,
                Port = port,
                Role = role,
                Status = status,
                IsLeader = role == "leader",
                UpdatedAt = now
            });
        }
        else
        {
            existing.Address = address;
            existing.Port = port;
            existing.Role = role;
            existing.Status = status;
            existing.IsLeader = role == "leader";
            existing.UpdatedAt = now;
        }
        local.ClusterMembersJson = SerializeJson(members);
        local.UpdatedAt = now;
        await SaveRaftInfoAsync(local);
    }

    public async Task RemoveRaftMemberAsync(string nodeId)
    {
        var local = await GetLocalRaftInfoAsync();
        if (local is null)
        {
            return;
        }
        var members = DeserializeJson<List<RaftMemberRecord>>(local.ClusterMembersJson) ?? [];
        members.RemoveAll(x => x.NodeId == nodeId);
        local.ClusterMembersJson = SerializeJson(members);
        local.UpdatedAt = DateTimeOffset.UtcNow;
        await SaveRaftInfoAsync(local);
    }

    public async Task<bool> ExitClusterAsync(string? memberEndpoint = null)
    {
        var local = await GetLocalRaftInfoAsync();
        if (local is null)
        {
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        local.IsInitialized = false;
        local.Status = "offline";
        local.IsLeader = false;
        local.Role = "follower";
        local.ClusterMembersJson = "[]";
        local.PeersJson = "[]";
        local.StoppedAt = now;
        local.UpdatedAt = now;
        await SaveRaftInfoAsync(local);
        await MarkAllServiceRegistrationsOfflineAsync();
        return true;
    }

    private Task<RaftInfoRecord?> GetLocalRaftInfoAsync()
        => _raftRepository.GetLocalAsync();

    private async Task<RaftInfoRecord> GetOrCreateLocalRaftInfoAsync()
    {
        var local = await GetLocalRaftInfoAsync();
        if (local is not null)
        {
            return local;
        }

        var now = DateTimeOffset.UtcNow;
        local = new RaftInfoRecord
        {
            Id = 1,
            IsInitialized = false,
            NodeId = "node-primary",
            NodeName = "primary-node",
            Address = "127.0.0.1",
            Port = 5001,
            Status = "offline",
            Role = "follower",
            IsLeader = false,
            StartedAt = now,
            StoppedAt = now,
            LastHeartbeat = now,
            CreatedAt = now,
            UpdatedAt = now,
            ServiceRegistrationsJson = "[]",
            ServiceConfigsJson = "[]",
            RaftLogsJson = "[]",
            ClusterMembersJson = "[]",
            PeersJson = "[]"
        };
        await _raftRepository.InsertAsync(local);
        return local;
    }

    private Task SaveRaftInfoAsync(RaftInfoRecord local)
        => _raftRepository.UpdateAsync(local);

    private static string SerializeJson<T>(T value) => System.Text.Json.JsonSerializer.Serialize(value);

    private static T? DeserializeJson<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return default;
        }
        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<T>(json);
        }
        catch
        {
            return default;
        }
    }

    public Task ResetDatabaseAsync()
        => _raftRepository.ResetDatabaseAsync();
}
