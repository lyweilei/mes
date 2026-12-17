using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Errors;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.ConfigPackages;

namespace Platform.TenantManagement.ConfigPackages;

/// <summary>配置包内容：格式版本 + 按分区的配置项。</summary>
internal sealed record PackageContent(int FormatVersion, IReadOnlyDictionary<string, IReadOnlyList<ConfigItem>> Sections)
{
    public const string Added = "added";
    public const string Changed = "changed";
    public const string Unchanged = "unchanged";

    /// <summary>目标里原来的默认项，因包里的新默认项而被降级（不在包里，只作提示）。</summary>
    public const string Demoted = "demoted";

    public int ItemCount => Sections.Values.Sum(items => items.Count);

    public int WarningCount => Sections.Values.Sum(items => items.Count(item => item.Warnings is { Count: > 0 }));

    public string ToJson()
    {
        var sections = new JsonObject();
        foreach (var (code, items) in Sections.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            sections[code] = new JsonArray([.. items.Select(item =>
            {
                var node = new JsonObject { ["key"] = item.Key, ["label"] = item.Label, ["content"] = item.Content.DeepClone() };
                if (item.Warnings is { Count: > 0 })
                {
                    node["warnings"] = new JsonArray([.. item.Warnings.Select(warning => (JsonNode?)warning)]);
                }

                return (JsonNode?)node;
            })]);
        }

        return new JsonObject { ["formatVersion"] = FormatVersion, ["sections"] = sections }.ToJsonString();
    }

    /// <summary>解析包内容；不是合法的配置包返回 <see langword="null"/>。读不到的格式版本由调用方比较 <see cref="FormatVersion"/>。</summary>
    public static PackageContent? Parse(JsonNode? root)
    {
        if (root is not JsonObject obj || obj["formatVersion"] is not JsonValue version || !version.TryGetValue<int>(out var formatVersion) || obj["sections"] is not JsonObject sections)
        {
            return null;
        }

        var result = new SortedDictionary<string, IReadOnlyList<ConfigItem>>(StringComparer.Ordinal);
        foreach (var (code, node) in sections)
        {
            if (node is not JsonArray array)
            {
                return null;
            }

            var items = new List<ConfigItem>();
            foreach (var entry in array)
            {
                if (entry is not JsonObject item
                    || item["key"] is not JsonValue key || !key.TryGetValue<string>(out var keyText) || string.IsNullOrEmpty(keyText)
                    || item["content"] is not JsonObject content)
                {
                    return null;
                }

                var warnings = item["warnings"] is JsonArray list ? list.Select(warning => warning?.GetValue<string>()).OfType<string>().ToList() : null;
                items.Add(new ConfigItem(keyText, item["label"]?.GetValue<string>() ?? keyText, (JsonObject)content.DeepClone(), warnings));
            }

            if (items.Select(item => item.Key).Distinct(StringComparer.Ordinal).Count() != items.Count)
            {
                return null;
            }

            result[code] = items;
        }

        return new PackageContent(formatVersion, result);
    }
}

/// <summary>
/// 配置包的导出、差异与导入（BE-406）。不碰租户数据本身：每个分区（内核各能力实现 <see cref="IConfigPackageSection"/>）读写自己的表，
/// 这里只负责按顺序驱动、按键比较、算摘要。调用方必须传入已设好租户上下文的服务提供者（作用域）。
/// </summary>
internal static class ConfigPackageEngine
{
    public static IReadOnlyList<IConfigPackageSection> SectionsOf(IServiceProvider services) =>
        [.. services.GetServices<IConfigPackageSection>().OrderBy(section => section.Order).ThenBy(section => section.Code, StringComparer.Ordinal)];

    public static async Task<PackageContent> ExportAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var sections = new SortedDictionary<string, IReadOnlyList<ConfigItem>>(StringComparer.Ordinal);
        foreach (var section in SectionsOf(services))
        {
            sections[section.Code] = await section.ExportAsync(cancellationToken).ConfigureAwait(false);
        }

