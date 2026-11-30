using DotNext.Net.Cluster.Consensus.Raft;
using DotNext.Net.Cluster.Consensus.Raft.Http;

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

    public ServerLifecycleService(
        SystemInitializationService systemInitializationService,
        IHostApplicationLifetime applicationLifetime,
        IRaftHttpCluster raftCluster,
        ClusterRegistry clusterRegistry)
    {
        _systemInitializationService = systemInitializationService;
        _applicationLifetime = applicationLifetime;
        _raftCluster = raftCluster;
        _clusterRegistry = clusterRegistry;
        _timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await _systemInitializationService.MarkAllServiceRegistrationsOfflineAsync();
        await _systemInitializationService.MarkRuntimeStatusAsync("offline", Environment.ProcessId.ToString());
        await _systemInitializationService.MarkRuntimeStatusAsync("running", Environment.ProcessId.ToString());
        await SyncClusterRoleAsync();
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
