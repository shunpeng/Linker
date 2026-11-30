using System.Text.RegularExpressions;

namespace DynamicConfigDemo.Infrastructure;

public static partial class ConfigPlaceholderResolver
{
    private const int MaxResolveRounds = 10;

    [GeneratedRegex(
        @"\$\{(?<key>[^{}|]+)(\|(?<default>[^{}]*))?\}",
        RegexOptions.Compiled)]
    private static partial Regex PlaceholderRegex();

    public static string Resolve(
        string content,
        ConfigValueResolver valueResolver,
        bool throwOnMissing = true)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(valueResolver);

        string result = content;

        for (int round = 0;
             round < MaxResolveRounds;
             round++)
        {
            bool replaced = false;

            result =
                PlaceholderRegex().Replace(
                    result,
                    match =>
                    {
                        replaced = true;

                        string key =
                            match.Groups["key"]
                                .Value
                                .Trim();

                        string? defaultValue =
                            match.Groups["default"]
                                .Success
                                ? match.Groups["default"]
                                    .Value
                                : null;

                        string? value =
                            valueResolver.GetValue(
                                key,
                                defaultValue);

                        if (string.IsNullOrWhiteSpace(
                                value))
                        {
                            if (throwOnMissing)
                            {
                                throw new InvalidOperationException(
                                    $"Linker 配置占位符没有找到值：${{{key}}}");
                            }

                            return match.Value;
                        }

                        return value;
                    });

            if (!replaced ||
                !PlaceholderRegex().IsMatch(result))
            {
                return result;
            }
        }

        throw new InvalidOperationException(
            "Linker 配置占位符可能存在循环引用。");
    }
}