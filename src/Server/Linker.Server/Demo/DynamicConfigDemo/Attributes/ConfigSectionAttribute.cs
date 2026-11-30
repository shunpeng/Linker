using System;

namespace DynamicConfigDemo.Attributes;

[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class ConfigSectionAttribute : Attribute
{
    public ConfigSectionAttribute(params string[] aliases)
    {
        if (aliases is null || aliases.Length == 0)
        {
            throw new ArgumentException(
                "至少需要配置一个节点名称。",
                nameof(aliases));
        }

        Aliases = aliases;
    }

    public IReadOnlyList<string> Aliases { get; }
}