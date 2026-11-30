namespace Linker.Server.Services;

/// <summary>表示节点启动和 Raft 集群运行配置。</summary>
public sealed record ClusterStartupOptions
{
    public string Mode { get; init; } = "primary";
    public string Role { get; init; } = "primary";
    public string NodeId { get; init; } = "node-primary";
    public string NodeName { get; init; } = "primary-node";
    public string ClusterAddress { get; init; } = "127.0.0.1";
    public int ClusterPort { get; init; } = 5001;
    public string? LeaderAddress { get; init; }
    public string DataDirectory { get; init; } = "data/raft";
    public string PublicEndpoint { get; init; } = "http://127.0.0.1:5001";
    public string ClusterName { get; init; } = "linker-cluster";
    public bool Bootstrap { get; init; } = true;

    /// <summary>从配置文件和环境变量解析节点启动配置。</summary>
    /// <param name="configuration">应用配置集合。</param>
    /// <returns>规范化后的集群启动配置。</returns>
    public static ClusterStartupOptions Resolve(IConfiguration configuration)
    {
        var section = configuration.GetSection("Linker:Cluster");
        var mode = FirstNonEmpty(configuration["Linker__Cluster__Mode"], configuration["Linker:Cluster:Mode"], section["Mode"], "primary");
        var role = FirstNonEmpty(configuration["Linker__Cluster__Role"], configuration["Linker:Cluster:Role"], section["Role"], mode.Equals("secondary", StringComparison.OrdinalIgnoreCase) ? "follower" : "leader");
        var address = FirstNonEmpty(configuration["Linker__Cluster__Address"], configuration["Linker:Cluster:Address"], section["Address"], "127.0.0.1");
        var nodeId = FirstNonEmpty(configuration["Linker__Cluster__NodeId"], configuration["Linker:Cluster:NodeId"], section["NodeId"], $"node-{address}:{GetPort(configuration, section, 5001)}");
        var port = GetPort(configuration, section, 5001);

        return new ClusterStartupOptions
        {
            Mode = mode,
            Role = role,
            NodeId = nodeId,
            NodeName = FirstNonEmpty(configuration["Linker__Cluster__NodeName"], configuration["Linker:Cluster:NodeName"], section["NodeName"], "linker-node"),
            ClusterAddress = address,
            ClusterPort = port,
            LeaderAddress = FirstOrNull(configuration["Linker__Cluster__LeaderAddress"], configuration["Linker:Cluster:LeaderAddress"], section["LeaderAddress"]),
            DataDirectory = FirstNonEmpty(configuration["Linker__Cluster__DataDirectory"], configuration["Linker:Cluster:DataDirectory"], section["DataDirectory"], "data/raft"),
            PublicEndpoint = FirstNonEmpty(configuration["Linker__Cluster__PublicEndpoint"], configuration["Linker:Cluster:PublicEndpoint"], section["PublicEndpoint"], $"http://{address}:{port}"),
            ClusterName = FirstNonEmpty(configuration["Linker__Cluster__ClusterName"], configuration["Linker:Cluster:ClusterName"], section["ClusterName"], "linker-cluster"),
            Bootstrap = GetBool(configuration, section, "Bootstrap", mode.Equals("primary", StringComparison.OrdinalIgnoreCase))
        };
    }

    /// <summary>解析配置并应用命令行参数。</summary>
    /// <param name="configuration">应用配置集合。</param>
    /// <param name="args">进程启动参数。</param>
    /// <returns>规范化后的集群启动配置。</returns>
    public static ClusterStartupOptions Resolve(IConfiguration configuration, string[] args)
    {
        ApplyCommandLine(configuration, args);
        return Resolve(configuration);
    }