        return new PackageContent(ConfigPackageFormat.Current, sections);
    }

    /// <summary>包与目标租户当前配置逐项比较。包里本系统没有的分区忽略；目标里包没有的配置不动。</summary>
    public static async Task<(ConfigDiffDto Diff, IReadOnlyDictionary<string, IReadOnlyList<ConfigItem>> ToApply)> DiffAsync(
        IServiceProvider services, PackageContent package, CancellationToken cancellationToken)
    {
        var sectionDiffs = new List<ConfigSectionDiffDto>();
        var toApply = new Dictionary<string, IReadOnlyList<ConfigItem>>(StringComparer.Ordinal);
        var digest = new StringBuilder();
        foreach (var section in SectionsOf(services))
        {
            if (!package.Sections.TryGetValue(section.Code, out var items))
            {
                continue;
            }

            var current = (await section.ExportAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(item => item.Key, StringComparer.Ordinal);
            var diffs = new List<ConfigItemDiffDto>();
            var pending = new List<ConfigItem>();
            foreach (var item in items)
            {
                string status;
                string currentHash = string.Empty;
                if (!current.TryGetValue(item.Key, out var existing))
                {
                    status = PackageContent.Added;
                }
                else if (JsonNode.DeepEquals(existing.Content, item.Content))
                {
                    status = PackageContent.Unchanged;
                }
                else
                {
                    status = PackageContent.Changed;
                    currentHash = Hash(existing.Content.ToJsonString());
                }

                if (status != PackageContent.Unchanged)
                {
                    pending.Add(item);
                }

                diffs.Add(new ConfigItemDiffDto(item.Key, item.Label, status, item.Warnings ?? []));
                digest.Append(section.Code).Append('|').Append(item.Key).Append('|').Append(status).Append('|').Append(Hash(item.Content.ToJsonString())).Append('|').Append(currentHash).Append('\n');
            }

            // 导入默认表单 / 默认模板会把同对象下原来的默认降级：这是对目标的改动，要让运营在预览里看到，
            // 且目标上这些项在预览之后变了也要使确认失效
            var incomingKeys = items.Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
            foreach (var item in items.Where(item => IsDefault(item.Content) && item.Content["objectCode"] is not null))
            {
                foreach (var other in current.Values.Where(other => !incomingKeys.Contains(other.Key) && IsDefault(other.Content)
                    && other.Content["objectCode"]?.ToJsonString() == item.Content["objectCode"]?.ToJsonString()))
                {
                    diffs.Add(new ConfigItemDiffDto(other.Key, other.Label, PackageContent.Demoted, []));
                }
            }

            // 摘要覆盖目标该分区的整体状态：目标上任何一项在预览之后变了，确认都会失效
            digest.Append(section.Code).Append("|state|").Append(Hash(string.Join('\n', current.Values.OrderBy(item => item.Key, StringComparer.Ordinal).Select(item => item.Key + item.Content.ToJsonString())))).Append('\n');

            toApply[section.Code] = pending;
            sectionDiffs.Add(new ConfigSectionDiffDto(
                section.Code,
                diffs.Count(item => item.Status == PackageContent.Added),
                diffs.Count(item => item.Status is PackageContent.Changed or PackageContent.Demoted),
                diffs.Count(item => item.Status == PackageContent.Unchanged),
                diffs));
        }

        var diff = new ConfigDiffDto(
            Hash(digest.ToString()),
            sectionDiffs.Sum(item => item.Added),
            sectionDiffs.Sum(item => item.Changed),
            sectionDiffs.Sum(item => item.Unchanged),
            sectionDiffs);
        return (diff, toApply);
    }

    /// <summary>
    /// 按分区顺序导入。每个分区一个事务（它们属于不同的内核能力，不在同一个事务里），某个分区失败则停下并返回错误：
    /// 之前已完成的分区保留，重试时它们已无差异，只会继续剩下的。
    /// </summary>
    public static async Task<Result<ConfigApplyDto>> ApplyAsync(
        IServiceProvider services, IReadOnlyDictionary<string, IReadOnlyList<ConfigItem>> toApply, ConfigApplyContext context, List<ConfigSectionApplyDto> results, CancellationToken cancellationToken)
    {
        foreach (var section in SectionsOf(services))
        {
            if (!toApply.TryGetValue(section.Code, out var items) || items.Count == 0)
            {
                continue;
            }

            var applied = await section.ApplyAsync(items, context, cancellationToken).ConfigureAwait(false);
            if (applied.IsFailure)
            {
                return applied.Error;
            }

            var outcome = applied.Value;
            results.Add(new ConfigSectionApplyDto(
                section.Code, outcome.Created, outcome.Updated, [.. outcome.Warnings.Select(warning => new ConfigApplyWarningDto(warning.Key, warning.MessageKey))]));
        }

        return new ConfigApplyDto(results.Sum(item => item.Created), results.Sum(item => item.Updated), results);
    }

    private static bool IsDefault(JsonObject content) => content["isDefault"] is JsonValue value && value.TryGetValue<bool>(out var flag) && flag;

    /// <summary>每一项的键与它内容的自然身份一致；不一致的包（手工改过的上传文件）不能预览或导入。</summary>
    public static bool IsConsistent(IServiceProvider services, PackageContent package) =>
        SectionsOf(services).All(section => !package.Sections.TryGetValue(section.Code, out var items)
            || items.All(item => string.Equals(section.IdentityOf(item.Content), item.Key, StringComparison.Ordinal)));

    public static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>JSON 字符串 → 包内容；格式不对返回 <see langword="null"/>。</summary>
    public static PackageContent? TryParse(string json)
    {
        try
        {
            return PackageContent.Parse(JsonNode.Parse(json));
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
