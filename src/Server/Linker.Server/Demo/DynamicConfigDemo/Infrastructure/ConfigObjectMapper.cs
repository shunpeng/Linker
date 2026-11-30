using System.Globalization;
using System.Reflection;
using System.Text.Json;
using DynamicConfigDemo.Attributes;

namespace DynamicConfigDemo.Infrastructure;

public static class ConfigObjectMapper
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,

        // 允许将 JSON 中的数字字符串转换为数字类型
        // 例如：
        // "ServerPort": "7080"
        NumberHandling =
            System.Text.Json.Serialization.JsonNumberHandling
                .AllowReadingFromString
    };

    /// <summary>
    /// 将 JSON 中与配置类对应的节点映射到配置实体对象。
    /// </summary>
    /// <param name="root">完整配置 JSON。</param>
    /// <param name="configType">配置实体类型。</param>
    /// <param name="configInstance">已经创建好的配置实体实例。</param>
    public static void Apply(
        JsonElement root,
        Type configType,
        object configInstance)
    {
        ArgumentNullException.ThrowIfNull(configInstance);

        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException(
                "配置 JSON 根节点必须是对象。");
        }

        // 没有 ConfigSection 特性时，直接跳过
        ConfigSectionAttribute? sectionAttribute =
            configType.GetCustomAttribute<
                ConfigSectionAttribute>();

        if (sectionAttribute is null)
        {
            return;
        }

        // 查找配置节点，例如 App、Redis、SqlConnection
        JsonProperty? section =
            FindJsonProperty(
                root,
                sectionAttribute.Aliases);

        // JSON 中没有对应节点时，直接跳过
        // 当前实体对象保持默认值或之前已经存在的值
        if (section is null)
        {
            return;
        }

        JsonElement sectionElement =
            section.Value.Value;

        if (sectionElement.ValueKind !=
            JsonValueKind.Object)
        {
            throw new InvalidOperationException(
                $"配置节点 " +
                $"{string.Join(", ", sectionAttribute.Aliases)} " +
                "必须是 JSON 对象。");
        }

        PropertyInfo[] properties =
            configType.GetProperties(
                BindingFlags.Public |
                BindingFlags.Instance);

        foreach (PropertyInfo property in properties)
        {
            // 跳过索引器
            if (property.GetIndexParameters().Length > 0)
            {
                continue;
            }

            // 只处理可写属性
            if (!property.CanWrite)
            {
                continue;
            }

            string[] propertyAliases =
                GetPropertyAliases(property);

            // 查找 JSON 中对应的属性
            JsonProperty? jsonProperty =
                FindJsonProperty(
                    sectionElement,
                    propertyAliases);

            // JSON 中没有这个属性时，保留原值
            if (jsonProperty is null)
            {
                continue;
            }

            try
            {
                object? value =
                    ConvertValue(
                        jsonProperty.Value.Value,
                        property.PropertyType);

                property.SetValue(
                    configInstance,
                    value);
            }
            catch (Exception ex)
                when (ex is JsonException ||
                      ex is FormatException ||
                      ex is InvalidCastException ||
                      ex is OverflowException)
            {
                throw new InvalidOperationException(
                    $"配置属性 {configType.Name}." +
                    $"{property.Name} 的值无效。"
                    + $"JSON 属性名：{jsonProperty.Value.Name}，"
                    + $"目标类型：{property.PropertyType.Name}。",
                    ex);
            }
        }
    }

    /// <summary>
    /// 获取配置属性允许使用的 JSON 名称。
    /// </summary>
    private static string[] GetPropertyAliases(
        PropertyInfo property)
    {
        ConfigPropertyAttribute? propertyAttribute =
            property.GetCustomAttribute<
                ConfigPropertyAttribute>();

        if (propertyAttribute is not null &&
            propertyAttribute.Aliases.Count > 0)
        {
            return propertyAttribute.Aliases.ToArray();
        }

        // 没有 ConfigProperty 特性时，
        // 默认使用 C# 属性名。
        return [property.Name];
    }

    /// <summary>
    /// 在 JSON 对象中按照别名查找属性，大小写不敏感。
    /// </summary>
    private static JsonProperty? FindJsonProperty(
        JsonElement jsonObject,
        IEnumerable<string> aliases)
    {
        if (jsonObject.ValueKind !=
            JsonValueKind.Object)
        {
            return null;
        }

        foreach (JsonProperty jsonProperty
                 in jsonObject.EnumerateObject())
        {
            foreach (string alias in aliases)
            {
                if (string.Equals(
                        jsonProperty.Name,
                        alias,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return jsonProperty;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// 将 JsonElement 转换为目标属性类型。
    /// </summary>
    private static object? ConvertValue(
        JsonElement value,
        Type targetType)
    {
        // 处理 Nullable<T>
        Type actualType =
            Nullable.GetUnderlyingType(targetType)
            ?? targetType;

        // 处理 null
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

        // string
        if (actualType == typeof(string))
        {
            return value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : value.ToString();
        }

        // bool
        if (actualType == typeof(bool))
        {
            return ConvertBoolean(value);
        }

        // byte
        if (actualType == typeof(byte))
        {
            return ConvertNumber<byte>(value);
        }

        // short
        if (actualType == typeof(short))
        {
            return ConvertNumber<short>(value);
        }

        // int
        if (actualType == typeof(int))
        {
            return ConvertNumber<int>(value);
        }

        // long
        if (actualType == typeof(long))
        {
            return ConvertNumber<long>(value);
        }

        // float
        if (actualType == typeof(float))
        {
            return ConvertNumber<float>(value);
        }

        // double
        if (actualType == typeof(double))
        {
            return ConvertNumber<double>(value);
        }

        // decimal
        if (actualType == typeof(decimal))
        {
            return ConvertNumber<decimal>(value);
        }

        // Guid
        if (actualType == typeof(Guid))
        {
            return ConvertGuid(value);
        }

        // DateTime
        if (actualType == typeof(DateTime))
        {
            return ConvertDateTime(value);
        }

        // DateTimeOffset
        if (actualType == typeof(DateTimeOffset))
        {
            return ConvertDateTimeOffset(value);
        }

        // 枚举
        if (actualType.IsEnum)
        {
            return ConvertEnum(
                value,
                actualType);
        }

        // 数组、List<T>、Dictionary<TKey,TValue>、
        // 复杂对象等交给 System.Text.Json
        return value.Deserialize(
            targetType,
            JsonOptions);
    }

    private static bool ConvertBoolean(
        JsonElement value)
    {
        if (value.ValueKind ==
            JsonValueKind.True ||
            value.ValueKind ==
            JsonValueKind.False)
        {
            return value.GetBoolean();
        }

        if (value.ValueKind ==
            JsonValueKind.String &&
            bool.TryParse(
                value.GetString(),
                out bool result))
        {
            return result;
        }

        throw new FormatException(
            $"无法将 JSON 值 {value} 转换为 Boolean。");
    }


    private static T ConvertNumber<T>(
        JsonElement value)
        where T : IParsable<T>
    {
        string text =
            value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? string.Empty
                : value.ToString();

        if (T.TryParse(
                text,
                CultureInfo.InvariantCulture,
                out T? result))
        {
            return result;
        }

        throw new FormatException(
            $"无法将 JSON 值 {text} 转换为 {typeof(T).Name}。");
    }

    private static Guid ConvertGuid(
        JsonElement value)
    {
        string text =
            value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? string.Empty
                : value.ToString();

        if (Guid.TryParse(
                text,
                out Guid result))
        {
            return result;
        }

        throw new FormatException(
            $"无法将 JSON 值 {text} 转换为 Guid。");
    }

    private static DateTime ConvertDateTime(
        JsonElement value)
    {
        string text =
            value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? string.Empty
                : value.ToString();

        if (DateTime.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out DateTime result))
        {
            return result;
        }

        throw new FormatException(
            $"无法将 JSON 值 {text} 转换为 DateTime。");
    }

    private static DateTimeOffset ConvertDateTimeOffset(
        JsonElement value)
    {
        string text =
            value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? string.Empty
                : value.ToString();

        if (DateTimeOffset.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out DateTimeOffset result))
        {
            return result;
        }

        throw new FormatException(
            $"无法将 JSON 值 {text} 转换为 DateTimeOffset。");
    }

    private static object ConvertEnum(
        JsonElement value,
        Type enumType)
    {
        if (value.ValueKind ==
            JsonValueKind.String)
        {
            string enumName =
                value.GetString() ?? string.Empty;

            if (Enum.TryParse(
                    enumType,
                    enumName,
                    ignoreCase: true,
                    out object? enumValue))
            {
                return enumValue;
            }

            throw new FormatException(
                $"无法将 JSON 值 {enumName} " +
                $"转换为枚举 {enumType.Name}。");
        }

        if (value.ValueKind ==
            JsonValueKind.Number)
        {
            object numericValue =
                value.Deserialize(
                    Enum.GetUnderlyingType(enumType),
                    JsonOptions)!;

            return Enum.ToObject(
                enumType,
                numericValue);
        }

        throw new FormatException(
            $"无法将 JSON 值 {value} 转换为枚举 {enumType.Name}。");
    }
}