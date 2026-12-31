using Platform.Kernel.Metadata;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.Printing;

/// <summary>
/// 把某对象的字段清单展开成设计器可选的打印字段：引用字段递归带出被引用对象的字段（路径 <c>引用字段.被引用字段</c>），
/// 深度到 <paramref name="maxDepth"/> 为止；沿路径已出现过的对象不再展开（防环）。
/// 多选引用只标注目标对象、不展开（一对多无法落到单个值）。
/// </summary>
internal sealed class PrintFieldExpander(IObjectFieldProvider fieldProvider, int maxDepth)
{
    public Task<IReadOnlyList<PrintFieldDto>> ExpandAsync(string objectCode, CancellationToken cancellationToken) =>
        ExpandAsync(objectCode, prefix: null, depth: 0, path: [objectCode], cancellationToken);

    private async Task<IReadOnlyList<PrintFieldDto>> ExpandAsync(string objectCode, string? prefix, int depth, HashSet<string> path, CancellationToken cancellationToken)
    {
        var set = await fieldProvider.GetAsync(objectCode, cancellationToken).ConfigureAwait(false);
        if (set is null)
        {
            return [];
        }

        var result = new List<PrintFieldDto>(set.Fields.Count);
        foreach (var field in set.Fields)
        {
            var key = prefix is null ? field.Key : $"{prefix}.{field.Key}";
            var target = field.Type is FieldType.Reference or FieldType.MultiReference ? field.Reference?.ObjectCode : null;
            IReadOnlyList<PrintFieldDto>? children = null;
            if (field.Type == FieldType.Reference && target is not null && depth < maxDepth && path.Add(target))
            {
                children = await ExpandAsync(target, key, depth + 1, path, cancellationToken).ConfigureAwait(false);
                path.Remove(target);
            }

            result.Add(new PrintFieldDto
            {
                Key = key,
                Type = field.Type,
                LabelKey = field.LabelKey,
                Label = field.Label,
                ReferenceObject = target,
                Children = children is { Count: > 0 } ? children : null,
            });
        }

        return result;
    }
}
