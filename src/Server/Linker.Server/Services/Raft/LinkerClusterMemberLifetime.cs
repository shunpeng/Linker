using DotNext.Net.Cluster.Consensus.Raft;

namespace Linker.Server.Services;

public sealed class LinkerClusterMemberLifetime : IClusterMemberLifetime
{
    private readonly ClusterStartupOptions _startup;

    public LinkerClusterMemberLifetime(ClusterStartupOptions startup)
    {
        _startup = startup;
    }

    public void OnStart(IRaftCluster cluster, IDictionary<string, string> metadata)
    {
        metadata["nodeId"] = _startup.NodeId;
        metadata["nodeName"] = _startup.NodeName;
        metadata["publicEndpoint"] = _startup.PublicEndpoint;
        metadata["application"] = "Linker.Server";
    }

    public void OnStop(IRaftCluster cluster)
    {
    }
}
