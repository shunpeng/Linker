using System;

namespace DynamicConfigDemo.Attributes;

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
public sealed class ConfigPropertyAttribute : Attribute
{
    public ConfigPropertyAttribute(params string[] aliases)
    {
        if (aliases is null || aliases.Length == 0)
        {
            throw new ArgumentException(
                "至少需要配置一个属性名称。",
                nameof(aliases));
        }

        Aliases = aliases;
    }

    public IReadOnlyList<string> Aliases { get; }
}