namespace DynamicConfigDemo.Infrastructure;

public sealed class ConfigValueResolver
{
    private readonly IReadOnlyDictionary<
        string,
        string?> _userValues;

    public ConfigValueResolver(
        IReadOnlyDictionary<
            string,
            string?> userValues)
    {
        _userValues = userValues;
    }

    public string? GetValue(
        string key,
        string? defaultValue = null)
    {
        // 第一优先级：环境变量
        string? environmentValue =
            GetEnvironmentValue(key);

        if (!string.IsNullOrWhiteSpace(
                environmentValue))
        {
            return environmentValue;
        }

        // 第二优先级：user_service-config
        if (_userValues.TryGetValue(
                key,
                out string? userValue) &&
            !string.IsNullOrWhiteSpace(userValue))
        {
            return userValue;
        }

        // 第三优先级：platform 配置中的默认值
        return defaultValue;
    }

    private static string? GetEnvironmentValue(
        string key)
    {
        string? value =
            Environment.GetEnvironmentVariable(key);

        if (!string.IsNullOrWhiteSpace(value))
        {
            return value;
        }

        // App:ServerPort
        // 对应环境变量 App__ServerPort
        string environmentKey =
            key.Replace(
                ":",
                "__",
                StringComparison.Ordinal);

        return Environment.GetEnvironmentVariable(
            environmentKey);
    }
}