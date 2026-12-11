using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Errors;
using Platform.Kernel.Lists;
using Platform.Kernel.Metadata;
using Platform.Kernel.Schemas;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.Forms;

/// <summary>
/// 自定义引用字段的存在性校验（BE-110，F-K01）：<see cref="FormSubmission"/> 只能核对 UUID 形态，被引用的记录是否存在
/// 要问对象所属模块（<see cref="IReferenceDisplayResolver"/>）。模块在合并自定义字段值之后、写库之前调用。
/// </summary>
public static class ReferenceExistence
{
    /// <summary>自定义引用字段的显示名（契约 §6.1 <c>display</c>，键为字段键 <c>ext.{编码}</c>）；不存在的记录不出现。</summary>
    /// <param name="resolvers">各模块登记的解析器。</param>
    /// <param name="fields">对象的字段清单（被字段权限隐藏的字段不在其中，也就不返回显示名）。</param>
    /// <param name="ext">记录的自定义字段值（键为字段编码）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public static async Task<Dictionary<string, JsonElement>> DisplayAsync(
        IEnumerable<IReferenceDisplayResolver> resolvers, ObjectFieldSet fields, JsonObject ext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resolvers);
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(ext);

        var byObject = resolvers.ToDictionary(resolver => resolver.ObjectCode, StringComparer.Ordinal);
        var display = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var field in fields.Fields.Where(item => item is { Source: FieldSource.Custom, Type: FieldType.Reference, Reference: not null }))
        {
            if (ext.TryGetPropertyValue(CustomFields.CodeOf(field.Key)!, out var node)
                && node is JsonValue value
                && value.TryGetValue<string>(out var text)
                && Guid.TryParse(text, out var id)
                && byObject.TryGetValue(field.Reference!.ObjectCode, out var resolver)
                && (await resolver.GetDisplayAsync([id], cancellationToken).ConfigureAwait(false)).TryGetValue(id, out var name))
            {
                display[field.Key] = JsonSerializer.SerializeToElement(name);
            }
        }

        return display;
    }

    /// <summary>检查 <paramref name="ext"/> 中新写入或改变的引用值；与 <paramref name="previous"/> 相同的值视为未修改，不再检查。</summary>
    /// <param name="resolvers">各模块登记的解析器。</param>
    /// <param name="fields">对象的字段清单。</param>
    /// <param name="ext">保存后的自定义字段值（键为字段编码）。</param>
    /// <param name="previous">修改前的值；新建时省略。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public static async Task<Result> CheckAsync(
        IEnumerable<IReferenceDisplayResolver> resolvers,
        ObjectFieldSet fields,
        JsonObject ext,
        JsonObject? previous,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resolvers);
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(ext);

        var byObject = resolvers.ToDictionary(resolver => resolver.ObjectCode, StringComparer.Ordinal);
        var errors = new List<FieldError>();
        foreach (var field in fields.Fields.Where(item => item is { Source: FieldSource.Custom, Type: FieldType.Reference, Reference: not null }))
        {
            var code = CustomFields.CodeOf(field.Key)!;
            if (!ext.TryGetPropertyValue(code, out var node)
                || node is not JsonValue value
                || !value.TryGetValue<string>(out var text)
                || !Guid.TryParse(text, out var id))
            {
                continue;
            }

            if (previous is not null && previous.TryGetPropertyValue(code, out var old) && old?.ToJsonString() == node.ToJsonString())
            {
                continue;
            }

            // 没有解析器的目标无法核对，放行（目标声明时模块须同时提供解析器，由装配测试保证）
            if (!byObject.TryGetValue(field.Reference!.ObjectCode, out var resolver))
            {
                continue;
            }

            var found = await resolver.GetDisplayAsync([id], cancellationToken).ConfigureAwait(false);
            if (!found.ContainsKey(id))
            {
                errors.Add(FieldError.Validation(field.Key, "validation.reference_invalid"));
            }
        }

        return errors.Count == 0 ? Result.Ok() : AppError.Validation(errors);
    }
}
