using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Errors;
using Platform.Kernel.Attachments;
using Platform.Kernel.Metadata;
using Platform.Kernel.Schemas;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.Forms;

/// <summary>
/// 自定义附件字段的值（BE-110，F-K01 / F-K11）：值是附件 ID 数组（契约 §3.1），文件在对象存储里。
/// <see cref="FormSubmission"/> 只核对 UUID 形态；附件是否已上传完成、是否属于该对象、是否符合字段的文件数 / 类型 / 大小限制，
/// 由模块在合并自定义字段值之后、写库之前调用 <see cref="CheckAsync"/> 核对（范本：<c>MaterialService</c>）。
/// </summary>
public static class AttachmentFieldValues
{
    /// <summary>字段未配置文件数时的上限。</summary>
    public const int DefaultMaxCount = 20;

    /// <summary>图片字段（<see cref="FieldType.Image"/>）允许的文件扩展名（小写、带点）。</summary>
    public static IReadOnlyList<string> ImageExtensions { get; } = [".png", ".jpg", ".jpeg", ".webp", ".svg"];

    /// <summary>
    /// 检查 <paramref name="ext"/> 中新写入或改变的附件字段；与 <paramref name="previous"/> 相同的值视为未修改，不再检查
    /// （附件被删除后旧单据仍可无关修改）。
    /// </summary>
    /// <param name="attachments">附件服务。</param>
    /// <param name="objectCode">附件所属的业务对象代码（须已在 <c>IAppModule.AttachmentObjects</c> 声明）。</param>
    /// <param name="fields">对象的字段清单。</param>
    /// <param name="ext">保存后的自定义字段值（键为字段编码）。</param>
    /// <param name="previous">修改前的值；新建时省略。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public static async Task<Result> CheckAsync(
        IAttachmentService attachments,
        string objectCode,
        ObjectFieldSet fields,
        JsonObject ext,
        JsonObject? previous,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(attachments);
        ArgumentException.ThrowIfNullOrWhiteSpace(objectCode);
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(ext);

        var errors = new List<FieldError>();
        foreach (var field in AttachmentFields(fields))
        {
            var code = CustomFields.CodeOf(field.Key)!;
            if (!ext.TryGetPropertyValue(code, out var node) || ParseIds(node) is not { } ids || ids.Count == 0)
            {
                continue;
            }

            if (previous is not null && previous.TryGetPropertyValue(code, out var old) && old?.ToJsonString() == node!.ToJsonString())
            {
                continue;
            }

            var options = field.Attachment;
            var maxCount = options?.MaxCount ?? DefaultMaxCount;
            if (ids.Count != ids.Distinct().Count())
            {
                errors.Add(FieldError.Validation(field.Key, "validation.option_invalid"));
                continue;
            }

            if (ids.Count > maxCount)
            {
                errors.Add(FieldError.Validation(field.Key, "validation.max", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = maxCount }));
                continue;
            }

            var existence = await attachments.CheckAsync(objectCode, field.Key, ids, cancellationToken).ConfigureAwait(false);
            if (existence.IsFailure)
            {
                errors.AddRange(existence.Error.FieldErrors);
                continue;
            }

            if (field.Type == FieldType.Image || options is { Accept: not null } or { MaxSizeMb: not null })
            {
                var infos = await attachments.GetInfosAsync(ids, cancellationToken).ConfigureAwait(false);
                errors.AddRange(CheckLimits(field, options, infos.Values));
            }
        }

        return errors.Count == 0 ? Result.Ok() : AppError.Validation(errors);
    }

    /// <summary>附件字段的显示文本（契约 §6.1 <c>display</c>，键为字段键 <c>ext.{编码}</c>，值为文件名数组，保持存储顺序）；找不到的附件不出现。</summary>
    /// <param name="attachments">附件服务。</param>
    /// <param name="fields">对象的字段清单（被字段权限隐藏的字段不在其中，也就不返回文件名）。</param>
    /// <param name="ext">记录的自定义字段值（键为字段编码）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public static async Task<Dictionary<string, JsonElement>> DisplayAsync(
        IAttachmentService attachments, ObjectFieldSet fields, JsonObject ext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(attachments);
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(ext);

        var wanted = new Dictionary<string, List<Guid>>(StringComparer.Ordinal);
        foreach (var field in AttachmentFields(fields))
        {
            if (ext.TryGetPropertyValue(CustomFields.CodeOf(field.Key)!, out var node) && ParseIds(node) is { Count: > 0 } ids)
            {
                wanted[field.Key] = ids;
            }
        }

        var display = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (wanted.Count == 0)
        {
            return display;
        }

        var infos = await attachments.GetInfosAsync([.. wanted.Values.SelectMany(ids => ids).Distinct()], cancellationToken).ConfigureAwait(false);
        foreach (var (key, ids) in wanted)
        {
            var names = ids.Where(infos.ContainsKey).Select(id => infos[id].FileName).ToList();
            if (names.Count > 0)
            {
                display[key] = JsonSerializer.SerializeToElement(names);
            }
        }

        return display;
    }

    private static IEnumerable<FieldError> CheckLimits(ObjectField field, AttachmentOptions? options, IEnumerable<AttachmentInfo> infos)
    {
        foreach (var info in infos)
        {
            if (field.Type == FieldType.Image
                && !ImageExtensions.Contains(Path.GetExtension(info.FileName).ToLowerInvariant(), StringComparer.Ordinal))
            {
                yield return FieldError.Validation(field.Key, "validation.attachment_type");
                yield break;
            }

            if (options?.Accept is { Count: > 0 } accept
                && !accept.Contains(Path.GetExtension(info.FileName).ToLowerInvariant(), StringComparer.Ordinal))
            {
                yield return FieldError.Validation(field.Key, "validation.attachment_type");
                yield break;
            }

            if (options?.MaxSizeMb is { } maxSizeMb && info.Size > maxSizeMb * 1024L * 1024L)
            {
                yield return FieldError.Validation(field.Key, "validation.attachment_size", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = maxSizeMb });
                yield break;
            }
        }
    }

    private static IEnumerable<ObjectField> AttachmentFields(ObjectFieldSet fields) =>
        fields.Fields.Where(item => item is { Source: FieldSource.Custom, Type: FieldType.Attachment or FieldType.Image });

    /// <summary>附件 ID 数组；形态不对（不是字符串数组或不是 UUID）返回 <see langword="null"/>，由表单层的形态校验报告。</summary>
    private static List<Guid>? ParseIds(JsonNode? node)
    {
        if (node is not JsonArray array)
        {
            return null;
        }

        var ids = new List<Guid>(array.Count);
        foreach (var item in array)
        {
            if (item is JsonValue value && value.TryGetValue<string>(out var text) && Guid.TryParse(text, out var id))
            {
                ids.Add(id);
            }
            else
            {
                return null;
            }
        }

        return ids;
    }
}
