using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Errors;
using Platform.Kernel.Forms;
using Platform.Kernel.Metadata.Domain;
using Platform.Kernel.Metadata.Persistence;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.Metadata.Forms;

/// <summary>
/// 表单设计用例（F-K02，BE-111）与表单选择：设计的增删改（权限 <c>kernel.form.manage</c> 由接口声明），
/// 以及为当前用户选定表单（<see cref="IFormLayoutProvider"/>：角色命中 → 最早创建的那套；否则默认表单；否则内置默认）。
/// </summary>
internal sealed class FormDefinitionService(
    MetadataDbContext db,
    BusinessObjectRegistry registry,
    IObjectFieldProvider fieldProvider,
    IServiceProvider services,
    ITenantContext tenantContext,
    TimeProvider timeProvider) : IFormLayoutProvider
{
    public async Task<Result<IReadOnlyList<FormDefinitionDto>>> ListAsync(string objectCode, CancellationToken cancellationToken)
    {
        if (Guard(objectCode) is { } rejected)
        {
            return rejected;
        }

        var forms = await LoadAsync(objectCode, cancellationToken).ConfigureAwait(false);
        return forms.Select(ToDto).ToList();
    }

    public async Task<Result<FormDefinitionDto>> GetAsync(string objectCode, Guid id, CancellationToken cancellationToken)
    {
        if (Guard(objectCode) is { } rejected)
        {
            return rejected;
        }

        var form = await db.ExecuteInTransactionAsync(
            token => db.FormDefinitions.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id && item.BusinessObjectCode == objectCode, token),
            cancellationToken).ConfigureAwait(false);
        return form is null ? AppError.NotFound() : ToDto(form);
    }

    public async Task<Result<FormDefinitionDto>> CreateAsync(string objectCode, SaveFormDefinitionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Guard(objectCode) is { } rejected)
        {
            return rejected;
        }

        var checkedRequest = await CheckAsync(objectCode, request, cancellationToken).ConfigureAwait(false);
        if (checkedRequest.IsFailure)
        {
            return checkedRequest.Error;
        }

        var userId = tenantContext.UserId!.Value;
        var now = timeProvider.GetUtcNow();
        var form = FormDefinition.Create(
            objectCode, request.Name!, request.IsDefault == true, Roles(request), request.Columns!.Value, request.Groups!, request.Details ?? [], now, userId);
        return await db.ExecuteInTransactionAsync<Result<FormDefinitionDto>>(
            async token =>
            {
                if (await ConflictAsync(form, token).ConfigureAwait(false) is { } conflict)
                {
                    return conflict;
                }

                await DemoteOtherDefaultsAsync(form, now, userId, token).ConfigureAwait(false);
                db.FormDefinitions.Add(form);
                await db.SaveChangesAsync(token).ConfigureAwait(false);
                return ToDto(form);
            },
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<FormDefinitionDto>> UpdateAsync(string objectCode, Guid id, SaveFormDefinitionRequest request, CancellationToken cancellationToken)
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

        var checkedRequest = await CheckAsync(objectCode, request, cancellationToken).ConfigureAwait(false);
        if (checkedRequest.IsFailure)
        {
            return checkedRequest.Error;
        }

        var userId = tenantContext.UserId!.Value;
        var now = timeProvider.GetUtcNow();
        try
        {
            return await db.ExecuteInTransactionAsync<Result<FormDefinitionDto>>(
                async token =>
                {
                    var form = await db.FormDefinitions.FirstOrDefaultAsync(item => item.Id == id && item.BusinessObjectCode == objectCode, token).ConfigureAwait(false);
                    if (form is null)
                    {
                        return AppError.NotFound();
                    }

                    form.Update(request.Name!, request.IsDefault == true, Roles(request), request.Columns!.Value, request.Groups!, request.Details ?? form.Details, now, userId);
                    if (await ConflictAsync(form, token).ConfigureAwait(false) is { } conflict)
                    {
                        return conflict;
                    }

                    await DemoteOtherDefaultsAsync(form, now, userId, token).ConfigureAwait(false);
                    db.ExpectVersion(form, version);
                    await db.SaveChangesAsync(token).ConfigureAwait(false);
                    return ToDto(form);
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

        return await db.ExecuteInTransactionAsync<Result>(
            async token =>
            {
                var form = await db.FormDefinitions.FirstOrDefaultAsync(item => item.Id == id && item.BusinessObjectCode == objectCode, token).ConfigureAwait(false);
                if (form is null)
                {
                    return AppError.NotFound();
                }

                db.FormDefinitions.Remove(form);
                await db.SaveChangesAsync(token).ConfigureAwait(false);
                return Result.Ok();
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>为当前用户选定表单设计；没有设计、或没有登录时返回 <see langword="null"/>（内置默认表单）。</summary>
    public async Task<FormLayout?> ResolveAsync(string objectCode, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objectCode);
        if (!tenantContext.IsResolved)
        {
            return null;
        }

        var forms = await LoadAsync(objectCode, cancellationToken).ConfigureAwait(false);
        if (forms.Count == 0)
        {
            return null;
        }

        var roles = services.GetService<IRoleDirectory>() is { } directory
            ? await directory.GetCurrentUserRoleIdsAsync(cancellationToken).ConfigureAwait(false)
            : new HashSet<Guid>();
        return FormSelector.Select(forms, roles)?.ToLayout();
    }

    private async Task<IReadOnlyList<FormDefinition>> LoadAsync(string objectCode, CancellationToken cancellationToken) =>
        await db.ExecuteInTransactionAsync<IReadOnlyList<FormDefinition>>(
            async token => (await db.FormDefinitions.AsNoTracking().Where(item => item.BusinessObjectCode == objectCode).ToListAsync(token).ConfigureAwait(false))
                .OrderBy(item => item.CreatedAt).ThenBy(item => item.Id).ToList(),
            cancellationToken).ConfigureAwait(false);

    /// <summary>内容校验 + 角色存在性（字段清单取全部字段，不受当前用户的字段权限影响）。</summary>
    private async Task<Result> CheckAsync(string objectCode, SaveFormDefinitionRequest request, CancellationToken cancellationToken)
    {
        var fieldSet = await fieldProvider.GetAsync(objectCode, cancellationToken).ConfigureAwait(false);
        if (fieldSet is null)
        {
            return AppError.NotFound($"业务对象 {objectCode} 未登记");
        }

        var errors = FormDefinitionValidator.Validate(request, fieldSet).ToList();
        var roleIds = request.RoleIds ?? [];
        if (roleIds.Count > 0 && roleIds.Count <= FormDefinitionValidator.MaxRoles)
        {
            var existing = services.GetService<IRoleDirectory>() is { } directory
                ? await directory.GetExistingRoleIdsAsync(roleIds, cancellationToken).ConfigureAwait(false)
                : new HashSet<Guid>();
            var seen = new HashSet<Guid>();
            for (var index = 0; index < roleIds.Count; index++)
            {
                if (!existing.Contains(roleIds[index]) || !seen.Add(roleIds[index]))
                {
                    errors.Add(FieldError.Validation($"roleIds[{index}]", "validation.option_invalid"));
                }
            }
        }

        return errors.ToValidationError() is { } error ? error : Result.Ok();
    }

    private static IReadOnlyList<Guid> Roles(SaveFormDefinitionRequest request) => [.. request.RoleIds ?? []];

    /// <summary>名称重复、角色已属于同对象的另一套表单。</summary>
    private async Task<AppError?> ConflictAsync(FormDefinition form, CancellationToken cancellationToken)
    {
        var others = await db.FormDefinitions.AsNoTracking()
            .Where(item => item.BusinessObjectCode == form.BusinessObjectCode && item.Id != form.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (others.Exists(item => item.Name == form.Name))
        {
            return new AppError(MetadataErrors.FormNameDuplicated, Args("name", form.Name));
        }

        var clash = others.Find(item => item.RoleIds.Intersect(form.RoleIds).Any());
        return clash is null ? null : new AppError(MetadataErrors.FormRoleConflict, Args("form", clash.Name));
    }

    private async Task DemoteOtherDefaultsAsync(FormDefinition form, DateTimeOffset now, Guid userId, CancellationToken cancellationToken)
    {
        if (!form.IsDefault)
        {
            return;
        }

        var defaults = await db.FormDefinitions
            .Where(item => item.BusinessObjectCode == form.BusinessObjectCode && item.Id != form.Id && item.IsDefault)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var other in defaults)
        {
            other.ClearDefault(now, userId);
        }
    }

    private AppError? Guard(string objectCode)
    {
        if (!tenantContext.IsResolved || tenantContext.UserId is null)
        {
            return new AppError(AuthErrors.SessionExpired);
        }

        return registry.Find(objectCode) is null ? AppError.NotFound($"业务对象 {objectCode} 未登记") : null;
    }

    private static FormDefinitionDto ToDto(FormDefinition form) => new()
    {
        Id = form.Id,
        Name = form.Name,
        IsDefault = form.IsDefault,
        RoleIds = form.RoleIds,
        Columns = form.Columns,
        Groups = form.Groups,
        Details = form.Details,
        Version = form.Version,
    };

    private static Dictionary<string, object?> Args(string name, object? value) => new(StringComparer.Ordinal) { [name] = value };
}

/// <summary>表单选择规则（纯函数）。</summary>
internal static class FormSelector
{
    /// <summary>
    /// 角色命中某套表单即用它（多套命中取最早创建的，<paramref name="forms"/> 须已按创建顺序排列）；
    /// 都不命中取默认表单；都没有返回 <see langword="null"/>。
    /// </summary>
    public static FormDefinition? Select(IReadOnlyList<FormDefinition> forms, IReadOnlySet<Guid> userRoleIds) =>
        forms.FirstOrDefault(form => form.RoleIds.Any(userRoleIds.Contains))
        ?? forms.FirstOrDefault(form => form.IsDefault);
}
