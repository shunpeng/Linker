using System.Text.Json.Nodes;

namespace DynamicConfigDemo.Infrastructure;

public static class JsonConfigFlattener
{
    public static Dictionary<string, string?>
        Flatten(JsonNode? node)
    {
        Dictionary<string, string?> result =
            new(StringComparer.OrdinalIgnoreCase);

        FlattenNode(
            node,
            prefix: null,
            result);

        return result;
    }

    private static void FlattenNode(
        JsonNode? node,
        string? prefix,
        Dictionary<string, string?> result)
    {
        if (node is null)
        {
            if (!string.IsNullOrWhiteSpace(prefix))
            {
                result[prefix] = null;
            }

            return;
        }

        if (node is JsonObject jsonObject)
        {
            foreach (
                KeyValuePair<string, JsonNode?> item
                in jsonObject)
            {
                string key =
                    string.IsNullOrWhiteSpace(prefix)
                        ? item.Key
                        : $"{prefix}:{item.Key}";

                FlattenNode(
                    item.Value,
                    key,
                    result);
            }

            return;
        }

        if (node is JsonArray)
        {
            if (!string.IsNullOrWhiteSpace(prefix))
            {
                result[prefix] =
                    node.ToJsonString();
            }

            return;
        }

        if (!string.IsNullOrWhiteSpace(prefix))
        {
            result[prefix] =
                node.ToString();
        }
    }
}