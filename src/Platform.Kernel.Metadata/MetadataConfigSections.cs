using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.ConfigPackages;
using Platform.Kernel.Forms;
using Platform.Kernel.Metadata.Domain;
using Platform.Kernel.Metadata.Forms;
using Platform.Kernel.Metadata.Persistence;
using Platform.Kernel.Schemas;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.Metadata;

/// <summary>配置包里对象的 JSON 读写：与表单 / 视图 / 字段的契约 JSON 用同一套选项（camelCase、省略 null）。</summary>
internal static class ConfigJson
{
    public static JsonNode? ToNode<T>(T value) => JsonSerializer.SerializeToNode(value, SchemaJson.Options);

    public static T? Read<T>(JsonNode? node) => node is null ? default : node.Deserialize<T>(SchemaJson.Options);
}

/// <summary>
/// 配置包的「自定义字段」分区（BE-406）：只含未删除的自定义字段，预置字段随代码走，不进包。
/// 字段类型与编码创建后不可改，所以导入遇到类型不同的同编码字段、或目标里该编码已被删除（编码不复用，ADR 0009）时跳过并提示。
/// </summary>
internal sealed class FieldConfigSection(MetadataDbContext db, BusinessObjectRegistry registry) : IConfigPackageSection
{
    public string Code => ConfigSections.Fields;

    public int Order => 20;

    public string? IdentityOf(JsonObject content) => content["objectCode"]?.GetValue<string>() is { } objectCode && content["code"]?.GetValue<string>() is { } code ? $"{objectCode}/{code}" : null;

    public async Task<IReadOnlyList<ConfigItem>> ExportAsync(CancellationToken cancellationToken)
    {
        var fields = await db.ExecuteInTransactionAsync(
            token => db.FieldDefinitions.AsNoTracking().Where(field => field.Status == FieldDefinition.StatusActive).ToListAsync(token), cancellationToken).ConfigureAwait(false);
        return [.. fields.OrderBy(field => field.BusinessObjectCode, StringComparer.Ordinal).ThenBy(field => field.Code, StringComparer.Ordinal).Select(field => new ConfigItem(
            $"{field.BusinessObjectCode}/{field.Code}",
            field.Name,
            Object(
                ("objectCode", field.BusinessObjectCode),
                ("code", field.Code),
                ("type", FieldTypes.ToStore(field.Type)),
                ("referenceObject", field.ReferenceObject),
                ("name", field.Name),
                ("help", field.Help),
                ("required", field.IsRequired),
                ("filterable", field.IsFilterable),
                ("listVisible", field.IsListVisible),
                ("exportable", field.IsExportable),
                ("options", field.Options),
                ("scale", field.Scale),
                ("rules", field.Rules),
                ("attachment", field.Attachment))))];
    }

    public async Task<Result<ConfigApplyOutcome>> ApplyAsync(IReadOnlyList<ConfigItem> items, ConfigApplyContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(context);

        return await db.ExecuteInTransactionAsync(
            async token =>
            {
                var warnings = new List<ConfigApplyWarning>();
                int created = 0, updated = 0;
                var existing = await db.FieldDefinitions.ToListAsync(token).ConfigureAwait(false);
                foreach (var item in items)
                {
                    var content = item.Content;
                    var objectCode = content["objectCode"]?.GetValue<string>() ?? string.Empty;
                    var code = content["code"]?.GetValue<string>();
                    if (registry.Find(objectCode) is not { CustomFieldsEnabled: true })
                    {
                        warnings.Add(new ConfigApplyWarning(item.Key, "ui.ops.config_package.warning.object_unknown"));
                        continue;
                    }

                    var type = content["type"]?.GetValue<string>() is { } store ? TryParseType(store) : null;
                    var spec = new CustomFieldSpec
                    {
                        Name = content["name"]?.GetValue<string>(),
                        Help = content["help"]?.GetValue<string>(),
                        Required = content["required"]?.GetValue<bool>() ?? false,
                        Filterable = content["filterable"]?.GetValue<bool>() ?? false,
                        ListVisible = content["listVisible"]?.GetValue<bool>() ?? true,
                        Exportable = content["exportable"]?.GetValue<bool>() ?? true,
                        Options = ConfigJson.Read<IReadOnlyList<FieldOption>>(content["options"]),
                        Scale = content["scale"]?.GetValue<int>(),
                        Rules = ConfigJson.Read<FieldRules>(content["rules"]),
                        Attachment = ConfigJson.Read<AttachmentOptions>(content["attachment"]),
                    };

                    var current = existing.Find(field => field.BusinessObjectCode == objectCode && field.Code == code);
                    if (current is null)
                    {
                        var made = FieldDefinition.Create(
                            objectCode, code, type, content["referenceObject"]?.GetValue<string>(), target => registry.ReferenceOptionsFor(target) is not null, spec, context.Now, context.ActorId);
                        if (made.IsFailure)
                        {
                            return Result.Fail<ConfigApplyOutcome>(made.Error);
                        }

                        db.FieldDefinitions.Add(made.Value);
                        existing.Add(made.Value);
                        created++;
                    }
                    else if (current.IsDeleted || current.Type != type || current.ReferenceObject != content["referenceObject"]?.GetValue<string>())
                    {
                        warnings.Add(new ConfigApplyWarning(item.Key, current.IsDeleted ? "ui.ops.config_package.warning.field_deleted" : "ui.ops.config_package.warning.field_type_differs"));
                    }
                    else
                    {
                        var result = current.Update(type, spec, context.Now, context.ActorId);
                        if (result.IsFailure)
                        {
                            return Result.Fail<ConfigApplyOutcome>(result.Error);
                        }

                        updated++;
                    }
                }

                await db.SaveChangesAsync(token).ConfigureAwait(false);
                return Result.Ok(new ConfigApplyOutcome(created, updated, warnings));
            },
            result => result.IsSuccess,
            cancellationToken).ConfigureAwait(false);
    }

