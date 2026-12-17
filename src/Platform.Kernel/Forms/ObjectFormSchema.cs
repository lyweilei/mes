using Platform.Kernel.Metadata;
using Platform.Kernel.Modularity;
using Platform.Kernel.Permissions;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.Forms;

/// <summary>
/// 一个业务对象的表单 Schema（契约 §4）：表头字段加上对象声明的明细子表（<see cref="BusinessObjectDefinition.Details"/>）。
/// 内核的表单 Schema 接口与带明细的业务模块保存时的校验用同一处产出，保证前端渲染的 Schema 与服务端校验的 Schema 一致。
/// 字段权限（F-K07）与表单设计（F-K02）按各自的对象（表头对象、行对象）分别应用。
/// </summary>
public static class ObjectFormSchema
{
    /// <summary>产出表单 Schema；对象未登记时返回 <see langword="null"/>。</summary>
    public static async Task<FormSchema?> BuildAsync(
        string objectCode,
        FormMode mode,
        IBusinessObjectRegistry registry,
        IObjectFieldProvider fieldProvider,
        IFieldAccessProvider fieldAccess,
        IFormLayoutProvider layouts,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(fieldProvider);
        ArgumentNullException.ThrowIfNull(fieldAccess);
        ArgumentNullException.ThrowIfNull(layouts);

        var fields = await fieldProvider.GetAsync(objectCode, cancellationToken).ConfigureAwait(false);
        if (fields is null)
        {
            return null;
        }

        // 字段权限（F-K07）：隐藏的字段不出现在表单里，只读的字段在表单里只读
        var access = await fieldAccess.GetAsync(objectCode, cancellationToken).ConfigureAwait(false);
        var layout = await layouts.ResolveAsync(objectCode, cancellationToken).ConfigureAwait(false);

        var declarations = new List<DetailDeclaration>();
        foreach (var detail in registry.Find(objectCode)?.Details ?? [])
        {
            var rowFields = await fieldProvider.GetAsync(detail.ObjectCode, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"明细行对象 {detail.ObjectCode} 未登记到元数据内核。");
            declarations.Add(new DetailDeclaration
            {
                Key = detail.Key,
                ObjectCode = detail.ObjectCode,
                TitleKey = detail.TitleKey,
                Fields = rowFields.Apply(await fieldAccess.GetAsync(detail.ObjectCode, cancellationToken).ConfigureAwait(false)),
                MinRows = detail.MinRows,
                MaxRows = detail.MaxRows,
                PickerColumn = detail.PickerColumn,
            });
        }

        return FormSchemaBuilder.Build(fields.Apply(access), mode, layout, declarations.Count == 0 ? null : declarations);
    }
}