    /// <summary>将受支持的命令行参数写入应用配置。</summary>
    /// <param name="configuration">应用配置集合。</param>
    /// <param name="args">进程启动参数。</param>
    public static void ApplyCommandLine(IConfiguration configuration, string[] args)
    {
        if (args.Length == 0)
        {
            return;
        }

        var pairs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg.StartsWith("--", StringComparison.Ordinal))
            {
                var text = arg[2..];
                var split = text.IndexOf('=');
                if (split > 0)
                {
                    pairs[text[..split].Replace('-', '_')] = text[(split + 1)..];
                }
                else if (i + 1 < args.Length && !args[i + 1].StartsWith("-", StringComparison.Ordinal))
                {
                    pairs[text.Replace('-', '_')] = args[++i];
                }
            }
        }

        SetFromAlias(configuration, "Linker:Cluster:Mode", pairs, "Linker_Cluster_Mode", "mode");
        SetFromAlias(configuration, "Linker:Cluster:Role", pairs, "Linker_Cluster_Role", "role");
        SetFromAlias(configuration, "Linker:Cluster:Address", pairs, "Linker_Cluster_Address", "address");
        SetFromAlias(configuration, "Linker:Cluster:Port", pairs, "Linker_Cluster_Port", "port");
        SetFromAlias(configuration, "Linker:Cluster:NodeId", pairs, "Linker_Cluster_NodeId", "node_id", "nodeid");
        SetFromAlias(configuration, "Linker:Cluster:NodeName", pairs, "Linker_Cluster_NodeName", "node_name", "nodename");
        SetFromAlias(configuration, "Linker:Cluster:LeaderAddress", pairs, "Linker_Cluster_LeaderAddress", "leader_address", "leaderaddress", "leader");
        SetFromAlias(configuration, "Linker:Cluster:DataDirectory", pairs, "Linker_Cluster_DataDirectory", "data_directory", "datadirectory");
        SetFromAlias(configuration, "Linker:Cluster:PublicEndpoint", pairs, "Linker_Cluster_PublicEndpoint", "public_endpoint", "publicendpoint");
        SetFromAlias(configuration, "Linker:Cluster:ClusterName", pairs, "Linker_Cluster_ClusterName", "cluster_name", "clustername");
        SetFromAlias(configuration, "Linker:Cluster:Bootstrap", pairs, "Linker_Cluster_Bootstrap", "bootstrap");
    }

    /// <summary>根据别名列表查找并设置配置值。</summary>
    private static void SetFromAlias(IConfiguration configuration, string key, IReadOnlyDictionary<string, string> pairs, params string[] aliases)
    {
        foreach (var alias in aliases)
        {
            if (pairs.TryGetValue(alias, out var value))
            {
                configuration[key] = value;
                return;
            }
        }
    }

    /// <summary>读取并校验集群端口。</summary>
    private static int GetPort(IConfiguration configuration, IConfigurationSection section, int fallback)
    {
        var text = FirstNonEmpty(configuration["Linker__Cluster__Port"], configuration["Linker:Cluster:Port"], section["Port"]);
        return int.TryParse(text, out var port) && port is > 0 and <= 65535 ? port : fallback;
    }

    /// <summary>读取布尔配置，解析失败时返回回退值。</summary>
    private static bool GetBool(IConfiguration configuration, IConfigurationSection section, string key, bool fallback)
    {
        var text = FirstNonEmpty(configuration[$"Linker__Cluster__{key}"], configuration[$"Linker:Cluster:{key}"], section[key]);
        return bool.TryParse(text, out var value) ? value : fallback;
    }

    /// <summary>返回第一个非空配置值；全部为空时返回 null。</summary>
    private static string? FirstOrNull(params string?[] values)
        => values.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));

    /// <summary>返回第一个非空配置值。</summary>
    private static string FirstNonEmpty(params string?[] values)
        => values.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))!;

    /// <summary>按优先级返回第一个非空字符串或回退值。</summary>
    private static string FirstNonEmpty(string? first, string? second, string? third, string fallback)
        => !string.IsNullOrWhiteSpace(first) ? first : !string.IsNullOrWhiteSpace(second) ? second : !string.IsNullOrWhiteSpace(third) ? third : fallback;
}
