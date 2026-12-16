using System.Globalization;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Platform.Kernel.Errors;
using Platform.Kernel.Metadata.Domain;
using Platform.Kernel.Metadata.Persistence;
using Platform.Kernel.Modularity;
using Platform.Kernel.MultiTenancy;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.Metadata;

/// <summary>
/// 字段管理用例（F-K01）：列出字段（含预置字段）、新增 / 修改 / 删除自定义字段。每个用例一个事务。
/// 每次都读数据库、不缓存：字段变更即时生效（F-K01 规则 4，ADR 0009）。
/// </summary>
internal sealed class FieldDefinitionService(
    MetadataDbContext db,
    BusinessObjectRegistry registry,
    ITenantContext tenantContext,
    TimeProvider timeProvider) : IObjectFieldProvider
{
    public async Task<ObjectFieldSet?> GetAsync(string objectCode, CancellationToken cancellationToken)
    {
        if (registry.Find(objectCode) is not { } businessObject)
        {
            return null;
        }

        var all = await LoadAsync(objectCode, cancellationToken).ConfigureAwait(false);
        return BuildFieldSet(businessObject, all);
    }

    public async Task<Result<IReadOnlyList<FieldDefinitionDto>>> ListAsync(string objectCode, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        if (registry.Find(objectCode) is not { } businessObject)
        {
            return AppError.NotFound($"业务对象 {objectCode} 未登记");
        }

        var all = await LoadAsync(objectCode, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<FieldDefinitionDto> result =
        [
            .. businessObject.SystemFields.Select(field => FieldDefinitionDto.From(BusinessObjectRegistry.ToObjectField(businessObject, field), null)),
            .. all.Where(field => !field.IsDeleted).Select(field => FieldDefinitionDto.From(field.ToObjectField(registry.ReferenceOptionsFor(field.ReferenceObject)), field.Version)),
        ];
        return Result.Ok(result);
    }

    public async Task<Result<FieldDefinitionDto>> GetFieldAsync(string objectCode, string fieldKey, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        if (registry.Find(objectCode) is not { } businessObject)
        {
            return AppError.NotFound($"业务对象 {objectCode} 未登记");
        }

        if (FindSystemField(businessObject, fieldKey) is { } systemField)
        {
            return FieldDefinitionDto.From(BusinessObjectRegistry.ToObjectField(businessObject, systemField), null);
        }

        var field = await db.ExecuteInTransactionAsync(
            token => FindActiveAsync(objectCode, fieldKey, token), cancellationToken).ConfigureAwait(false);
        return field is null ? AppError.NotFound() : FieldDefinitionDto.From(field.ToObjectField(registry.ReferenceOptionsFor(field.ReferenceObject)), field.Version);
    }

    public async Task<Result<FieldDefinitionDto>> CreateAsync(string objectCode, CreateCustomFieldRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        if (registry.Find(objectCode) is not { } target)
        {
            return AppError.NotFound($"业务对象 {objectCode} 未登记");
        }

        if (!target.CustomFieldsEnabled)
        {
            return new AppError(MetadataErrors.CustomFieldsDisabled);
        }

        var spec = new CustomFieldSpec
        {
            Name = request.Name,
            Help = request.Help,
            Required = request.Required,
            Filterable = request.Filterable,
            ListVisible = request.ListVisible,
            Exportable = request.Exportable,
            Options = request.Options,
            Scale = request.Scale,
            Rules = request.Rules,
            Attachment = request.Attachment,
        };
        var created = FieldDefinition.Create(
            objectCode, request.Code, request.Type, request.ReferenceObject, code => registry.ReferenceOptionsFor(code) is not null, spec, timeProvider.GetUtcNow(), tenantContext.UserId!.Value); // RequireUser 已确认
        if (created.IsFailure)
        {
            return created.Error;
        }

        var field = created.Value;
        try
        {
            var duplicated = await db.ExecuteInTransactionAsync(
                async token =>
                {
                    // 已删除字段的编码同样占用（ADR 0009）
                    if (await db.FieldDefinitions.AnyAsync(item => item.BusinessObjectCode == objectCode && item.Code == field.Code, token).ConfigureAwait(false))
                    {
                        return true;
                    }

                    db.FieldDefinitions.Add(field);
                    await db.SaveChangesAsync(token).ConfigureAwait(false);
                    return false;
                },
                cancellationToken).ConfigureAwait(false);

            if (duplicated)
            {
                return CodeDuplicated(field.Code);
            }
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // 并发新增同一编码：唯一索引兜底
            return CodeDuplicated(field.Code);
        }

        return FieldDefinitionDto.From(field.ToObjectField(registry.ReferenceOptionsFor(field.ReferenceObject)), field.Version);
    }

    public async Task<Result<FieldDefinitionDto>> UpdateAsync(
        string objectCode, string fieldKey, UpdateCustomFieldRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        if (registry.Find(objectCode) is not { } businessObject)
        {
            return AppError.NotFound($"业务对象 {objectCode} 未登记");
        }

        if (FindSystemField(businessObject, fieldKey) is not null)
        {
            return MetadataErrors.SystemFieldReadonly;
        }

        var spec = new CustomFieldSpec
        {
            Name = request.Name,
            Help = request.Help,
            Required = request.Required,
            Filterable = request.Filterable,
            ListVisible = request.ListVisible,
            Exportable = request.Exportable,
            Options = request.Options,
            Scale = request.Scale,
            Rules = request.Rules,
            Attachment = request.Attachment,
        };

        try
        {
            return await db.ExecuteInTransactionAsync<Result<FieldDefinitionDto>>(
                async token =>
                {
                    if (await FindActiveAsync(objectCode, fieldKey, token).ConfigureAwait(false) is not { } field)
                    {
                        return AppError.NotFound();
                    }

                    if (request.Version is not { } version)
                    {
                        return AppError.Validation(FieldError.Validation("version", "validation.required"));
                    }

                    var updated = field.Update(request.Type, spec, timeProvider.GetUtcNow(), tenantContext.UserId!.Value); // RequireUser 已确认
                    if (updated.IsFailure)
                    {
                        return updated.Error;
                    }

                    db.ExpectVersion(field, version);
                    await db.SaveChangesAsync(token).ConfigureAwait(false);
                    return FieldDefinitionDto.From(field.ToObjectField(registry.ReferenceOptionsFor(field.ReferenceObject)), field.Version);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
    }

    public async Task<Result> DeleteAsync(string objectCode, string fieldKey, CancellationToken cancellationToken)
    {
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        if (registry.Find(objectCode) is not { } businessObject)
        {
            return AppError.NotFound($"业务对象 {objectCode} 未登记");
        }

        if (FindSystemField(businessObject, fieldKey) is not null)
        {
            return MetadataErrors.SystemFieldReadonly;
        }

        return await db.ExecuteInTransactionAsync<Result>(
            async token =>
            {
                if (await FindActiveAsync(objectCode, fieldKey, token).ConfigureAwait(false) is not { } field)
                {
                    return AppError.NotFound();
                }

                field.Delete(timeProvider.GetUtcNow(), tenantContext.UserId!.Value); // RequireUser 已确认
                await db.SaveChangesAsync(token).ConfigureAwait(false);
                return Result.Ok();
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>修订号：预置字段指纹 + 自定义字段数量 + 最后修改时间（删除也会更新修改时间）。</summary>
    internal ObjectFieldSet BuildFieldSet(BusinessObjectDefinition businessObject, IReadOnlyList<FieldDefinition> all)
    {
        var lastChange = all.Count == 0 ? 0 : all.Max(field => field.UpdatedAt.UtcTicks);
        var revision = string.Create(
            CultureInfo.InvariantCulture,
            $"r-{registry.FingerprintOf(businessObject.Code)}-{all.Count:x}-{lastChange:x}");

        IReadOnlyList<ObjectField> fields =
        [
            .. businessObject.SystemFields.Select(field => BusinessObjectRegistry.ToObjectField(businessObject, field)),
            .. all.Where(field => !field.IsDeleted).Select(field => field.ToObjectField(registry.ReferenceOptionsFor(field.ReferenceObject))),
        ];
        return new ObjectFieldSet(businessObject.Code, revision, fields);
    }

    private static SystemFieldDefinition? FindSystemField(BusinessObjectDefinition businessObject, string fieldKey) =>
        businessObject.SystemFields.FirstOrDefault(field => string.Equals(field.Key, fieldKey, StringComparison.Ordinal));

    private static AppError CodeDuplicated(string code) =>
        new(MetadataErrors.CodeDuplicated, new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = code });

    private AppError? RequireUser() =>
        tenantContext.IsResolved && tenantContext.UserId is not null ? null : new AppError(AuthErrors.SessionExpired);

    /// <summary>本对象的全部自定义字段（含已删除，用于修订号），按创建顺序。</summary>
    private Task<List<FieldDefinition>> LoadAsync(string objectCode, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(
            token => db.FieldDefinitions
                .AsNoTracking()
                .Where(field => field.BusinessObjectCode == objectCode)
                .OrderBy(field => field.CreatedAt)
                .ThenBy(field => field.Id)
                .ToListAsync(token),
            cancellationToken);

    private Task<FieldDefinition?> FindActiveAsync(string objectCode, string fieldKey, CancellationToken cancellationToken)
    {
        if (CustomFields.CodeOf(fieldKey) is not { } code)
        {
            return Task.FromResult<FieldDefinition?>(null);
        }

        return db.FieldDefinitions.SingleOrDefaultAsync(
            field => field.BusinessObjectCode == objectCode && field.Code == code && field.Status == FieldDefinition.StatusActive,
            cancellationToken);
    }
}