    private static FieldType? TryParseType(string store)
    {
        try
        {
            return FieldTypes.FromStore(store);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>按给定顺序产出 JSON 对象，省略 null（导出内容必须稳定，才能逐项比较）。</summary>
    internal static JsonObject Object(params (string Name, object? Value)[] properties)
    {
        var result = new JsonObject();
        foreach (var (name, value) in properties)
        {
            if (value is not null)
            {
                result[name] = ConfigJson.ToNode(value);
            }
        }

        return result;
    }
}

/// <summary>
/// 配置包的「表单」分区（BE-406）：表单设计（分组、字段顺序、子表列、适用角色）。适用角色用可移植的角色引用；
/// 目标租户没有的角色少一个、其余照常导入。内容按目标租户的字段清单校验，所以字段分区先导入。
/// </summary>
internal sealed class FormConfigSection(MetadataDbContext db, BusinessObjectRegistry registry, IObjectFieldProvider fieldProvider, IServiceProvider services) : IConfigPackageSection
{
    /// <summary>权限内核可能没有装配（只装元数据内核的宿主）：此时表单没有适用角色可引用。</summary>
    private IConfigRoleReferences? RoleReferences => services.GetService<IConfigRoleReferences>();

    public string Code => ConfigSections.Forms;

    public int Order => 30;

    public string? IdentityOf(JsonObject content) => content["objectCode"]?.GetValue<string>() is { } objectCode && content["name"]?.GetValue<string>() is { } name ? $"{objectCode}/{name}" : null;

    public async Task<IReadOnlyList<ConfigItem>> ExportAsync(CancellationToken cancellationToken)
    {
        var forms = await db.ExecuteInTransactionAsync(token => db.FormDefinitions.AsNoTracking().ToListAsync(token), cancellationToken).ConfigureAwait(false);
        var references = RoleReferences is { } roleReferences
            ? await roleReferences.ToReferencesAsync([.. forms.SelectMany(form => form.RoleIds).Distinct()], cancellationToken).ConfigureAwait(false)
            : new Dictionary<Guid, string>();
        return [.. forms.OrderBy(form => form.BusinessObjectCode, StringComparer.Ordinal).ThenBy(form => form.Name, StringComparer.Ordinal).Select(form => new ConfigItem(
            $"{form.BusinessObjectCode}/{form.Name}",
            form.Name,
            FieldConfigSection.Object(
                ("objectCode", form.BusinessObjectCode),
                ("name", form.Name),
                ("isDefault", form.IsDefault),
                ("roles", form.RoleIds.Where(references.ContainsKey).Select(id => references[id]).Order(StringComparer.Ordinal).ToList()),
                ("columns", form.Columns),
                ("groups", form.Groups),
                ("details", form.Details))))];
    }

    public async Task<Result<ConfigApplyOutcome>> ApplyAsync(IReadOnlyList<ConfigItem> items, ConfigApplyContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(context);

        var wanted = items.SelectMany(item => (item.Content["roles"] as JsonArray ?? []).Select(node => node?.GetValue<string>())).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        var resolved = RoleReferences is { } roleReferences
            ? await roleReferences.ResolveAsync(wanted, cancellationToken).ConfigureAwait(false)
            : new Dictionary<string, Guid>(StringComparer.Ordinal);

        // 字段清单在事务外取（它自己开事务）：先校验全部，再一次性写
        var prepared = new List<(string ObjectCode, SaveFormDefinitionRequest Request)>();
        var warnings = new List<ConfigApplyWarning>();
        foreach (var item in items)
        {
            var objectCode = item.Content["objectCode"]?.GetValue<string>() ?? string.Empty;
            if (registry.Find(objectCode) is null || await fieldProvider.GetAsync(objectCode, cancellationToken).ConfigureAwait(false) is not { } fieldSet)
            {
                warnings.Add(new ConfigApplyWarning(item.Key, "ui.ops.config_package.warning.object_unknown"));
                continue;
            }

            var roleIds = new List<Guid>();
            foreach (var reference in (item.Content["roles"] as JsonArray ?? []).Select(node => node?.GetValue<string>()).OfType<string>())
            {
                if (resolved.TryGetValue(reference, out var roleId))
                {
                    roleIds.Add(roleId);
                }
                else
                {
                    warnings.Add(new ConfigApplyWarning(item.Key, "ui.ops.config_package.warning.role_missing"));
                }
            }

            var request = new SaveFormDefinitionRequest
            {
                Name = item.Content["name"]?.GetValue<string>(),
                IsDefault = item.Content["isDefault"]?.GetValue<bool>() ?? false,
                RoleIds = roleIds,
                Columns = item.Content["columns"]?.GetValue<int>(),
                Groups = ConfigJson.Read<IReadOnlyList<FormLayoutGroup>>(item.Content["groups"]) ?? [],
                Details = ConfigJson.Read<IReadOnlyList<FormLayoutDetail>>(item.Content["details"]) ?? [],
            };
            if (FormDefinitionValidator.Validate(request, fieldSet).ToList() is { Count: > 0 } errors)
            {
                return AppError.Validation(errors.Select(error => error with { Field = $"{item.Key}.{error.Field}" }).ToList());
            }

            prepared.Add((objectCode, request));
        }

        return await db.ExecuteInTransactionAsync(
            async token =>
            {
                int created = 0, updated = 0;

                // 先放开将被替换的表单的适用角色：角色在表单之间对调（A↔B）时，按最终结果校验才不会被旧分配误判冲突
                foreach (var (objectCode, request) in prepared)
                {
                    var replaced = await db.FormDefinitions.Where(form => form.BusinessObjectCode == objectCode && form.Name == request.Name!.Trim() && form.RoleIds.Count > 0).ToListAsync(token).ConfigureAwait(false);
                    foreach (var form in replaced)
                    {
                        form.Update(form.Name, form.IsDefault, [], form.Columns, form.Groups, form.Details, context.Now, context.ActorId);
                    }
                }

                await db.SaveChangesAsync(token).ConfigureAwait(false);
                foreach (var (objectCode, request) in prepared)
                {
                    var siblings = await db.FormDefinitions.Where(form => form.BusinessObjectCode == objectCode).ToListAsync(token).ConfigureAwait(false);
                    var name = request.Name!.Trim();
                    var current = siblings.Find(form => form.Name == name);
                    var roleIds = request.RoleIds ?? [];

                    // 一个角色在同一对象下只能属于一套表单；包里同一角色出现在两套表单也算冲突
                    if (siblings.Find(form => form != current && form.RoleIds.Intersect(roleIds).Any()) is { } clash)
                    {
                        return Result.Fail<ConfigApplyOutcome>(new AppError(
                            MetadataErrors.FormRoleConflict, new Dictionary<string, object?>(StringComparer.Ordinal) { ["form"] = clash.Name }));
                    }

                    if (request.IsDefault == true)
                    {
                        // 先把原默认表单降级并落库，再设本套：EF 不知道唯一索引 ux_form_definition_default 的先后，同一次保存可能先执行升级而被拒
                        var demoted = siblings.Where(form => form != current && form.IsDefault).ToList();
                        foreach (var other in demoted)
                        {
                            other.ClearDefault(context.Now, context.ActorId);
                        }

                        if (demoted.Count > 0)
                        {
                            await db.SaveChangesAsync(token).ConfigureAwait(false);
                        }
                    }

                    if (current is null)
                    {
                        db.FormDefinitions.Add(FormDefinition.Create(
                            objectCode, name, request.IsDefault == true, roleIds, request.Columns!.Value, request.Groups!, request.Details ?? [], context.Now, context.ActorId));
                        created++;
                    }
                    else
                    {
                        current.Update(name, request.IsDefault == true, roleIds, request.Columns!.Value, request.Groups!, request.Details ?? [], context.Now, context.ActorId);
                        updated++;
                    }

                    // 逐项落库：下一项查「同对象的其他表单」要能看到这一项
                    await db.SaveChangesAsync(token).ConfigureAwait(false);
                }

                return Result.Ok(new ConfigApplyOutcome(created, updated, warnings));
            },
            result => result.IsSuccess,
            cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// 配置包的「列表视图」分区（BE-406）：只含公共视图（个人视图属于具体的人）。内容的结构校验在这里做，
/// 字段是否可见 / 可筛选取决于使用者的权限，由列表渲染时按各人的 Schema 过滤。
/// </summary>
internal sealed class ViewConfigSection(MetadataDbContext db, BusinessObjectRegistry registry) : IConfigPackageSection
{
    private const int MaxColumns = 100;

    public string Code => ConfigSections.Views;

    public int Order => 35;

    public string? IdentityOf(JsonObject content) => content["objectCode"]?.GetValue<string>() is { } objectCode && content["name"]?.GetValue<string>() is { } name ? $"{objectCode}/{name}" : null;

    public async Task<IReadOnlyList<ConfigItem>> ExportAsync(CancellationToken cancellationToken)
    {
        var views = await db.ExecuteInTransactionAsync(
            token => db.ListViews.AsNoTracking().Where(view => view.Scope == ListViewScope.Public).ToListAsync(token), cancellationToken).ConfigureAwait(false);
        // 指定成员的视图不能作为全员视图复制到其他租户。
        return [.. views.Where(view => view.Settings?.AudienceUserIds is not { Count: > 0 })
            .OrderBy(view => view.BusinessObjectCode, StringComparer.Ordinal).ThenBy(view => view.Name, StringComparer.Ordinal).Select(view => new ConfigItem(
            $"{view.BusinessObjectCode}/{view.Name}",
            view.Name,
            FieldConfigSection.Object(
                ("objectCode", view.BusinessObjectCode),
                ("name", view.Name),
                ("columns", view.Columns),
                ("filters", view.Filters),
                ("sort", view.Sort))))];
    }

    public async Task<Result<ConfigApplyOutcome>> ApplyAsync(IReadOnlyList<ConfigItem> items, ConfigApplyContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(context);

        var warnings = new List<ConfigApplyWarning>();
        var prepared = new List<(string ObjectCode, string Name, IReadOnlyList<ListColumn> Columns, IReadOnlyList<FilterCondition>? Filters, IReadOnlyList<SortSpec>? Sort)>();
        foreach (var item in items)
        {
            var objectCode = item.Content["objectCode"]?.GetValue<string>() ?? string.Empty;
            if (registry.Find(objectCode) is null)
            {
                warnings.Add(new ConfigApplyWarning(item.Key, "ui.ops.config_package.warning.object_unknown"));
                continue;
            }

            var name = item.Content["name"]?.GetValue<string>()?.Trim();
            var columns = ConfigJson.Read<IReadOnlyList<ListColumn>>(item.Content["columns"]);
            var errors = new List<FieldError>();
            if (string.IsNullOrEmpty(name))
            {
                errors.Add(FieldError.Validation($"{item.Key}.name", "validation.required"));
            }
            else if (CustomFieldValidator.CodePoints(name) > SavedListView.NameMaxLength)
            {
                errors.Add(FieldError.Validation($"{item.Key}.name", "validation.max_length", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = SavedListView.NameMaxLength }));
            }

            if (columns is null || columns.Count == 0 || columns.Count > MaxColumns || columns.Any(column => column is null || string.IsNullOrEmpty(column.Key)))
            {
                errors.Add(FieldError.Validation($"{item.Key}.columns", "validation.option_invalid"));
            }

            var filters = ConfigJson.Read<IReadOnlyList<FilterCondition>>(item.Content["filters"]);
            if (filters is not null && filters.Any(filter => filter is null || string.IsNullOrEmpty(filter.Field)))
            {
                errors.Add(FieldError.Validation($"{item.Key}.filters", "validation.option_invalid"));
            }

            var sort = ConfigJson.Read<IReadOnlyList<SortSpec>>(item.Content["sort"]);
            if (sort is not null && sort.Any(spec => spec is null || string.IsNullOrEmpty(spec.Field)))
            {
                errors.Add(FieldError.Validation($"{item.Key}.sort", "validation.option_invalid"));
            }

            if (errors.Count > 0)
            {
                return AppError.Validation(errors);
            }

            prepared.Add((objectCode, name!, columns!, filters, sort));
        }

        return await db.ExecuteInTransactionAsync(
            async token =>
            {
                int created = 0, updated = 0;
                var existing = await db.ListViews.Where(view => view.Scope == ListViewScope.Public).ToListAsync(token).ConfigureAwait(false);
                foreach (var (objectCode, name, columns, filters, sort) in prepared)
                {
                    if (existing.Find(view => view.BusinessObjectCode == objectCode && view.Name == name) is { } view)
                    {
                        view.Update(name, columns, filters, sort, context.Now, context.ActorId);
                        updated++;
                    }
                    else
                    {
                        db.ListViews.Add(SavedListView.Create(objectCode, name, ListViewScope.Public, columns, filters, sort, context.Now, context.ActorId));
                        created++;
                    }
                }

                await db.SaveChangesAsync(token).ConfigureAwait(false);
                return Result.Ok(new ConfigApplyOutcome(created, updated, warnings));
            },
            cancellationToken).ConfigureAwait(false);
    }
}
