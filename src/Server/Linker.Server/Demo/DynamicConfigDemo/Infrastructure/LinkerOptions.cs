namespace DynamicConfigDemo.Infrastructure;

public sealed class LinkerOptions
{
    public string UserName { get; set; } = string.Empty;

    public string PassWord { get; set; } = string.Empty;

    public List<string> Servers { get; set; } = [];

    public List<string> Configs { get; set; } = [];

}