using DotNext.Net.Cluster.Consensus.Raft;
using DotNext.Net.Cluster.Consensus.Raft.Http;
using Linker.Server.Models;
using Linker.Server.Repositories;
using Linker.Server.Services;
using Microsoft.AspNetCore.Mvc;
using System.Net.Http.Json;
using System.Text.Json;

namespace Linker.Server.Controllers;

/// <summary>提供系统初始化和实时 Raft 集群状态所需的统一 API。</summary>
[ApiController]
[Route("api/raft")]
public sealed class RaftController : ControllerBase
{
    private readonly SystemInitializationService _systemInitializer;
    private readonly ClusterRegistry _clusterRegistry;
    private readonly IRaftHttpCluster _raftCluster;
    private readonly SystemRepository _systemRepository;
    private readonly DatabaseInitializer _databaseInitializer;

    public RaftController(
        SystemInitializationService systemInitializer,
        ClusterRegistry clusterRegistry,
        IRaftHttpCluster raftCluster,
        SystemRepository systemRepository,
        DatabaseInitializer databaseInitializer)
    {
        _systemInitializer = systemInitializer;
        _clusterRegistry = clusterRegistry;
        _raftCluster = raftCluster;
        _systemRepository = systemRepository;
        _databaseInitializer = databaseInitializer;
    }

    [HttpGet("init-status")]
    public async Task<IActionResult> GetInitStatus()
    {
        var initialized = await _systemInitializer.IsInitializedAsync();
        var state = await _systemInitializer.GetCurrentStateAsync();

        return Ok(new
        {
            success = true,
            data = new
            {
                initialized,
                mode = state?.Mode ?? "primary",
                role = state?.Role ?? "primary",
                clusterAddress = state?.ClusterAddress ?? "127.0.0.1",
                clusterPort = state?.ClusterPort ?? 5001,
                leaderFrontendUrl = state?.PublicEndpoint,
                clusterHealth = "healthy",
                clusterNodes = _clusterRegistry.GetAll(),
                defaultUser = new { username = "admin", password = "admin123" },
                database = new
                {
                    type = state?.DatabaseType ?? "Sqlite",
                    host = state?.DatabaseHost ?? "127.0.0.1",
                    port = state?.DatabasePort ?? 3306,
                    databaseName = state?.DatabaseName ?? "linker",
                    username = state?.DatabaseUsername,
                    password = state?.DatabasePassword
                },
                message = initialized ? "system initialized" : "system not initialized"
            }
        });
    }

