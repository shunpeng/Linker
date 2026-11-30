using System.Reflection;
using System.Text.Json;
using DynamicConfigDemo.Attributes;
using DynamicConfigDemo.Config;
using DynamicConfigDemo.Infrastructure;
using Microsoft.Extensions.Configuration;

namespace DynamicConfigDemo.Extensions;

public static class LinkerBuilderExtensions
{
    /// <summary>
    /// 初始化 Linker 配置中心，并返回所有已映射的配置实体。
    /// </summary>
    /// <param name="builder">
    /// ASP.NET Core WebApplicationBuilder。
    /// </param>
    /// <param name="cancellationToken">
    /// 启动取消令牌。
    /// </param>
    /// <returns>
    /// Linker 初始化结果，包含所有已经通过反射创建并映射的配置对象。
    /// </returns>
    public static async Task<LinkerBootstrapResult>
        AddLinkerAsync(
            this WebApplicationBuilder builder,
            CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(builder);

        cancellationToken.ThrowIfCancellationRequested();

        // =====================================================
        // 1. 加载 linker.json
        // =====================================================

        builder.Configuration.AddJsonFile(
            path: "linker.json",
            optional: false,
            reloadOnChange: true);

        // =====================================================
        // 2. 绑定 Linker 启动配置
        // =====================================================

        LinkerOptions linkerOptions =
            new();

        builder.Configuration
            .GetSection("Linker")
            .Bind(linkerOptions);

        ValidateLinkerOptions(
            linkerOptions);

        // =====================================================
        // 3. 增加运行时可写内存配置源
        //
        // 让后续代码可以执行：
        //
        // configuration["App:ServerName"] = "new-value";
        //
        // 这只修改当前进程内的运行时配置，
        // 不会修改 linker.json 文件。
        // =====================================================

        builder.Configuration.AddInMemoryCollection();

        // =====================================================
        // 4. 注册 IConfigurationManager
        // =====================================================

        builder.Services.AddSingleton<
            IConfigurationManager>(
            builder.Configuration);

        // =====================================================
        // 5. 创建 Linker 配置中心客户端
        //
        // 当前使用模拟客户端。
        // 以后替换成真实的 HttpLinkerConfigClient
        // 或 GrpcLinkerConfigClient 即可。
        // =====================================================

        ILinkerConfigClient client = new MockLinkerConfigClient();

        // =====================================================
        // 6. 获取配置中心中的多个配置文件
        //
        // 例如：
        //
        // platform-service-config
        // user_service-config
        // =====================================================

        IReadOnlyList<string> configContents =
            await client.GetConfigsAsync(
                linkerOptions,
                cancellationToken);

        if (configContents.Count == 0)
        {
            throw new InvalidOperationException(
                "Linker 配置中心没有返回任何配置内容。");
        }

        cancellationToken.ThrowIfCancellationRequested();

        // =====================================================
        // 7. 解析、合并配置
        //
        // LinkerConfigResolver 内部负责：
        //
        // - 多个配置文件合并；
        // - 配置占位符解析；
        // - 环境变量覆盖；
        // - 配置优先级处理。
        // =====================================================

        string finalConfigJson = LinkerConfigResolver.Resolve(configContents);

        using JsonDocument document = JsonDocument.Parse(finalConfigJson);

        JsonElement root = document.RootElement.Clone();

        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException(
                "Linker 返回的最终配置必须是 JSON 对象。");
        }

        // =====================================================
        // 8. 扫描配置实体类
        //
        // 只扫描带有 ConfigSectionAttribute 的类型。
        //
        // 没有 ConfigSectionAttribute 的类不会参与配置映射。
        // =====================================================

        Type[] configTypes =
            typeof(AppConfig)
                .Assembly
                .GetTypes()
                .Where(type =>
                    type.IsClass &&
                    !type.IsAbstract &&
                    type.GetCustomAttribute<
                        ConfigSectionAttribute>()
                    is not null)
                .ToArray();

        // =====================================================
        // 9. 创建并映射所有配置实体
        // =====================================================

        Dictionary<Type, object> configInstances = new();

        foreach (Type configType in configTypes)
        {
            cancellationToken.ThrowIfCancellationRequested();

            object configInstance =
                Activator.CreateInstance(
                    configType)
                ?? throw new InvalidOperationException(
                    $"无法创建配置类型：{configType.FullName}");

            // 将最终 JSON 映射到配置实体
            //
            // 例如：
            // JSON App 节点
            //     ↓
            // AppConfig.ServerName
            // AppConfig.ServerPort
            ConfigObjectMapper.Apply(
                root,
                configType,
                configInstance);

            configInstances[configType] =
                configInstance;

            // 将已经映射完成的同一个实例注册为 Singleton
            //
            // 后续业务类注入 AppConfig 时，
            // 拿到的就是这个实例。
            builder.Services.AddSingleton(
                configType,
                configInstance);
        }

        // =====================================================
        // 10. 注册配置类型注册表
        // =====================================================

        builder.Services.AddSingleton(new ConfigTypeRegistry(configTypes));

        // =====================================================
        // 11. 写入运行时 IConfiguration
        // =====================================================

        WriteToConfiguration(
            builder.Configuration,
            root,
            configTypes);

