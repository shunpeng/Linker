using DynamicConfigDemo.Attributes;

namespace DynamicConfigDemo.Config;

[ConfigSection("App")]
public sealed class AppConfig
{
    public string ServerName { get; set; } = string.Empty;
    
    public int ServerPort { get; set; }
}