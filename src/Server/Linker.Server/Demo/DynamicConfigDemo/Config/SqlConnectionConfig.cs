using DynamicConfigDemo.Attributes;

namespace DynamicConfigDemo.Config;

[ConfigSection("SqlConnection")]
public sealed class SqlConnectionConfig
{
    public string ConnectionString { get; set; } = string.Empty;
}