        // =====================================================
        // 12. 注册动态配置管理器
        //
        // 后续通过 Controller 或 gRPC 收到新配置时，
        // 可以调用：
        //
        // DynamicConfigManager.Update(json);
        //
        // 更新已经注入的配置实体对象。
        // =====================================================

        builder.Services.AddSingleton<DynamicConfigManager>();

        // =====================================================
        // 13. 返回所有已经映射的配置实例
        //
        // Linker 不读取 ServerPort，
        // 不调用 UseUrls，
        // 不调用 ConfigureKestrel，
        // 不干预宿主程序的监听方式。
        // =====================================================

        return new LinkerBootstrapResult(configInstances);
    }

    private static void ValidateLinkerOptions(
        LinkerOptions options)
    {
        if (options.Servers is null ||
            options.Servers.Count == 0)
        {
            throw new InvalidOperationException(
                "Linker:Servers 至少需要配置一个 Linker 服务地址。");
        }

        List<string> validServers =
            options.Servers
                .Where(server =>
                    !string.IsNullOrWhiteSpace(server))
                .Select(server =>
                    server.Trim())
                .Distinct(
                    StringComparer.OrdinalIgnoreCase)
                .ToList();

        if (validServers.Count == 0)
        {
            throw new InvalidOperationException(
                "Linker:Servers 中没有有效的服务地址。");
        }

        options.Servers =
            validServers;

        if (options.Configs is null ||
            options.Configs.Count == 0)
        {
            throw new InvalidOperationException(
                "Linker:Configs 至少需要配置一个配置名称。");
        }

        List<string> validConfigs =
            options.Configs
                .Where(config =>
                    !string.IsNullOrWhiteSpace(config))
                .Select(config =>
                    config.Trim())
                .Distinct(
                    StringComparer.OrdinalIgnoreCase)
                .ToList();

        if (validConfigs.Count == 0)
        {
            throw new InvalidOperationException(
                "Linker:Configs 中没有有效的配置名称。");
        }

        options.Configs =
            validConfigs;
    }

    private static void WriteToConfiguration(
        IConfigurationManager configuration,
        JsonElement root,
        IEnumerable<Type> configTypes)
    {
        foreach (Type configType in configTypes)
        {
            ConfigSectionAttribute? sectionAttribute =
                configType.GetCustomAttribute<
                    ConfigSectionAttribute>();

            // 没有 ConfigSection 特性时跳过
            if (sectionAttribute is null)
            {
                continue;
            }

            JsonProperty? section =
                FindJsonProperty(
                    root,
                    sectionAttribute.Aliases);

            // JSON 中没有对应节点时跳过
            if (section is null)
            {
                continue;
            }

            JsonElement sectionElement =
                section.Value.Value;

            if (sectionElement.ValueKind !=
                JsonValueKind.Object)
            {
                continue;
            }

            foreach (JsonProperty property
                     in sectionElement.EnumerateObject())
            {
                string sectionName =
                    sectionAttribute.Aliases[0];

                string configurationKey =
                    $"{sectionName}:{property.Name}";

                configuration[configurationKey] =
                    ConvertToConfigurationValue(
                        property.Value);
            }
        }
    }

    private static JsonProperty? FindJsonProperty(
        JsonElement jsonObject,
        IEnumerable<string> aliases)
    {
        if (jsonObject.ValueKind !=
            JsonValueKind.Object)
        {
            return null;
        }

        foreach (JsonProperty property
                 in jsonObject.EnumerateObject())
        {
            foreach (string alias in aliases)
            {
                if (string.Equals(
                        property.Name,
                        alias,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return property;
                }
            }
        }

        return null;
    }

    private static string? ConvertToConfigurationValue(
        JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.String =>
                value.GetString(),

            JsonValueKind.Number =>
                value.ToString(),

            JsonValueKind.True =>
                bool.TrueString,

            JsonValueKind.False =>
                bool.FalseString,

            JsonValueKind.Null =>
                null,

            // 数组或复杂对象保存为原始 JSON 文本
            _ =>
                value.GetRawText()
        };
    }
}

/// <summary>
/// Linker 初始化结果。
/// </summary>
public sealed class LinkerBootstrapResult
{
    private readonly IReadOnlyDictionary<
        Type,
        object> _configurations;

    public LinkerBootstrapResult(
        IReadOnlyDictionary<
            Type,
            object> configurations)
    {
        _configurations =
            new Dictionary<Type, object>(
                configurations);
    }

    /// <summary>
    /// 获取所有已经映射的配置对象。
    /// </summary>
    public IReadOnlyDictionary<
        Type,
        object> Configurations =>
        _configurations;

    /// <summary>
    /// 尝试按照类型获取配置对象。
    /// </summary>
    public bool TryGet<T>(
        out T? configuration)
        where T : class
    {
        if (_configurations.TryGetValue(
                typeof(T),
                out object? value) &&
            value is T typedValue)
        {
            configuration =
                typedValue;

            return true;
        }

        configuration =
            null;

        return false;
    }

    /// <summary>
    /// 按类型获取配置对象。
    /// 如果配置类型不存在，则抛出异常。
    /// </summary>
    public T Get<T>()
        where T : class
    {
        if (TryGet<T>(
                out T? configuration) &&
            configuration is not null)
        {
            return configuration;
        }

        throw new InvalidOperationException(
            $"Linker 中没有找到配置类型：{typeof(T).FullName}");
    }
}