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

    /// <summary>
    /// 产出表单 Schema。<c>view</c> 下全部只读；<c>edit</c> 下创建后不可修改的预置字段只读；计算字段永远只读。
    /// 给出 <paramref name="layout"/>（表单设计，BE-111）时按它分组、排序、隐藏、设只读与默认值；
    /// 设计里已不存在或被字段权限隐藏的字段静默忽略，设计没有放置的字段（之后新增的自定义字段）追加到最后一个分组。
    /// </summary>
    public static FormSchema Build(ObjectFieldSet fieldSet, FormMode mode, FormLayout? layout = null)
    {
        ArgumentNullException.ThrowIfNull(fieldSet);

        if (layout is null)
        {
            return BuildDefault(fieldSet, mode);
        }

        var known = fieldSet.Fields.ToDictionary(field => field.Key, StringComparer.Ordinal);
        var placed = new HashSet<string>(StringComparer.Ordinal);
        var fields = new List<FormFieldSchema>();
        var groups = new List<(FormLayoutGroup Group, List<string> Keys)>();
        foreach (var group in layout.Groups)
        {
            var keys = new List<string>();
            var columns = group.Columns ?? layout.Columns;
            foreach (var item in group.Fields)
            {
                if (!known.TryGetValue(item.Key, out var field) || !placed.Add(item.Key))
                {
                    continue;
                }

                fields.Add(ToFormField(field, mode, item, columns));
                keys.Add(item.Key);
            }

            if (keys.Count > 0)
            {
                groups.Add((group, keys));
            }
        }

        var unplaced = fieldSet.Fields.Where(field => !placed.Contains(field.Key)).ToList();
        if (unplaced.Count > 0 || groups.Count == 0)
        {
            var target = groups.Count > 0 ? groups[^1] : (Group: new FormLayoutGroup { Code = DefaultGroupCode, Title = "", Fields = [] }, Keys: new List<string>());
            foreach (var field in unplaced)
            {
                fields.Add(ToFormField(field, mode, null, target.Group.Columns ?? layout.Columns));
                target.Keys.Add(field.Key);
            }

            if (groups.Count == 0)
            {
                groups.Add(target);
            }
        }

        return new FormSchema
        {
            SchemaVersion = SchemaContract.Version,
            ObjectCode = fieldSet.ObjectCode,
            FormCode = layout.FormCode,
            Mode = mode,
            Revision = fieldSet.Revision + layout.RevisionSuffix,
            Columns = layout.Columns,
            Fields = fields,
            Groups =
            [
                .. groups.Select(entry => new FormGroup
                {
                    Code = entry.Group.Code,
                    Title = string.IsNullOrEmpty(entry.Group.Title) ? null : entry.Group.Title,
                    TitleKey = string.IsNullOrEmpty(entry.Group.Title) ? DefaultGroupTitleKey : null,
                    Columns = entry.Group.Columns,
                    Fields = entry.Keys,
                }),
            ],
        };
    }

    private static FormSchema BuildDefault(ObjectFieldSet fieldSet, FormMode mode)
    {
        IReadOnlyList<FormFieldSchema> fields = [.. fieldSet.Fields.Select(field => ToFormField(field, mode, null, DefaultColumns))];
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

    private static FormFieldSchema ToFormField(ObjectField field, FormMode mode, FormLayoutField? placement, int columns)
    {
        var isReadonly = mode == FormMode.View
            || (mode == FormMode.Edit && (field.Immutable || placement?.Readonly == true))
            || field.Type == FieldType.Formula
            || field.ReadOnlyByPermission;
        var span = placement?.Span is > 1 and var wanted ? Math.Min(wanted, columns) : 0;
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
            Attachment = field.Attachment,
            Scale = field.Scale,
            Rules = field.Rules,
            Required = field.Required && field.Type != FieldType.Formula ? true : null,
            Readonly = isReadonly ? true : null,
            Hidden = placement?.Hidden == true ? true : null,
            Span = span > 1 ? span : null,
            DefaultValue = mode == FormMode.Create && field.Type != FieldType.Formula && !field.ReadOnlyByPermission ? placement?.DefaultValue : null,
        };
    }
}
