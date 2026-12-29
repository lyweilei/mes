using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Errors;
using Platform.Kernel.Metadata.Domain;
using Platform.Kernel.Metadata.Persistence;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions;
using Platform.Kernel.Schemas;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.Metadata.Views;

/// <summary>
/// 列表视图用例（F-K03，BE-112）：个人视图人人可存，公共视图需要 <see cref="KernelPermissions.ListViewPublish"/>。
/// 保存时按当前用户的列表 Schema 校验列 / 筛选 / 排序（字段存在、可筛选、可排序、运算符合法）；
/// 读取时原样返回，字段后来被删除或被字段权限隐藏的列、条件由前端静默丢弃（契约 §5.3）。
/// </summary>
internal sealed class ListViewService(
    MetadataDbContext db,
    BusinessObjectRegistry registry,
    IDynamicListService listService,
    IServiceProvider services,
    ITenantContext tenantContext,
    TimeProvider timeProvider)
{
    public const int MaxColumns = 100;
    public const int MaxFilters = 50;
    public const int MaxSort = 5;
    public const int MaxWidth = 2000;

    public async Task<Result<IReadOnlyList<ListViewDto>>> ListAsync(string objectCode, CancellationToken cancellationToken)
    {
        if (Guard(objectCode) is { } rejected)
        {
            return rejected;
        }

        var userId = tenantContext.UserId!.Value; // Guard 已确认
        var canPublish = await CanPublishAsync(cancellationToken).ConfigureAwait(false);
        var views = await db.ExecuteInTransactionAsync(
            token => db.ListViews.AsNoTracking()
                .Where(view => view.BusinessObjectCode == objectCode && (view.Scope == ListViewScope.Public || view.OwnerUserId == userId))
                .ToListAsync(token),
            cancellationToken).ConfigureAwait(false);

        // 公共视图在前，各自按名称排序
        return views
            .Where(view => view.IsVisibleTo(userId))
            .OrderBy(view => view.Scope == ListViewScope.Public ? 0 : 1)
            .ThenBy(view => view.Name, StringComparer.CurrentCulture)
            .Select(view => ToDto(view, userId, canPublish))
            .ToList();
    }

    public async Task<Result<ListViewDto>> CreateAsync(string objectCode, SaveListViewRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Guard(objectCode) is { } rejected)
        {
            return rejected;
        }

        if (request.Scope is not { } scope)
        {
            return AppError.Validation(FieldError.Validation("scope", "validation.required"));
        }

        var canPublish = await CanPublishAsync(cancellationToken).ConfigureAwait(false);
        if (scope == ListViewScope.Public && !canPublish)
        {
            return new AppError(PermErrors.FunctionDenied);
        }

        if (await ValidateAsync(objectCode, request, cancellationToken).ConfigureAwait(false) is { } invalid)
        {
            return invalid;
        }

        var userId = tenantContext.UserId!.Value;
        var view = SavedListView.Create(objectCode, request.Name!, scope, request.Columns!, request.Filters, request.Sort, timeProvider.GetUtcNow(), userId);
        if (request.Settings is { } settings)
        {
            view.SetSettings(settings);
        }
        return await db.ExecuteInTransactionAsync<Result<ListViewDto>>(
            async token =>
            {
                if (await NameTakenAsync(view, token).ConfigureAwait(false))
                {
                    return NameDuplicated(view.Name);
                }

                db.ListViews.Add(view);
                await db.SaveChangesAsync(token).ConfigureAwait(false);
                return ToDto(view, userId, canPublish);
            },
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<ListViewDto>> UpdateAsync(string objectCode, Guid id, SaveListViewRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Guard(objectCode) is { } rejected)
        {
            return rejected;
        }

        if (request.Version is not { } version)
        {
            return AppError.Validation(FieldError.Validation("version", "validation.required"));
        }

        var userId = tenantContext.UserId!.Value;
        var canPublish = await CanPublishAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await db.ExecuteInTransactionAsync<Result<ListViewDto>>(
                async token =>
                {
                    var view = await FindAsync(objectCode, id, userId, token).ConfigureAwait(false);
                    if (view is null)
                    {
                        return AppError.NotFound();
                    }

                    if (!CanEdit(view, userId, canPublish))
                    {
                        return new AppError(PermErrors.FunctionDenied);
                    }

                    if (request.Scope is { } scope && scope != view.Scope)
                    {
                        if (scope != ListViewScope.Public || request.Settings?.AudienceUserIds is null)
                        {
                            return AppError.Validation(FieldError.Validation("scope", "validation.option_invalid"));
                        }

                        if (!canPublish)
                        {
                            return new AppError(PermErrors.FunctionDenied);
                        }

                        view.Publish();
                    }

                    if (await ValidateAsync(objectCode, request, token).ConfigureAwait(false) is { } invalid)
                    {
                        return invalid;
                    }

                    view.Update(request.Name!, request.Columns!, request.Filters, request.Sort, timeProvider.GetUtcNow(), userId);
                    if (request.Settings is { } settings)
                    {
                        view.SetSettings(settings);
                    }
                    if (await NameTakenAsync(view, token).ConfigureAwait(false))
                    {
                        return NameDuplicated(view.Name);
                    }

                    db.ExpectVersion(view, version);
                    await db.SaveChangesAsync(token).ConfigureAwait(false);
                    return ToDto(view, userId, canPublish);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
    }

    public async Task<Result> DeleteAsync(string objectCode, Guid id, CancellationToken cancellationToken)
    {
        if (Guard(objectCode) is { } rejected)
        {
            return rejected;
        }

        var userId = tenantContext.UserId!.Value;
        var canPublish = await CanPublishAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await db.ExecuteInTransactionAsync<Result>(
                async token =>
                {
                    var view = await FindAsync(objectCode, id, userId, token).ConfigureAwait(false);
                    if (view is null)
                    {
                        return AppError.NotFound();
                    }

                    if (!CanEdit(view, userId, canPublish))
                    {
                        return new AppError(PermErrors.FunctionDenied);
                    }

                    db.ListViews.Remove(view);
                    await db.SaveChangesAsync(token).ConfigureAwait(false);
                    return Result.Ok();
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
    }

    private async Task<SavedListView?> FindAsync(string objectCode, Guid id, Guid userId, CancellationToken cancellationToken)
    {
        var view = await db.ListViews.FirstOrDefaultAsync(
            item => item.Id == id && item.BusinessObjectCode == objectCode, cancellationToken).ConfigureAwait(false);
        return view?.IsVisibleTo(userId) == true ? view : null;
    }

    private Task<bool> NameTakenAsync(SavedListView view, CancellationToken cancellationToken) =>
        db.ListViews.AnyAsync(
            other => other.Id != view.Id
                && other.BusinessObjectCode == view.BusinessObjectCode
                && other.Scope == view.Scope
                && other.Name == view.Name
                && (view.Scope == ListViewScope.Public || other.OwnerUserId == view.OwnerUserId),
            cancellationToken);

    private AppError? Guard(string objectCode)
    {
        if (!tenantContext.IsResolved || tenantContext.UserId is null)
        {
            return new AppError(AuthErrors.SessionExpired);
        }

        return registry.Find(objectCode) is null ? AppError.NotFound($"业务对象 {objectCode} 未登记") : null;
    }

    /// <summary>没有装配权限内核（测试宿主、最小宿主）时不设限，与字段权限的默认一致。</summary>
    private async Task<bool> CanPublishAsync(CancellationToken cancellationToken) =>
        services.GetService<IPermissionService>() is not { } permissions
        || (await permissions.GetAsync(cancellationToken).ConfigureAwait(false)).Has(KernelPermissions.ListViewPublish);

    private static bool CanEdit(SavedListView view, Guid userId, bool canPublish) =>
        view.Scope == ListViewScope.Public ? canPublish : view.OwnerUserId == userId;

    private static ListViewDto ToDto(SavedListView view, Guid userId, bool canPublish) => new()
    {
        Id = view.Id,
        Name = view.Name,
        Scope = view.Scope,
        Columns = view.Columns,
        Settings = view.Settings,
        Filters = view.Filters,
        Sort = view.Sort,
        Version = view.Version,
        Editable = CanEdit(view, userId, canPublish),
    };

    private static AppError NameDuplicated(string name) =>
        new(MetadataErrors.ListViewNameDuplicated, new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = name });

    /// <summary>按当前用户的列表 Schema 校验视图内容，返回 <see langword="null"/> 表示通过。</summary>
    private async Task<AppError?> ValidateAsync(string objectCode, SaveListViewRequest request, CancellationToken cancellationToken)
    {
        var schema = await listService.GetSchemaAsync(objectCode, cancellationToken).ConfigureAwait(false);
        if (schema.IsFailure)
        {
            return schema.Error;
        }

        var fields = schema.Value.Fields.ToDictionary(field => field.Key, StringComparer.Ordinal);
        var errors = new List<FieldError>();

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            errors.Add(FieldError.Validation("name", "validation.required"));
        }
        else if (CustomFieldValidator.CodePoints(request.Name.Trim()) > SavedListView.NameMaxLength)
        {
            errors.Add(FieldError.Validation("name", "validation.max_length", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = SavedListView.NameMaxLength }));
        }

        CheckColumns(errors, request.Columns, fields);
        if (request.Settings is { } settings)
        {
            if (settings.AudienceUserIds is { Count: > 0 } audience)
            {
                var organization = services.GetRequiredService<IOrganizationDirectory>();
                var existing = await organization.GetExistingUserIdsAsync(audience, cancellationToken).ConfigureAwait(false);
                if (existing.Count != audience.Count)
                {
                    errors.Add(FieldError.Validation("settings.audienceUserIds", "validation.reference_invalid"));
                }
            }

            if (settings.RowHeight is not (32 or 36 or 44) || settings.Icon is < 0 or > 4)
            {
                errors.Add(FieldError.Validation("settings", "validation.option_invalid"));
            }

            if (settings.GroupField is { } group && (!fields.TryGetValue(group, out var field)
                || field.Type != FieldType.Select || field.Filterable != true || field.Operators?.Contains(FilterOperator.Eq) != true))
            {
                errors.Add(FieldError.Validation("settings.groupField", "validation.option_invalid"));
            }

            if (settings.AllowedFields is { } keys && (keys.Count > fields.Count
                || keys.Any(key => key is null || !fields.ContainsKey(key))
                || request.Columns?.Any(column => column is not null && !keys.Contains(column.Key, StringComparer.Ordinal)) == true))
            {
                errors.Add(FieldError.Validation("settings.allowedFields", "validation.option_invalid"));
            }
        }
        CheckFilters(errors, request.Filters, fields);
        CheckSort(errors, request.Sort, fields);
        return errors.ToValidationError();
    }

    private static void CheckColumns(List<FieldError> errors, IReadOnlyList<ListColumn>? columns, Dictionary<string, ListFieldSchema> fields)
    {
        if (columns is null || columns.Count == 0)
        {
            errors.Add(FieldError.Validation("columns", "validation.required"));
            return;
        }

        if (columns.Count > MaxColumns)
        {
            errors.Add(FieldError.Validation("columns", "validation.max", Args("max", MaxColumns)));
            return;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < columns.Count; index++)
        {
            var column = columns[index];
            if (column is null || !fields.ContainsKey(column.Key) || !seen.Add(column.Key))
            {
                errors.Add(FieldError.Validation($"columns[{index}].key", "validation.option_invalid"));
            }
            else if (column.Width is { } width && (width <= 0 || width > MaxWidth))
            {
                errors.Add(FieldError.Validation($"columns[{index}].width", "validation.max", Args("max", MaxWidth)));
            }
        }
    }

    private static void CheckFilters(List<FieldError> errors, IReadOnlyList<FilterCondition>? filters, Dictionary<string, ListFieldSchema> fields)
    {
        if (filters is null)
        {
            return;
        }

        if (filters.Count > MaxFilters)
        {
            errors.Add(FieldError.Validation("filters", "validation.max", Args("max", MaxFilters)));
            return;
        }

        for (var index = 0; index < filters.Count; index++)
        {
            var filter = filters[index];
            if (filter is null || !fields.TryGetValue(filter.Field, out var field) || field.Filterable != true)
            {
                errors.Add(FieldError.Validation($"filters[{index}].field", "validation.option_invalid"));
            }
            else if (field.Operators is null || !field.Operators.Contains(filter.Operator))
            {
                errors.Add(FieldError.Validation($"filters[{index}].operator", "validation.option_invalid"));
            }
            else if (filter.Operator is not (FilterOperator.IsEmpty or FilterOperator.IsNotEmpty)
                && filter.Value is not { ValueKind: not System.Text.Json.JsonValueKind.Null and not System.Text.Json.JsonValueKind.Undefined })
            {
                errors.Add(FieldError.Validation($"filters[{index}].value", "validation.required"));
            }
        }
    }

    private static void CheckSort(List<FieldError> errors, IReadOnlyList<SortSpec>? sort, Dictionary<string, ListFieldSchema> fields)
    {
        if (sort is null)
        {
            return;
        }

        if (sort.Count > MaxSort)
        {
            errors.Add(FieldError.Validation("sort", "validation.max", Args("max", MaxSort)));
            return;
        }

        for (var index = 0; index < sort.Count; index++)
        {
            var item = sort[index];
            if (item is null || !fields.TryGetValue(item.Field, out var field) || field.Sortable != true)
            {
                errors.Add(FieldError.Validation($"sort[{index}].field", "validation.option_invalid"));
            }
        }
    }

    private static Dictionary<string, object?> Args(string name, object? value) => new(StringComparer.Ordinal) { [name] = value };
}
