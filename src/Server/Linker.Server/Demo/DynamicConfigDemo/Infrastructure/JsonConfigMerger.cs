using System.Text.Json.Nodes;

namespace DynamicConfigDemo.Infrastructure;

public static class JsonConfigMerger
{
    /// <summary>
    /// 按传入顺序合并多个 JSON。
    /// 后面的 JSON 会覆盖前面的同名属性。
    /// </summary>
    public static JsonObject Merge(
        IEnumerable<string> jsonContents)
    {
        JsonObject result = new();

        foreach (string content in jsonContents)
        {
            if (string.IsNullOrWhiteSpace(content))
            {
                continue;
            }

            JsonNode? node =
                JsonNode.Parse(content);

            if (node is not JsonObject source)
            {
                throw new InvalidOperationException(
                    "Linker 配置内容必须是 JSON 对象。");
            }

            MergeObject(
                result,
                source);
        }

        return result;
    }

    private static void MergeObject(
        JsonObject target,
        JsonObject source)
    {
        foreach (
            KeyValuePair<string, JsonNode?> item
            in source)
        {
            if (item.Value is JsonObject sourceObject &&
                target[item.Key] is JsonObject targetObject)
            {
                MergeObject(
                    targetObject,
                    sourceObject);

                continue;
            }

            target[item.Key] =
                item.Value?.DeepClone();
        }
    }
}