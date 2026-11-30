using DynamicConfigDemo.Config;

namespace DynamicConfigDemo.Services;

public sealed class DemoService
{
    private readonly AppConfig _appConfig;
    private readonly SqlConnectionConfig _sqlConfig;
    private readonly RedisConfig _redisConfig;

    public DemoService(
        AppConfig appConfig,
        SqlConnectionConfig sqlConfig,
        RedisConfig redisConfig)
    {
        _appConfig = appConfig;
        _sqlConfig = sqlConfig;
        _redisConfig = redisConfig;
    }

    public object GetCurrentConfig()
    {
        return new
        {
            _appConfig,
            _sqlConfig,
            _redisConfig
        };
    }
}