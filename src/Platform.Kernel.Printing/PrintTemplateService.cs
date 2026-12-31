using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Platform.Kernel.Errors;
using Platform.Kernel.Metadata;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Printing.Domain;
using Platform.Kernel.Printing.Persistence;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.Printing;

/// <summary>
/// 打印模板管理用例（F-K08，BE-302）：可打印对象与设计器可选字段、模板的增删改查（权限 <c>kernel.print_template.manage</c> 由接口声明）、
/// 按对象列出可选模板（打印时选模板，只要有该对象的打印权限）。Scoped。
/// </summary>
internal sealed class PrintTemplateService(
    PrintDbContext db,
    PrintCatalog catalog,
    IObjectFieldProvider fieldProvider,
    PrintAccess access,
    ITenantContext tenantContext,
    IOptions<PrintOptions> options,
    TimeProvider timeProvider)
{
    public IReadOnlyList<PrintObjectDto> ListObjects() =>
        [.. catalog.All.Select(item => new PrintObjectDto
        {
            Code = item.ObjectCode,
            PrintPermission = item.PrintPermission,
            Details = [.. item.Details.Select(detail => new PrintDetailDto { Key = detail.Key, ObjectCode = detail.ObjectCode })],
        })];

    public async Task<Result<PrintFieldsDto>> GetFieldsAsync(string objectCode, CancellationToken cancellationToken)
    {
        if (catalog.Find(objectCode) is not { } printObject)
        {
            return PrintErrors.ObjectNotPrintable;
        }

        var fields = await FieldsOfAsync(printObject.ObjectCode, cancellationToken).ConfigureAwait(false);
        var details = new List<PrintDetailFieldsDto>();
        foreach (var detail in printObject.Details)
        {
            details.Add(new PrintDetailFieldsDto
            {
                Key = detail.Key,
                Fields = detail.ObjectCode is null ? [] : await FieldsOfAsync(detail.ObjectCode, cancellationToken).ConfigureAwait(false),
            });
        }

        return new PrintFieldsDto
        {
            ObjectCode = printObject.ObjectCode,
            Fields = fields,
            Details = details,
            SystemVariables = PrintSystemVariables.All,
            MaxImagesPerRecord = options.Value.MaxImagesPerRecord,
        };
    }

    /// <summary>某对象的模板，按创建顺序。打印时选模板用，需要该对象的打印权限。</summary>
    public async Task<Result<IReadOnlyList<PrintTemplateSummaryDto>>> ListAsync(string objectCode, CancellationToken cancellationToken)
    {
        var allowed = await access.AuthorizeAsync(objectCode, cancellationToken).ConfigureAwait(false);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        var templates = await LoadAsync(objectCode, cancellationToken).ConfigureAwait(false);
        return Result.Ok<IReadOnlyList<PrintTemplateSummaryDto>>([.. templates.Select(item => new PrintTemplateSummaryDto { Id = item.Id, Name = item.Name, IsDefault = item.IsDefault, Version = item.Version })]);
    }

    public async Task<Result<PrintTemplateDto>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var template = await db.ExecuteInTransactionAsync(
            token => db.Templates.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id, token),
            cancellationToken).ConfigureAwait(false);
        return template is null ? AppError.NotFound() : ToDto(template);
    }

    public async Task<Result<PrintTemplateDto>> CreateAsync(string objectCode, SavePrintTemplateRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (catalog.Find(objectCode) is not { } printObject)
        {
            return PrintErrors.ObjectNotPrintable;
        }

        if (Check(request, printObject) is { } invalid)
        {
            return invalid;
        }

        var userId = tenantContext.UserId!.Value;
        var now = timeProvider.GetUtcNow();
        var template = PrintTemplate.Create(objectCode, request.Name!, request.IsDefault == true, request.Layout!, now, userId);
        return await db.ExecuteInTransactionAsync<Result<PrintTemplateDto>>(
            async token =>
            {
                if (await DuplicateAsync(template.ObjectCode, template.Id, template.Name, token).ConfigureAwait(false) is { } duplicate)
                {
                    return duplicate;
                }

                await DemoteOtherDefaultsAsync(template.ObjectCode, template.Id, template.IsDefault, now, userId, token).ConfigureAwait(false);
                db.Templates.Add(template);
                await db.SaveChangesAsync(token).ConfigureAwait(false);
                return ToDto(template);
            },
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<PrintTemplateDto>> UpdateAsync(Guid id, SavePrintTemplateRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Version is not { } version)
        {
            return AppError.Validation(FieldError.Validation("version", "validation.required"));
        }

        var userId = tenantContext.UserId!.Value;
        var now = timeProvider.GetUtcNow();
        try
        {
            return await db.ExecuteInTransactionAsync<Result<PrintTemplateDto>>(
                async token =>
                {
                    var template = await db.Templates.FirstOrDefaultAsync(item => item.Id == id, token).ConfigureAwait(false);
                    if (template is null)
                    {
                        return AppError.NotFound();
                    }

                    // 对象来自库里的模板本身，请求不能改变模板所属对象
                    if (catalog.Find(template.ObjectCode) is not { } printObject)
                    {
                        return PrintErrors.ObjectNotPrintable;
                    }

                    if (Check(request, printObject) is { } invalid)
                    {
                        return invalid;
                    }

                    if (await DuplicateAsync(template.ObjectCode, template.Id, request.Name!.Trim(), token).ConfigureAwait(false) is { } duplicate)
                    {
                        return duplicate;
                    }

                    // 先把原默认模板降级并落库，再改本套：同一次保存里两者的执行顺序不确定，会撞唯一索引 ux_print_template_default
                    await DemoteOtherDefaultsAsync(template.ObjectCode, template.Id, request.IsDefault == true, now, userId, token).ConfigureAwait(false);
                    template.Update(request.Name!, request.IsDefault == true, request.Layout!, now, userId);
                    db.ExpectVersion(template, version);
                    await db.SaveChangesAsync(token).ConfigureAwait(false);
                    return ToDto(template);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken) =>
        await db.ExecuteInTransactionAsync<Result>(
            async token =>
            {
                var template = await db.Templates.FirstOrDefaultAsync(item => item.Id == id, token).ConfigureAwait(false);
                if (template is null)
                {
                    return AppError.NotFound();
                }

                db.Templates.Remove(template);
                await db.SaveChangesAsync(token).ConfigureAwait(false);
                return Result.Ok();
            },
            cancellationToken).ConfigureAwait(false);

    /// <summary>某对象的模板，按创建顺序。</summary>
    internal Task<IReadOnlyList<PrintTemplate>> LoadAsync(string objectCode, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<IReadOnlyList<PrintTemplate>>(
            async token => (await db.Templates.AsNoTracking().Where(item => item.ObjectCode == objectCode).ToListAsync(token).ConfigureAwait(false))
                .OrderBy(item => item.CreatedAt).ThenBy(item => item.Id).ToList(),
            cancellationToken);

    internal static AppError? Check(SavePrintTemplateRequest request, PrintObjectDefinition printObject)
    {
        var errors = new List<FieldError>();
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            errors.Add(FieldError.Validation("name", "validation.required"));
        }
        else if (request.Name.Trim().Length > PrintTemplate.NameMaxLength)
        {
            errors.Add(FieldError.Validation("name", "validation.max_length", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = PrintTemplate.NameMaxLength }));
        }

        if (request.Layout is null)
        {
            errors.Add(FieldError.Validation("layout", "validation.required"));
        }
        else
        {
            errors.AddRange(PrintLayoutValidator.Validate(request.Layout, printObject));
        }

        return errors.Count == 0 ? null : AppError.Validation(errors);
    }

    private async Task<AppError?> DuplicateAsync(string objectCode, Guid id, string name, CancellationToken cancellationToken)
    {
        var exists = await db.Templates.AsNoTracking()
            .AnyAsync(item => item.ObjectCode == objectCode && item.Id != id && item.Name == name, cancellationToken).ConfigureAwait(false);
        return exists ? new AppError(PrintErrors.NameDuplicate, new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = name }) : null;
    }

    /// <summary>把同对象下原默认模板降级并立即落库（调用方此时不能有待保存的本套改动）。</summary>
    private async Task DemoteOtherDefaultsAsync(string objectCode, Guid id, bool becomesDefault, DateTimeOffset now, Guid userId, CancellationToken cancellationToken)
    {
        if (!becomesDefault)
        {
            return;
        }

        var defaults = await db.Templates
            .Where(item => item.ObjectCode == objectCode && item.Id != id && item.IsDefault)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (defaults.Count == 0)
        {
            return;
        }

        foreach (var other in defaults)
        {
            other.ClearDefault(now, userId);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private Task<IReadOnlyList<PrintFieldDto>> FieldsOfAsync(string objectCode, CancellationToken cancellationToken) =>
        new PrintFieldExpander(fieldProvider, options.Value.ReferenceExpandDepth).ExpandAsync(objectCode, cancellationToken);

    private static PrintTemplateDto ToDto(PrintTemplate template) => new()
    {
        Id = template.Id,
        ObjectCode = template.ObjectCode,
        Name = template.Name,
        IsDefault = template.IsDefault,
        Layout = template.Layout,
        Version = template.Version,
    };
}
