using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.Kernel.Metadata;
using Platform.Kernel.Permissions;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

namespace BaseData.Api.Printing;

/// <summary>
/// 打印值的字段权限与自定义字段（F-K07 / F-K01）：只放入当前用户可见的字段（与记录读取接口一致，字段权限隐藏的不印），
/// 自定义字段按字段清单取值并转成可印出的文本。Scoped。
/// </summary>
public sealed class PrintValueFilter(IObjectFieldProvider fieldProvider, IFieldAccessProvider fieldAccess, LocaleResources locale)
{
    /// <summary>当前用户可见的字段清单（已按字段权限处理）。</summary>
    public async Task<ObjectFieldSet> VisibleFieldsAsync(string objectCode, CancellationToken cancellationToken)
    {
        var fields = await fieldProvider.GetAsync(objectCode, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"业务对象 {objectCode} 未登记到元数据内核。");
        return fields.Apply(await fieldAccess.GetAsync(objectCode, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>只保留清单里可见的预置字段，再加上可见的自定义字段（键 <c>ext.{编码}</c>）。<paramref name="extra"/> 是不属于字段清单的汇总值，原样保留。</summary>
    public Dictionary<string, string?> Build(
        IReadOnlyDictionary<string, string?> systemValues, JsonObject ext, ObjectFieldSet visible, params string[] extra)
    {
        var keys = visible.Fields.Where(field => field.Source != FieldSource.Custom).Select(field => field.Key).ToHashSet(StringComparer.Ordinal);
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (key, value) in systemValues)
        {
            if (keys.Contains(key) || extra.Contains(key, StringComparer.Ordinal))
            {
                values[key] = value;
            }
        }

        foreach (var field in visible.Fields.Where(field => field.Source == FieldSource.Custom))
        {
            if (CustomFields.CodeOf(field.Key) is { } code && ext.TryGetPropertyValue(code, out var node) && node is not null)
            {
                values[field.Key] = Text(field, node);
            }
        }

        return values;
    }

    private string? Text(ObjectField field, JsonNode node)
    {
        var element = node.GetValueKind() switch
        {
            JsonValueKind.String => node.GetValue<string>(),
            JsonValueKind.Number => node.ToJsonString(),
            JsonValueKind.True => "是",
            JsonValueKind.False => "否",
            _ => null,
        };
        return field.Type switch
        {
            FieldType.Select => element is null ? null : OptionLabel(field, element),
            FieldType.MultiSelect when node is JsonArray array => string.Join("、", array.Select(item => OptionLabel(field, item?.GetValue<string>() ?? string.Empty))),
            // 引用、附件在这里没有显示名 / 文件名可用，不印原始 ID
            FieldType.Reference or FieldType.MultiReference or FieldType.Attachment or FieldType.Image => null,
            _ => element,
        };
    }

    private string OptionLabel(ObjectField field, string value)
    {
        var option = field.Options?.FirstOrDefault(item => item.Value == value);
        if (option is null)
        {
            return value;
        }

        return option.LabelKey is { } key ? locale.Text(key) : option.Label ?? value;
    }
}