    [HttpPost("init")]
    public async Task<IActionResult> Initialize([FromBody] SystemInitRequest request, CancellationToken cancellationToken)
    {
        var mode = string.IsNullOrWhiteSpace(request.Mode) ? "primary" : request.Mode;
        var role = request.Role ?? mode;
        var clusterAddress = request.ClusterAddress ?? "127.0.0.1";
        var clusterPort = request.ClusterPort ?? 5001;

        var effectiveDatabaseType = request.DatabaseType;
        var effectiveDatabaseHost = request.DatabaseHost;
        var effectiveDatabasePort = request.DatabasePort;
        var effectiveDatabaseName = request.DatabaseName;
        var effectiveDatabaseUsername = request.DatabaseUsername;
        var effectiveDatabasePassword = request.DatabasePassword;

        var isFollower = string.Equals(mode, "secondary", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "follower", StringComparison.OrdinalIgnoreCase);
        if (isFollower)
        {
            if (string.IsNullOrWhiteSpace(request.LeaderAddress))
                return BadRequest(new { success = false, message = "Follower mode requires LeaderAddress." });

            var publicEndpoint = request.PublicEndpoint ?? $"http://{clusterAddress}:{clusterPort}";
            if (!Uri.TryCreate(publicEndpoint, UriKind.Absolute, out var memberEndpoint)
                || !Uri.TryCreate(request.LeaderAddress, UriKind.Absolute, out var leaderUri))
                return BadRequest(new { success = false, message = "LeaderAddress and PublicEndpoint must be absolute URIs." });

            var joinUri = new UriBuilder(leaderUri) { Path = "/api/raft/join" }.Uri;
            using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            using var joinRequest = new HttpRequestMessage(HttpMethod.Post, joinUri)
            {
                Content = JsonContent.Create(new
                {
                    memberEndpoint = memberEndpoint.ToString(),
                    nodeId = request.NodeId,
                    nodeName = request.NodeName
                })
            };
            using var joinResponse = await httpClient.SendAsync(joinRequest, cancellationToken);
            var joinJson = await joinResponse.Content.ReadAsStringAsync(cancellationToken);
            if (!joinResponse.IsSuccessStatusCode)
                return StatusCode((int)joinResponse.StatusCode, JsonDocument.Parse(joinJson).RootElement.Clone());

            using var joinDocument = JsonDocument.Parse(joinJson);
            var root = joinDocument.RootElement;
            if (root.TryGetProperty("database", out var db))
            {
                if (db.TryGetProperty("type", out var typeValue)) effectiveDatabaseType = typeValue.GetString();
                if (db.TryGetProperty("host", out var hostValue)) effectiveDatabaseHost = hostValue.GetString();
                if (db.TryGetProperty("port", out var portValue) && portValue.TryGetInt32(out var port)) effectiveDatabasePort = port;
                if (db.TryGetProperty("databaseName", out var nameValue)) effectiveDatabaseName = nameValue.GetString();
                if (db.TryGetProperty("username", out var userValue)) effectiveDatabaseUsername = userValue.GetString();
                if (db.TryGetProperty("password", out var passwordValue)) effectiveDatabasePassword = passwordValue.GetString();
            }
        }

        var state = await _systemInitializer.InitializeAsync(
            mode,
            role,
            clusterAddress,
            clusterPort,
            request.DefaultUserName ?? "admin",
            request.DefaultPassword ?? "admin123",
            request.NodeId,
            request.NodeName,
            request.LeaderAddress,
            request.DataDirectory,
            request.PublicEndpoint,
            request.ClusterName,
            request.Bootstrap ?? true,
            effectiveDatabaseType,
            effectiveDatabaseHost,
            effectiveDatabasePort,
            effectiveDatabaseName,
            effectiveDatabaseUsername,
            effectiveDatabasePassword);

        if (!string.Equals(state.Role, "follower", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(state.DatabaseConnectionString))
        {
            _systemRepository.Reconfigure(state.DatabaseType, state.DatabaseConnectionString);
            _databaseInitializer.Reconfigure(state.DatabaseType, state.DatabaseConnectionString);
            await _databaseInitializer.InitializeAsync();
        }

        var localRole = string.Equals(state.Role, "follower", StringComparison.OrdinalIgnoreCase)
            ? "follower"
            : "leader";
        _clusterRegistry.AddOrUpdateNode(state.ClusterAddress, state.ClusterPort, localRole);

        var isFollowerNode = string.Equals(state.Role, "follower", StringComparison.OrdinalIgnoreCase);
        return Ok(new
        {
            success = true,
            data = new
            {
                initialized = true,
                mode = state.Mode,
                role = state.Role,
                clusterAddress = state.ClusterAddress,
                clusterPort = state.ClusterPort,
                leaderFrontendUrl = isFollowerNode ? request.LeaderAddress : state.PublicEndpoint,
                clusterHealth = "healthy",
                clusterNodes = _clusterRegistry.GetAll(),
                defaultUser = new { username = request.DefaultUserName ?? "admin", password = request.DefaultPassword ?? "admin123" },
                database = new
                {
                    type = state.DatabaseType,
                    host = state.DatabaseHost,
                    port = state.DatabasePort,
                    databaseName = state.DatabaseName,
                    username = state.DatabaseUsername,
                    password = state.DatabasePassword,
                    connectionString = state.DatabaseConnectionString
                },
                message = "system initialized"
            }
        });
    }

    [HttpPost("join")]
    public async Task<IActionResult> Join([FromBody] JoinClusterRequest request, CancellationToken cancellationToken)
    {
        var current = await _systemInitializer.GetCurrentStateAsync();
        if (current is null || !string.Equals(current.Role, "leader", StringComparison.OrdinalIgnoreCase))
            return Conflict(new { success = false, message = "Only the current leader can accept cluster members." });

        if (string.Equals(current.DatabaseType, "Sqlite", StringComparison.OrdinalIgnoreCase))
            return Conflict(new { success = false, message = "SQLite is only allowed for a single-node cluster. Configure MSSQL, MySQL or PostgreSQL before adding a follower." });

        if (!Uri.TryCreate(request.MemberEndpoint, UriKind.Absolute, out var uri))
            return BadRequest(new { success = false, message = "MemberEndpoint must be an absolute URI." });

        await _raftCluster.AddMemberAsync(uri, cancellationToken);
        var nodeId = request.NodeId ?? $"node-{uri.Host}:{uri.Port}";
        await _systemInitializer.UpsertRaftMemberAsync(nodeId, uri.Host, uri.Port, "follower", "active");
        _clusterRegistry.AddOrUpdateNode(uri.Host, uri.Port, "follower");

        return Ok(new
        {
            success = true,
            data = new
            {
                leaderAddress = current.PublicEndpoint,
                leaderFrontendUrl = current.PublicEndpoint,
                databaseConnectionString = current.DatabaseConnectionString
            },
            database = new
            {
                type = current.DatabaseType,
                host = current.DatabaseHost,
                port = current.DatabasePort,
                databaseName = current.DatabaseName,
                username = current.DatabaseUsername,
                password = current.DatabasePassword,
                connectionString = current.DatabaseConnectionString
            },
            message = "Follower joined the cluster."
        });
    }

    [HttpPost("exit")]
    public async Task<IActionResult> Exit([FromBody] ExitClusterRequest request, CancellationToken cancellationToken)
    {
        var current = await _systemInitializer.GetCurrentStateAsync();
        if (current is null)
            return Ok(new { success = true, message = "Cluster state already exited." });

        if (!string.Equals(current.Role, "leader", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(request.LeaderAddress)
            && Uri.TryCreate(request.LeaderAddress, UriKind.Absolute, out var leaderUri))
        {
            if (Uri.TryCreate(request.MemberEndpoint, UriKind.Absolute, out var memberUri))
            {
                var removeUri = new UriBuilder(leaderUri) { Path = "/api/raft/members" }.Uri;
                using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                using var removeRequest = new HttpRequestMessage(HttpMethod.Delete, removeUri)
                {
                    Content = JsonContent.Create(new { memberEndpoint = memberUri.ToString() })
                };
                using var removeResponse = await httpClient.SendAsync(removeRequest, cancellationToken);
            }
        }

        await _systemInitializer.ExitClusterAsync(request.MemberEndpoint);
        _clusterRegistry.RemoveNode(current.ClusterAddress, current.ClusterPort);
        return Ok(new { success = true, message = "The node exited the cluster and its database record was removed." });
    }

    [HttpGet("status")]
    public async Task<IActionResult> GetStatus(CancellationToken cancellationToken)
    {
        var raftMembers = ((IRaftCluster)_raftCluster).Members;
        var leader = _raftCluster.Leader;
        var local = raftMembers.FirstOrDefault(x => !x.IsRemote);
        var isLeader = local?.IsLeader == true || leader?.IsLeader == true;

        var leaderMetadata = leader is null
            ? null
            : await leader.GetMetadataAsync(false, cancellationToken);
        var leaderAddress = leaderMetadata?.TryGetValue("publicEndpoint", out var endpoint) == true
            ? endpoint
            : leader?.Id.ToString();

        var members = new List<object>();
        foreach (var member in raftMembers)
        {
            var metadata = await member.GetMetadataAsync(false, cancellationToken);
            members.Add(new
            {
                id = metadata.TryGetValue("nodeId", out var nodeId) ? nodeId : member.Id.ToString(),
                name = metadata.TryGetValue("nodeName", out var nodeName) ? nodeName : null,
                address = metadata.TryGetValue("publicEndpoint", out var publicEndpoint) ? publicEndpoint : member.Id.ToString(),
                role = member.IsLeader ? "leader" : "follower",
                status = member.Status.ToString().ToLowerInvariant(),
                isLeader = member.IsLeader,
                isRemote = member.IsRemote
            });
        }

        var memberCount = raftMembers.Count;
        var leaderCount = raftMembers.Count(x => x.IsLeader);
        var raftState = _clusterRegistry.GetRaftState();

        return Ok(new
        {
            success = true,
            data = new
            {
                isLeader,
                role = isLeader ? "leader" : "follower",
                nodeId = local is null ? raftState.NodeId : local.Id.ToString(),
                address = raftState.Address,
                port = raftState.Port,
                leaderNodeId = leader is null
                    ? null
                    : (leaderMetadata?.TryGetValue("nodeId", out var leaderNodeId) == true ? leaderNodeId : leader.Id.ToString()),
                leaderAddress,
                leaderFrontendUrl = leaderAddress,
                clusterHealth = leader is null ? "degraded" : "healthy",
                memberCount,
                leaderCount,
                followerCount = memberCount - leaderCount,
                term = raftState.CurrentTerm,
                commitIndex = raftState.CommitIndex,
                lastApplied = raftState.LastApplied,
                lastLogIndex = raftState.LastLogIndex,
                members,
                clusterNodes = members
            }
        });
    }

    [HttpPost("members")]
    public async Task<IActionResult> AddMember([FromBody] AddClusterMemberRequest request, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(request.MemberEndpoint, UriKind.Absolute, out var uri))
            return BadRequest(new { success = false, message = "MemberEndpoint must be an absolute URI." });

        await _raftCluster.AddMemberAsync(uri, cancellationToken);
        _clusterRegistry.AddOrUpdateNode(uri.Host, uri.Port, "follower");
        return Ok(new { success = true, data = _clusterRegistry.GetAll(), message = "Raft member added." });
    }

    [HttpDelete("members")]
    public async Task<IActionResult> RemoveMember([FromBody] RemoveClusterMemberRequest request, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(request.MemberEndpoint, UriKind.Absolute, out var uri))
            return BadRequest(new { success = false, message = "MemberEndpoint must be an absolute URI." });

        await _raftCluster.RemoveMemberAsync(uri, cancellationToken);
        _clusterRegistry.RemoveNode(uri.Host, uri.Port);
        return Ok(new { success = true, data = _clusterRegistry.GetAll(), message = "Raft member removed." });
    }

    [HttpPost("reset")]
    public async Task<IActionResult> Reset()
    {
        await _systemInitializer.ResetDatabaseAsync();
        _clusterRegistry.Clear();
        return Ok(new
        {
            success = true,
            data = new
            {
                initialized = false,
                message = "system database reset"
            }
        });
    }
}
