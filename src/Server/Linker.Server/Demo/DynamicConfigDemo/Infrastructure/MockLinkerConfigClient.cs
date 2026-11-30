namespace DynamicConfigDemo.Infrastructure;

public sealed class MockLinkerConfigClient
    : ILinkerConfigClient
{
    public Task<IReadOnlyList<string>> GetConfigsAsync(
        LinkerOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        cancellationToken.ThrowIfCancellationRequested();

        List<string> result = [];

        foreach (string configName in options.Configs)
        {
            if (string.Equals(
                    configName,
                    "platform-service-config",
                    StringComparison.OrdinalIgnoreCase))
            {
                result.Add(
                    """
                    {
                      "App": {
                        "ServerName": "${App:ServerName|platform-service}",
                        "ServerPort": "${App:ServerPort|7080}"
                      },
                      "Redis": {
                        "Host": "${Redis:Host|localhost:6379}"
                      }
                    }
                    """);

                continue;
            }

            if (string.Equals(
                    configName,
                    "user_service-config",
                    StringComparison.OrdinalIgnoreCase))
            {
                result.Add(
                    """
                    {
                      "App": {
                        "ServerName": "user-server",
                        "ServerPort": 7080
                      }
                    }
                    """);

                continue;
            }

            // 暂时找不到的配置返回空对象。
            // 如果你希望配置名称错误时立即失败，
            // 可以改成 throw。
            result.Add("{}");
        }

        return Task.FromResult<
            IReadOnlyList<string>>(result);
    }
}