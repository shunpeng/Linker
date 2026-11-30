using System.Text.Json;
using System.Text.RegularExpressions;

namespace Linker.Server.Services;

/// <summary>解析配置 JSON 中的参数占位符，支持环境变量、嵌套配置和业务参数。</summary>
public sealed class ConfigParameterResolver
{
    private static readonly Regex PlaceholderRegex = new(@"\$\{([^}]+)\}|\{\{([^}]+)\}\}", RegexOptions.Compiled);

    /// <summary>解析配置内容中的占位符，优先使用参数表，再读取环境变量。</summary>
    public static JsonElement Resolve(JsonElement value, IReadOnlyDictionary<string, string?> parameters)
    {
        var text = value.GetRawText();
        var resolved = PlaceholderRegex.Replace(text, match =>
        {
            var key = (match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value).Trim();
            if (parameters.TryGetValue(key, out var parameter) && parameter is not null)
            {
                return EscapeJsonString(parameter);
            }

            var environmentKey = key.Replace(':', '_').Replace('.', '_');
            var environmentValue = Environment.GetEnvironmentVariable(environmentKey)
                ?? Environment.GetEnvironmentVariable(key.Replace('.', '_'));
            return environmentValue is null ? match.Value : EscapeJsonString(environmentValue);
        });

        try
        {
            return JsonSerializer.Deserialize<JsonElement>(resolved);
        }
        catch
        {
            return value;
        }
    }

    private static string EscapeJsonString(string value)
        => JsonSerializer.Serialize(value).Trim('"').Replace("\\", "\\\\").Replace("\"", "\\\"");
}
