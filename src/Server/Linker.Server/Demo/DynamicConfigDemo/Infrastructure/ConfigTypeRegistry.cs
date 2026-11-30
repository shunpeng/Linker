namespace DynamicConfigDemo.Infrastructure;

public sealed class ConfigTypeRegistry
{
    public ConfigTypeRegistry(
        IReadOnlyCollection<Type> configTypes)
    {
        ConfigTypes = configTypes;
    }

    public IReadOnlyCollection<Type> ConfigTypes { get; }
}