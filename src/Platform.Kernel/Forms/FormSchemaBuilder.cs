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
    public static FormSchema Build(ObjectFieldSet fieldSet, FormMode mode, FormLayout? layout = null, IReadOnlyList<DetailDeclaration>? details = null)
    {
        ArgumentNullException.ThrowIfNull(fieldSet);
        var schema = BuildHeader(fieldSet, mode, layout);
        if (details is not { Count: > 0 })
        {
            return schema;
        }

        var headerKeys = fieldSet.Fields.Select(field => field.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var declaration in details)
        {
            if (!headerKeys.Add(declaration.Key))
            {
                throw new ArgumentException($"明细子表键 '{declaration.Key}' 与表头字段或其他子表重名", nameof(details));
            }
        }

        return schema with
        {
            Details = [.. details.Select(declaration => BuildDetail(declaration, mode, layout?.Details?.FirstOrDefault(item => item.Key == declaration.Key))).OfType<FormDetail>()],
            Revision = schema.Revision + string.Concat(details.Select(declaration => "." + declaration.Fields.Revision)),
        };
    }

    /// <summary>
    /// 子表：按设计排列列、隐藏、只读、列宽与新行默认值；设计没有放置的列追加到最后，设计里已不存在或被字段权限移除的列忽略。
    /// 子表只读或表单为 <c>view</c> 时所有列只读；行内新增的行不受「创建后不可改」限制，所以编辑表单里列不因 <c>Immutable</c> 只读。
    /// </summary>
    private static FormDetail? BuildDetail(DetailDeclaration declaration, FormMode mode, FormLayoutDetail? design)
    {
        var known = declaration.Fields.Fields.ToDictionary(field => field.Key, StringComparer.Ordinal);
        if (declaration.PickerColumn is { } pickerColumn && !known.ContainsKey(pickerColumn))
        {
            // 选择列被字段权限移除：整个选择器子表不下发（契约 §4.4），前端不渲染也不提交，服务端视为未修改
            return null;
        }

        var placed = new HashSet<string>(StringComparer.Ordinal);
        var columns = new List<FormFieldSchema>();
        foreach (var item in design?.Columns ?? [])
        {
            if (known.TryGetValue(item.Key, out var field) && placed.Add(item.Key))
            {
                columns.Add(ToColumn(field, mode, declaration.Readonly, item));
            }
        }

        columns.AddRange(declaration.Fields.Fields.Where(field => !placed.Contains(field.Key)).Select(field => ToColumn(field, mode, declaration.Readonly, null)));
        return new FormDetail
        {
            Key = declaration.Key,
            ObjectCode = declaration.ObjectCode,
            TitleKey = declaration.TitleKey,
            Fields = columns,
            MinRows = declaration.MinRows,
            MaxRows = declaration.MaxRows,
            Readonly = declaration.Readonly || mode == FormMode.View ? true : null,
            Layout = declaration.PickerColumn is null ? null : DetailLayout.Picker,
            PickerColumn = declaration.PickerColumn,
        };
    }

    private static FormFieldSchema ToColumn(ObjectField field, FormMode mode, bool detailReadonly, FormLayoutDetailColumn? placement)
    {
        var isReadonly = detailReadonly || mode == FormMode.View || placement?.Readonly == true
            || field.Type == FieldType.Formula || field.SystemReadOnly || field.ReadOnlyByPermission;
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
            Quantity = field.Quantity,
            Rules = field.Rules,
            Required = field.Required && field.Type != FieldType.Formula ? true : null,
            Readonly = isReadonly ? true : null,
            Hidden = placement?.Hidden == true ? true : null,
            Width = placement?.Width,
            DefaultValue = field.Type != FieldType.Formula && !field.ReadOnlyByPermission ? placement?.DefaultValue : null,
        };
    }

    private static FormSchema BuildHeader(ObjectFieldSet fieldSet, FormMode mode, FormLayout? layout)
    {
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
            || field.SystemReadOnly
            || field.ReadOnlyByPermission;
        var span = placement?.Span is > 1 and var wanted ? Math.Min(wanted, columns) : 0;
        var defaultValue = mode == FormMode.Create && field.Type != FieldType.Formula && !field.ReadOnlyByPermission ? placement?.DefaultValue ?? field.DefaultValue : null;
        // 新增时由系统维护、又没有初始值的只读字段（如「租户管理员」）没有可展示的内容，隐藏
        var hiddenOnCreate = mode == FormMode.Create && field.SystemReadOnly && field.Type != FieldType.Formula && defaultValue is null;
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
            Quantity = field.Quantity,
            Rules = field.Rules,
            Required = field.Required && field.Type != FieldType.Formula ? true : null,
            Readonly = isReadonly ? true : null,
            Hidden = placement?.Hidden == true || hiddenOnCreate ? true : null,
            Span = span > 1 ? span : null,
            DefaultValue = defaultValue,
        };
    }
}
