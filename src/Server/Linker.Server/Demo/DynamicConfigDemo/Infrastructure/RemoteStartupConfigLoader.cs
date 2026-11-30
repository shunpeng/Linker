using System.Text.Json;

namespace DynamicConfigDemo.Infrastructure;

public static class RemoteStartupConfigLoader
{
    public static int GetServerPort(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException(
                "远程配置 JSON 根节点必须是对象。");
        }

        JsonProperty? appSection =
            FindProperty(
                root,
                "App",
                "Application");

        if (appSection is null)
        {
            throw new InvalidOperationException(
                "远程配置中缺少 App 节点。");
        }

        if (appSection.Value.Value.ValueKind !=
            JsonValueKind.Object)
        {
            throw new InvalidOperationException(
                "App 节点必须是 JSON 对象。");
        }

        JsonProperty? portProperty =
            FindProperty(
                appSection.Value.Value,
                "ServerPort",
                "server-port",
                "Server-port",
                "Serveer-port");

        if (portProperty is null)
        {
            throw new InvalidOperationException(
                "远程配置中缺少 App.Serveer-port。");
        }

        int port;

        if (portProperty.Value.Value.ValueKind ==
            JsonValueKind.Number)
        {
            if (!portProperty.Value.Value.TryGetInt32(
                    out port))
            {
                throw new InvalidOperationException(
                    "App.Serveer-port 不是有效的整数。");
            }
        }
        else if (portProperty.Value.Value.ValueKind ==
                 JsonValueKind.String)
        {
            if (!int.TryParse(
                    portProperty.Value.Value.GetString(),
                    out port))
            {
                throw new InvalidOperationException(
                    "App.Serveer-port 不是有效的整数。");
            }
        }
        else
        {
            throw new InvalidOperationException(
                "App.Serveer-port 必须是数字或数字字符串。");
        }

        if (port is < 1 or > 65535)
        {
            throw new InvalidOperationException(
                $"端口 {port} 无效，端口范围必须是 1 到 65535。");
        }

        return port;
    }

    private static JsonProperty? FindProperty(JsonElement jsonObject, params string[] aliases)
    {
        foreach (JsonProperty property
                 in jsonObject.EnumerateObject())
        {
            foreach (string alias in aliases)
            {
                if (string.Equals(
                        property.Name,
                        alias,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return property;
                }
            }
        }

        return null;
    }
}