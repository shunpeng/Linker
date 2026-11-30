using System.Text.Json.Nodes;

namespace DynamicConfigDemo.Infrastructure;

public static class LinkerConfigResolver
{
    public static string Resolve(
        IReadOnlyList<string> configContents)
    {
        if (configContents.Count == 0)
        {
            throw new InvalidOperationException(
                "Linker 没有返回任何配置内容。");
        }

        JsonObject? platformConfig =
            JsonNode.Parse(
                configContents[0])
            as JsonObject;

        if (platformConfig is null)
        {
            throw new InvalidOperationException(
                "第一个 Linker 配置必须是 JSON 对象。");
        }

        Dictionary<string, string?> userValues =
            new(StringComparer.OrdinalIgnoreCase);

        // 约定：
        // 第一个配置是 platform-service-config
        // 后续配置作为业务覆盖配置
        for (int i = 1;
             i < configContents.Count;
             i++)
        {
            JsonNode? userNode =
                JsonNode.Parse(
                    configContents[i]);

            Dictionary<string, string?> values =
                JsonConfigFlattener.Flatten(
                    userNode);

            foreach (
                KeyValuePair<string, string?> item
                in values)
            {
                userValues[item.Key] =
                    item.Value;
            }
        }

        ConfigValueResolver valueResolver =
            new(userValues);

        string platformJson =
            platformConfig.ToJsonString();

        // 先解析 platform 中的占位符
        string resolvedPlatformJson =
            ConfigPlaceholderResolver.Resolve(
                platformJson,
                valueResolver,
                throwOnMissing: true);

        JsonObject resolvedPlatform =
            JsonNode.Parse(
                resolvedPlatformJson)
            as JsonObject
            ?? throw new InvalidOperationException(
                "解析后的 platform 配置不是 JSON 对象。");

        // 再合并后续业务配置
        List<string> allJson =
        [
            resolvedPlatform.ToJsonString(),
            ..configContents.Skip(1)
        ];

        JsonObject finalConfig =
            JsonConfigMerger.Merge(
                allJson);

        // 最后应用环境变量覆盖
        ApplyEnvironmentOverrides(
            finalConfig);

        return finalConfig.ToJsonString();
    }

    private static void ApplyEnvironmentOverrides(
        JsonObject root)
    {
        Dictionary<string, string?> values =
            JsonConfigFlattener.Flatten(root);

        foreach (
            KeyValuePair<string, string?> item
            in values)
        {
            string environmentKey =
                item.Key.Replace(
                    ":",
                    "__",
                    StringComparison.Ordinal);

            string? environmentValue =
                Environment.GetEnvironmentVariable(
                    environmentKey);

            if (string.IsNullOrWhiteSpace(
                    environmentValue))
            {
                continue;
            }

            SetValue(
                root,
                item.Key,
                environmentValue);
        }
    }

    private static void SetValue(
        JsonObject root,
        string key,
        string value)
    {
        string[] parts =
            key.Split(
                ':',
                StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length == 0)
        {
            return;
        }

        JsonObject current =
            root;

        for (int i = 0;
             i < parts.Length - 1;
             i++)
        {
            if (current[parts[i]]
                is not JsonObject child)
            {
                child = new JsonObject();

                current[parts[i]] =
                    child;
            }

            current = child;
        }

        current[parts[^1]] =
            value;
    }
}