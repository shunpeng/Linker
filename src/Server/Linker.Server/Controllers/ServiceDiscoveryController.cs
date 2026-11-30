using Linker.Server.Repositories;
using Linker.Server.Services;
using Microsoft.AspNetCore.Mvc;

namespace Linker.Server.Controllers;

/// <summary>提供服务注册发现的缓存优先查询接口。</summary>
[ApiController]
[Route("api/service-discovery")]
public sealed class ServiceDiscoveryController : ControllerBase
{
    private readonly MemoryServiceController _memoryServiceController;
    private readonly SystemRepository _repository;

    public ServiceDiscoveryController(MemoryServiceController memoryServiceController, SystemRepository repository)
    {
        _memoryServiceController = memoryServiceController;
        _repository = repository;
    }

    [HttpGet]
    public async Task<IActionResult> GetServices()
    {
        var services = await _memoryServiceController.GetServicesAsync();
        if (services.Count == 0)
        {
            var records = await _repository.GetServiceRegistrationsAsync();
            foreach (var record in records)
            {
                _memoryServiceController.RegisterServiceInstance(
                    record.ServiceName,
                    record.InstanceId,
                    record.NodeAddress,
                    record.Port,
                    record.Status,
                    persistToDatabase: false);
            }
            services = _memoryServiceController.GetServices();
        }
        var result = services.Select(service => new
        {
            id = service.Name,
            name = service.Name,
            @namespace = "default",
            status = service.Instances.Any(x => x.Status == "active") ? "open" : "closed",
            instanceCount = service.Instances.Count,
            description = $"{service.Name} 服务实例",
            microservices = service.Instances.Select(x => x.InstanceId).Distinct().ToArray(),
            instances = service.Instances.Select(instance => new
            {
                id = instance.InstanceId,
                ip = instance.NodeAddress,
                port = instance.Port,
                status = instance.Status == "active" ? "open" : "closed",
                health = instance.Status == "active" ? "healthy" : "warning",
                lastHeartbeat = instance.LastHeartbeat
            }),
            lastHeartbeat = service.LastUpdated
        });

        return Ok(result);
    }

    [HttpPost("{serviceName}/{instanceId}/disconnect")]
    public async Task<IActionResult> Disconnect(string serviceName, string instanceId)
    {
        var changed = _memoryServiceController.MarkServiceInstanceOffline(serviceName, instanceId);
        await _repository.MarkServiceInstanceOfflineAsync(serviceName, instanceId);
        return Ok(new { success = changed });
    }
}
