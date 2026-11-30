using DotNext.Net.Cluster.Consensus.Raft;
using DotNext.Net.Cluster.Consensus.Raft.Http;
using System.Net.Http.Json;

namespace Linker.Server.Services;

/// <summary>维护进程启动、心跳和正常关闭时的数据库运行状态。</summary>
public sealed class ServerLifecycleService : IHostedService, IDisposable
{
    private readonly SystemInitializationService _systemInitializationService;
    private readonly IHostApplicationLifetime _applicationLifetime;
    private readonly PeriodicTimer? _timer;
    private readonly CancellationTokenSource _cancellation = new();
    private Task? _heartbeatTask;
    private readonly IRaftHttpCluster _raftCluster;
    private readonly ClusterRegistry _clusterRegistry;
    private readonly ClusterStartupOptions _startup;
    private readonly ILogger<ServerLifecycleService> _logger;
    private Task? _postStartTask;

    public ServerLifecycleService(
        SystemInitializationService systemInitializationService,
        IHostApplicationLifetime applicationLifetime,
        IRaftHttpCluster raftCluster,
        ClusterRegistry clusterRegistry,
        ClusterStartupOptions startup,
        ILogger<ServerLifecycleService> logger)
    {
        _systemInitializationService = systemInitializationService;
        _applicationLifetime = applicationLifetime;
        _raftCluster = raftCluster;
        _clusterRegistry = clusterRegistry;
        _startup = startup;
        _logger = logger;
        _timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await _systemInitializationService.MarkAllServiceRegistrationsOfflineAsync();
        await _systemInitializationService.MarkRuntimeStatusAsync("offline", Environment.ProcessId.ToString());
        await _systemInitializationService.MarkRuntimeStatusAsync("running", Environment.ProcessId.ToString());
        _applicationLifetime.ApplicationStarted.Register(() =>
            _postStartTask = InitializeClusterAfterStartAsync(_cancellation.Token));
        _heartbeatTask = RunHeartbeatAsync(_cancellation.Token);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _cancellation.Cancel();
        await _systemInitializationService.MarkAllServiceRegistrationsOfflineAsync();
        await _systemInitializationService.MarkRuntimeStatusAsync("offline", Environment.ProcessId.ToString());
        if (_heartbeatTask is not null)
        {
            try { await _heartbeatTask.WaitAsync(cancellationToken); } catch (OperationCanceledException) { }
        }
        if (_postStartTask is not null)
        {
            try { await _postStartTask.WaitAsync(cancellationToken); } catch (OperationCanceledException) { }
        }
    }

    private async Task InitializeClusterAfterStartAsync(CancellationToken cancellationToken)
    {
        using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        var isFollower = string.Equals(_startup.Mode, "secondary", StringComparison.OrdinalIgnoreCase)
            || string.Equals(_startup.Role, "follower", StringComparison.OrdinalIgnoreCase);
        Uri? joinUri = null;
        if (isFollower && Uri.TryCreate(_startup.LeaderAddress, UriKind.Absolute, out var leaderUri))
        {
            joinUri = new Uri(leaderUri, "/api/raft/members");
        }

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                if (joinUri is not null)
                {
                    using var response = await httpClient.PostAsJsonAsync(
                        joinUri,
                        new { memberEndpoint = _startup.PublicEndpoint },
                        cancellationToken);
                    response.EnsureSuccessStatusCode();
                    _logger.LogInformation("Requested Raft membership for {MemberEndpoint} via {LeaderEndpoint}",
                        _startup.PublicEndpoint, joinUri);
                }

                await _raftCluster.WaitForLeaderAsync(TimeSpan.FromSeconds(10), cancellationToken);
                await SyncClusterRoleAsync();
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception,
                    "Raft startup is not ready; will retry membership/election check for {PublicEndpoint}",
                    _startup.PublicEndpoint);
                await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            }
        }
    }

    private async Task RunHeartbeatAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (await _timer!.WaitForNextTickAsync(cancellationToken))
            {
                await _systemInitializationService.MarkRuntimeStatusAsync("running", Environment.ProcessId.ToString());
                await SyncClusterRoleAsync();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task SyncClusterRoleAsync()
    {
        var members = ((IRaftCluster)_raftCluster).Members;
        var local = members.FirstOrDefault(x => !x.IsRemote);
        var isLeader = local?.IsLeader == true;
        _clusterRegistry.SynchronizeLocalRole(isLeader);
        await _systemInitializationService.UpdateClusterRoleAsync(isLeader);

        foreach (var member in members.Where(x => x.IsRemote))
        {
            var metadata = await member.GetMetadataAsync(false, CancellationToken.None);
            var nodeId = metadata.TryGetValue("nodeId", out var id) ? id : member.Id.ToString();
            if (!metadata.TryGetValue("publicEndpoint", out var endpoint)
                || !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri))
            {
                continue;
            }
            var address = uri.Host;
            var port = uri.Port;
            var status = member.Status.ToString().Equals("Available", StringComparison.OrdinalIgnoreCase) ? "active" : "offline";
            await _systemInitializationService.UpsertRaftMemberAsync(nodeId, address, port, member.IsLeader ? "leader" : "follower", status);
            _clusterRegistry.AddOrUpdateNode(address, port, member.IsLeader ? "leader" : "follower");
        }
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _cancellation.Dispose();
    }
}
