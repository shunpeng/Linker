using DynamicConfigDemo.Attributes;

namespace DynamicConfigDemo.Config;

[ConfigSection("Redis")]
public sealed class RedisConfig
{
    [ConfigProperty("Host")]
    public string Host { get; set; } = string.Empty;
}