using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using DynamicConfigDemo.Attributes;
using Microsoft.Extensions.Configuration;

namespace DynamicConfigDemo.Infrastructure;

public sealed class DynamicConfigManager
{
    private readonly IConfigurationManager  _configuration;
    private readonly ConfigTypeRegistry _registry;
    private readonly IServiceProvider _serviceProvider;

    private readonly JsonSerializerOptions _jsonOptions;

    private readonly object _syncRoot = new();

    public DynamicConfigManager(
        IConfigurationManager  configuration,
        ConfigTypeRegistry registry,
        IServiceProvider serviceProvider)
    {
        _configuration = configuration;
        _registry = registry;
        _serviceProvider = serviceProvider;

        _jsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,

            // 支持 JSON 中数字写成字符串：
            // "ServerPort": "7000"
            NumberHandling =
                JsonNumberHandling.AllowReadingFromString
        };
    }

    public void Update(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException(
                "配置 JSON 根节点必须是对象。");
        }

        lock (_syncRoot)
        {
            foreach (Type configType in _registry.ConfigTypes)
            {
                ConfigSectionAttribute sectionAttribute =
                    configType.GetCustomAttribute<
                        ConfigSectionAttribute>()
                    ?? throw new InvalidOperationException(
                        $"配置类 {configType.Name} 缺少 ConfigSection 特性。");

                JsonProperty? section =
                    FindJsonProperty(
                        root,
                        sectionAttribute.Aliases);

                if (section is null)
                {
                    // 当前配置没有传这个节点，保留旧值
                    continue;
                }

                if (section.Value.Value.ValueKind !=
                    JsonValueKind.Object)
                {
                    throw new InvalidOperationException(
                        $"配置节点 {sectionAttribute.Aliases[0]} 必须是 JSON 对象。");
                }

                object configInstance =
                    _serviceProvider.GetRequiredService(
                        configType);

                UpdateConfigObject(
                    configType,
                    configInstance,
                    section.Value.Value);

                UpdateIConfiguration(
                    configType,
                    section.Value.Value);
            }
        }
    }

    private void UpdateConfigObject(
        Type configType,
        object configInstance,
        JsonElement section)
    {
        PropertyInfo[] properties =
            configType.GetProperties(
                BindingFlags.Public |
                BindingFlags.Instance);

        foreach (PropertyInfo property in properties)
        {
            if (!property.CanWrite)
            {
                continue;
            }

            string[] aliases =
                GetPropertyAliases(property);

            JsonProperty? jsonProperty =
                FindJsonProperty(
                    section,
                    aliases);

            if (jsonProperty is null)
            {
                // JSON 没有此属性，保留原值
                continue;
            }

            object? value =
                ConvertValue(
                    jsonProperty.Value.Value,
                    property.PropertyType);

            property.SetValue(
                configInstance,
                value);
        }
    }

    private void UpdateIConfiguration(
        Type configType,
        JsonElement section)
    {
        ConfigSectionAttribute sectionAttribute =
            configType.GetCustomAttribute<
                ConfigSectionAttribute>()!;

        string sectionName =
            sectionAttribute.Aliases[0];

        PropertyInfo[] properties =
            configType.GetProperties(
                BindingFlags.Public |
                BindingFlags.Instance);

        foreach (PropertyInfo property in properties)
        {
            string[] aliases =
                GetPropertyAliases(property);

            JsonProperty? jsonProperty =
                FindJsonProperty(
                    section,
                    aliases);

            if (jsonProperty is null)
            {
                continue;
            }

            string configurationKey =
                $"{sectionName}:{property.Name}";

            string? value =
                ConvertToConfigurationValue(
                    jsonProperty.Value.Value);

            _configuration[configurationKey] =
                value;
        }
    }

    private static string[] GetPropertyAliases(
        PropertyInfo property)
    {
        ConfigPropertyAttribute? attribute =
            property.GetCustomAttribute<
                ConfigPropertyAttribute>();

        if (attribute is not null &&
            attribute.Aliases.Count > 0)
        {
            return attribute.Aliases.ToArray();
        }

        return [property.Name];
    }

    private static JsonProperty? FindJsonProperty(
        JsonElement jsonObject,
        IEnumerable<string> aliases)
    {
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

    private object? ConvertValue(
        JsonElement value,
        Type targetType)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            if (targetType.IsValueType &&
                Nullable.GetUnderlyingType(targetType) is null)
            {
                throw new InvalidOperationException(
                    $"类型 {targetType.Name} 不允许为空。");
            }

            return null;
        }

        return value.Deserialize(
            targetType,
            _jsonOptions);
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

            _ =>
                value.GetRawText()
        };
    }
}