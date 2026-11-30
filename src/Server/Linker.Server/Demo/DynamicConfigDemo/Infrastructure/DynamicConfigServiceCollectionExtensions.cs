using System.Reflection;
using DynamicConfigDemo.Attributes;
using Microsoft.Extensions.DependencyInjection;

namespace DynamicConfigDemo.Infrastructure;

public static class DynamicConfigServiceCollectionExtensions
{
    public static IServiceCollection AddDynamicConfigs(
        this IServiceCollection services,
        Assembly assembly)
    {
        Type[] configTypes = assembly
            .GetTypes()
            .Where(type =>
                type.IsClass &&
                !type.IsAbstract &&
                type.GetCustomAttribute<
                    ConfigSectionAttribute>() is not null)
            .ToArray();

        foreach (Type configType in configTypes)
        {
            // 配置实体注册为 Singleton
            services.AddSingleton(configType);
        }

        services.AddSingleton(
            new ConfigTypeRegistry(configTypes));

        // 注册配置管理器
        services.AddSingleton<
            DynamicConfigManager>();

        return services;
    }
}