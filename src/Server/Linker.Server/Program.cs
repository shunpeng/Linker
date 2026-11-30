using DotNext.Net.Cluster.Consensus.Raft;
using DotNext.Net.Cluster.Consensus.Raft.Http;
using DotNext.Net.Cluster.Consensus.Raft.StateMachine;
using DotNext.Net.Cluster.Consensus.Raft.Membership;
using Linker.Server.Memory;
using Linker.Server.Services;
using Linker.Server.Repositories;
using Scalar.AspNetCore;

// 创建主机构建器：读取 appsettings、环境变量、命令行参数，并准备依赖注入容器。
var builder = WebApplication.CreateBuilder(args);

// ==================================================
// ASP.NET Core 应用与依赖注入配置
// ==================================================

builder.JoinCluster((config, configuration, _) =>
{
    // 解析节点启动参数并加入 DotNext Raft 集群。
    var startup = ClusterStartupOptions.Resolve(configuration, args);
    config.ColdStart = startup.Bootstrap;
    config.PublicEndPoint = new Uri(startup.PublicEndpoint);
});

builder.Services.AddControllers();
builder.Services.AddCors(options =>
{
    options.AddPolicy("LinkerFront", policy => policy
        .AllowAnyOrigin()
        .AllowAnyHeader()
        .AllowAnyMethod());
});
builder.Services.AddGrpc();
builder.Services.AddSingleton<MemoryRegistry>();
builder.Services.AddSingleton<MemoryServiceController>();
builder.Services.AddSingleton<ClusterRegistry>();
builder.Services.AddSingleton<ServiceRegistry>();
builder.Services.AddSingleton<ConfigStore>();
builder.Services.AddSingleton<ReconnectPolicy>();
builder.Services.AddSingleton<StreamConnectionManager>();
builder.Services.AddSingleton<SystemInitializationService>();
builder.Services.AddHostedService<ServerLifecycleService>();
builder.Services.AddSingleton(sp =>
    ClusterStartupOptions.Resolve(sp.GetRequiredService<IConfiguration>(), args));
builder.Services.AddOpenApi(); // Register ASP.NET Core OpenAPI service
builder.Services.AddSingleton<RaftRepository>();
builder.Services.AddSingleton<SystemRepository>();
builder.Services.AddSingleton<DatabaseInitializer>();

// ==================================================
// Raft 集群配置
// ==================================================

var startup = ClusterStartupOptions.Resolve(builder.Configuration, args);
var raftDataDirectory = Path.GetFullPath(startup.DataDirectory);
Directory.CreateDirectory(raftDataDirectory);

RaftClusterConfiguration.UseStateMachine<LinkerRaftStateMachine>(builder.Services, new WriteAheadLog.Options
{
    Location = raftDataDirectory
});
RaftClusterConfiguration.ConfigureCluster<LinkerClusterMemberLifetime>(builder.Services);
var memberConfigFile = Path.Combine(Path.GetDirectoryName(raftDataDirectory) ?? Directory.GetCurrentDirectory(), "cluster-config.bin");
RaftClusterConfiguration.UsePersistentConfigurationStorage(builder.Services, memberConfigFile);
builder.Services.AddSingleton(new DirectoryInfo(raftDataDirectory));

var app = builder.Build();

// ==================================================
// 应用启动
// ==================================================

var systemInitializer = app.Services.GetRequiredService<SystemInitializationService>();
var memoryServiceController = app.Services.GetRequiredService<MemoryServiceController>();
var clusterRegistry = app.Services.GetRequiredService<ClusterRegistry>();

// 启动前按配置初始化数据库，然后预热内存注册表和持久化的 Raft 状态。
await systemInitializer.EnsureDatabaseReadyAsync();
await app.Services.GetRequiredService<DatabaseInitializer>().InitializeAsync();
await systemInitializer.WarmUpMemoryAsync(memoryServiceController);
await systemInitializer.WarmUpRaftStateAsync(clusterRegistry);

app.UseCors("LinkerFront");
app.MapGrpcService<LinkerClusterService>();
app.MapControllers();
app.MapGet("/healthz", () => Results.Ok(new { status = "healthy" }));
app.MapGet("/", () => "Linker gRPC server running");
app.MapOpenApi();
app.MapScalarApiReference("/scalar", options =>
{
    options.WithTitle("Linker API Reference");
    options.WithTheme(ScalarTheme.Purple);
});

app.Run();

// 注册 MVC 控制器、跨域策略、gRPC、内存注册表、数据库仓储及应用生命周期服务。
// 使用独立数据目录保存 WAL/状态机日志，并持久化 DotNext 集群成员配置。
// 映射跨域、gRPC、REST、健康检查、OpenAPI 和 Scalar 文档端点。
