using System.Text.Json;

namespace DynamicConfigDemo.Infrastructure;

public sealed class MockRemoteConfigClient
{
    public Task<JsonDocument> GetConfigAsync(
        string remoteConfigUrl,
        int timeoutSeconds,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        const string json = """
        {
          "App": {
            "ServerName": "DynamicConfigDemo",
            "ServerPort": 7080
          }        
        }
        """;

        JsonDocument document =
            JsonDocument.Parse(json);

        return Task.FromResult(document);
    }
}