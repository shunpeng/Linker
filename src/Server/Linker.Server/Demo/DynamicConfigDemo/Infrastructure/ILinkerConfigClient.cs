namespace DynamicConfigDemo.Infrastructure;

public interface ILinkerConfigClient
{
    Task<IReadOnlyList<string>> GetConfigsAsync(
        LinkerOptions options,
        CancellationToken cancellationToken = default);
}