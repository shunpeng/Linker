using Linker.Server.Memory;

namespace Linker.Server.Services;

/// <summary>协调内存缓存与 SQLite 持久化的业务数据控制器。</summary>
public sealed class MemoryServiceController
{
    private readonly MemoryRegistry _memoryRegistry;
    private readonly SystemInitializationService _systemInitializationService;

    /// <summary>初始化内存控制器。</summary>
    public MemoryServiceController(MemoryRegistry memoryRegistry, SystemInitializationService systemInitializationService)
    {
        _memoryRegistry = memoryRegistry;
        _systemInitializationService = systemInitializationService;
    }

    /// <summary>
    /// 注册或更新一个服务实例，并同步到持久化存储。
    /// </summary>
    public void RegisterServiceInstance(string serviceName, string instanceId, string nodeAddress, int port, string status = "active", bool persistToDatabase = true)
    {
        var services = _memoryRegistry.GetServices();
        var service = services.FirstOrDefault(x => x.Name == serviceName);

        if (service is null)
        {
            service = new ServiceSnapshot
            {
                Name = serviceName,
                Status = status == "offline" ? "offline" : "active",
                LastUpdated = DateTimeOffset.UtcNow,
                Instances = new List<ServiceInstanceSnapshot>()
            };
        }

        var instance = service.Instances.FirstOrDefault(x => x.InstanceId == instanceId);
        if (instance is null)
        {
            service.Instances.Add(new ServiceInstanceSnapshot
            {
                InstanceId = instanceId,
                ServiceName = serviceName,
                NodeAddress = nodeAddress,
                Port = port,
                Status = status,
                LastHeartbeat = DateTimeOffset.UtcNow
            });
        }
        else
        {
            instance.NodeAddress = nodeAddress;
            instance.Port = port;
            instance.Status = status;
            instance.LastHeartbeat = DateTimeOffset.UtcNow;
        }

        service.LastUpdated = DateTimeOffset.UtcNow;
        _memoryRegistry.UpsertService(service);

        if (persistToDatabase)
        {
            _ = _systemInitializationService.UpsertServiceRegistrationAsync(serviceName, instanceId, nodeAddress, port, status).GetAwaiter().GetResult();
        }
    }

    public bool MarkServiceInstanceOffline(string serviceName, string instanceId)
    {
        var service = _memoryRegistry.GetService(serviceName);
        if (service is null)
        {
            return false;
        }

        var instance = service.Instances.FirstOrDefault(x => x.InstanceId == instanceId);
        if (instance is null)
        {
            return false;
        }

        instance.Status = "offline";
        instance.LastHeartbeat = DateTimeOffset.UtcNow;
        service.LastUpdated = DateTimeOffset.UtcNow;
        if (service.Instances.All(x => x.Status == "offline"))
        {
            service.Status = "offline";
        }
        _memoryRegistry.UpsertService(service);
        _ = _systemInitializationService.MarkServiceRegistrationOfflineAsync(serviceName, instanceId).GetAwaiter().GetResult();
        return true;
    }

    /// <summary>获取所有内存中的服务快照。</summary>
    public IReadOnlyCollection<ServiceSnapshot> GetServices() => _memoryRegistry.GetServices();

    /// <summary>缓存优先读取服务；缓存为空时从数据库恢复并回填缓存。</summary>
    public async Task<IReadOnlyCollection<ServiceSnapshot>> GetServicesAsync()
    {
        var cached = _memoryRegistry.GetServices();
        if (cached.Count > 0)
        {
            return cached;
        }

        var records = await _systemInitializationService.GetStoredServiceRegistrationsAsync();
        foreach (var record in records)
        {
            RegisterServiceInstance(
                record.ServiceName,
                record.InstanceId,
                record.NodeAddress,
                record.Port,
                record.Status,
                persistToDatabase: false);
        }

        return _memoryRegistry.GetServices();
    }

    /// <summary>发布配置到内存和持久化存储。</summary>
    public void UpsertConfig(string serviceName, string configKey, string payload, long version)
    {
        var config = new ConfigSnapshot
        {
            ServiceName = serviceName,
            Key = configKey,
            Version = version > 0 ? version : 1,
            Payload = payload,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        _memoryRegistry.UpsertConfig(config);
        _ = _systemInitializationService.UpsertConfigRecordAsync(serviceName, configKey, payload, version).GetAwaiter().GetResult();
    }

    /// <summary>读取指定版本的配置，必要时从持久化存储恢复到内存。</summary>
    public ConfigSnapshot? GetConfig(string serviceName, string configKey, long version)
    {
        var config = _memoryRegistry.GetConfig(serviceName, configKey, version);
        if (config is not null)
        {
            return config;
        }

        var persisted = _systemInitializationService.GetStoredConfigAsync(serviceName, configKey, version).GetAwaiter().GetResult();
        if (persisted is null)
        {
            return null;
        }

        var hydrated = new ConfigSnapshot
        {
            ServiceName = persisted.ServiceName,
            Key = persisted.ConfigKey,
            Version = persisted.Version,
            Payload = persisted.Payload,
            UpdatedAt = persisted.UpdatedAt
        };

        _memoryRegistry.UpsertConfig(hydrated);
        return hydrated;
    }

    /// <summary>注册集群节点的展示和发现信息。</summary>
    public void RegisterClusterNode(string id, string address, int port, string role, bool isDefault)
    {
        _memoryRegistry.UpsertClusterNode(new ClusterNodeSnapshot
        {
            Id = id,
            Address = address,
            Port = port,
            Role = role,
            Status = "active",
            IsDefault = isDefault
        });
    }
}
