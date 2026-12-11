using Platform.Kernel.Metadata;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.Forms;

/// <summary>
/// 由业务对象的字段清单（<see cref="IObjectFieldProvider"/>）产出表单 Schema（契约 §4，BE-009 MVP，ADR 0014）。
/// 纯函数：表单 Schema 接口与模块保存时的服务端校验用同一份结果。
/// </summary>
/// <remarks>
/// MVP 只有一套默认表单（<c>{对象}.default</c>）、一个分组：预置字段按声明顺序在前，自定义字段按创建顺序在后。
/// 表单设计（分组、列数、隐藏、默认值）、按角色选表单与字段权限（F-K07）由后续任务在这里接入。
/// </remarks>
public static class FormSchemaBuilder
{
    /// <summary>默认表单的列数。</summary>
    public const int DefaultColumns = 2;

    /// <summary>默认分组的代码。</summary>
    public const string DefaultGroupCode = "basic";

    /// <summary>默认分组的标题资源键（文案在 <c>kernel.json</c>）。</summary>
    public const string DefaultGroupTitleKey = "ui.kernel.schema_form.group.basic";

    /// <summary>默认表单的代码：<c>{对象代码}.default</c>。</summary>
    public static string DefaultFormCode(string objectCode) => objectCode + ".default";

    /// <summary>产出表单 Schema。<c>view</c> 下全部只读；<c>edit</c> 下创建后不可修改的预置字段只读；计算字段永远只读。</summary>
    public static FormSchema Build(ObjectFieldSet fieldSet, FormMode mode)
    {
        ArgumentNullException.ThrowIfNull(fieldSet);

        IReadOnlyList<FormFieldSchema> fields = [.. fieldSet.Fields.Select(field => ToFormField(field, mode))];
        return new FormSchema
        {
            SchemaVersion = SchemaContract.Version,
            ObjectCode = fieldSet.ObjectCode,
            FormCode = DefaultFormCode(fieldSet.ObjectCode),
            Mode = mode,
            Revision = fieldSet.Revision,
            Columns = DefaultColumns,
            Fields = fields,
            Groups =
            [
                new FormGroup
                {
                    Code = DefaultGroupCode,
                    TitleKey = DefaultGroupTitleKey,
                    Fields = [.. fields.Select(field => field.Key)],
                },
            ],
        };
    }

    private static FormFieldSchema ToFormField(ObjectField field, FormMode mode)
    {
        var isReadonly = mode == FormMode.View
            || (mode == FormMode.Edit && field.Immutable)
            || field.Type == FieldType.Formula
            || field.ReadOnlyByPermission;
        return new FormFieldSchema
        {
            Key = field.Key,
            Type = field.Type,
            Source = field.Source,
            LabelKey = field.LabelKey,
            Label = field.Label,
            Help = field.Help,
            Options = field.Options,
            Reference = field.Reference,
            Scale = field.Scale,
            Rules = field.Rules,
            Required = field.Required && field.Type != FieldType.Formula ? true : null,
            Readonly = isReadonly ? true : null,
        };
    }
}
