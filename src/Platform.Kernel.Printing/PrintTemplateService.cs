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
        return Result.Ok<IReadOnlyList<PrintTemplateSummaryDto>>([.. templates.Select(item => new PrintTemplateSummaryDto { Id = item.Id, Name = item.Name, IsDefault = item.IsDefault, IsSystem = item.IsSystem, IsLegacy = PrintLayoutDocument.Read(item.LayoutJson).IsLegacy, Version = item.Version })]);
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
        var template = PrintTemplate.Create(objectCode, request.Name!, request.IsDefault == true, request.Layout!, isSystem: false, now, userId);
        return await db.ExecuteInTransactionAsync<Result<PrintTemplateDto>>(
            async token =>
            {
                if (await LimitReachedAsync(template.ObjectCode, token).ConfigureAwait(false) is { } limit)
                {
                    return limit;
                }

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

                    if (template.IsSystem)
                    {
                        return PrintErrors.TemplateSystemReadonly;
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

                if (template.IsSystem)
                {
                    return PrintErrors.TemplateSystemReadonly;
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
            errors.AddRange(PrintLayoutV2Validator.Validate(request.Layout, printObject));
        }

        return errors.Count == 0 ? null : AppError.Validation(errors);
    }

    /// <summary>配置包里无法转换的旧版模板：只校验名称与旧版版面。</summary>
    internal static AppError? CheckLegacy(SavePrintTemplateRequest request, PrintLayout legacy, PrintObjectDefinition printObject)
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

        errors.AddRange(PrintLayoutValidator.Validate(legacy, printObject));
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

    /// <summary>复制：副本是可编辑的普通模板（系统模板复制后也一样），不设为默认；旧版模板原样复制。</summary>
    public async Task<Result<PrintTemplateDto>> CopyAsync(Guid id, CopyPrintTemplateRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var userId = tenantContext.UserId!.Value;
        var now = timeProvider.GetUtcNow();
        return await db.ExecuteInTransactionAsync<Result<PrintTemplateDto>>(
            async token =>
            {
                var source = await db.Templates.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id, token).ConfigureAwait(false);
                if (source is null)
                {
                    return AppError.NotFound();
                }

                if (await LimitReachedAsync(source.ObjectCode, token).ConfigureAwait(false) is { } limit)
                {
                    return limit;
                }

                var wanted = string.IsNullOrWhiteSpace(request.Name) ? $"{source.Name} {CopySuffix}" : request.Name.Trim();
                if (wanted.Length > PrintTemplate.NameMaxLength && !string.IsNullOrWhiteSpace(request.Name))
                {
                    return AppError.Validation(FieldError.Validation("name", "validation.max_length", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = PrintTemplate.NameMaxLength }));
                }

                var name = await UniqueNameAsync(source.ObjectCode, wanted, token).ConfigureAwait(false);
                var copy = PrintTemplate.Create(source.ObjectCode, name, isDefault: false, source.LayoutJson, isSystem: false, now, userId);
                db.Templates.Add(copy);
                await db.SaveChangesAsync(token).ConfigureAwait(false);
                return ToDto(copy);
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>设为默认（系统模板也可以）：同对象原默认模板随之取消。</summary>
    public async Task<Result<PrintTemplateDto>> SetDefaultAsync(Guid id, CancellationToken cancellationToken)
    {
        var userId = tenantContext.UserId!.Value;
        var now = timeProvider.GetUtcNow();
        return await db.ExecuteInTransactionAsync<Result<PrintTemplateDto>>(
            async token =>
            {
                var template = await db.Templates.FirstOrDefaultAsync(item => item.Id == id, token).ConfigureAwait(false);
                if (template is null)
                {
                    return AppError.NotFound();
                }

                if (!template.IsDefault)
                {
                    await DemoteOtherDefaultsAsync(template.ObjectCode, template.Id, becomesDefault: true, now, userId, token).ConfigureAwait(false);
                    template.SetDefault(true, now, userId);
                    await db.SaveChangesAsync(token).ConfigureAwait(false);
                }

                return ToDto(template);
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>导出模板设计（JSON）。附件引用不随导出带走；无法转换的旧版模板不能导出。</summary>
    public async Task<Result<PrintTemplateFileDto>> ExportAsync(Guid id, CancellationToken cancellationToken)
    {
        var template = await db.ExecuteInTransactionAsync(
            token => db.Templates.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id, token),
            cancellationToken).ConfigureAwait(false);
        if (template is null)
        {
            return AppError.NotFound();
        }

        if (PrintLayoutDocument.Read(template.LayoutJson).V2 is not { } layout)
        {
            return AppError.Validation(FieldError.Validation("layout", "validation.option_invalid"));
        }

        return new PrintTemplateFileDto { ObjectCode = template.ObjectCode, Name = template.Name, Layout = WithoutAttachments(layout) };
    }

    /// <summary>导入模板设计：校验格式与体积，元素 ID 重新分配，附件引用忽略，名称重名自动加序号；导入的是普通模板，不设默认。</summary>
    public async Task<Result<PrintTemplateDto>> ImportAsync(string objectCode, PrintTemplateFileDto file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (catalog.Find(objectCode) is not { } printObject)
        {
            return PrintErrors.ObjectNotPrintable;
        }

        if (file.Format != 1 || file.Layout is null || file.Layout.Version != PrintLayoutV2.CurrentVersion
            || PrintLayoutDocument.Serialize(file.Layout).Length > MaxImportChars)
        {
            return PrintErrors.TemplateImportInvalid;
        }

        var layout = Renumbered(WithoutAttachments(file.Layout));
        var name = string.IsNullOrWhiteSpace(file.Name) ? ImportedName : file.Name.Trim();
        if (name.Length > PrintTemplate.NameMaxLength)
        {
            name = name[..PrintTemplate.NameMaxLength];
        }

        var request = new SavePrintTemplateRequest { Name = name, Layout = layout };
        if (Check(request, printObject) is { } invalid)
        {
            return invalid;
        }

        var userId = tenantContext.UserId!.Value;
        var now = timeProvider.GetUtcNow();
        return await db.ExecuteInTransactionAsync<Result<PrintTemplateDto>>(
            async token =>
            {
                if (await LimitReachedAsync(printObject.ObjectCode, token).ConfigureAwait(false) is { } limit)
                {
                    return limit;
                }

                var unique = await UniqueNameAsync(printObject.ObjectCode, name, token).ConfigureAwait(false);
                var template = PrintTemplate.Create(printObject.ObjectCode, unique, isDefault: false, layout, isSystem: false, now, userId);
                db.Templates.Add(template);
                await db.SaveChangesAsync(token).ConfigureAwait(false);
                return ToDto(template);
            },
            cancellationToken).ConfigureAwait(false);
    }

    private const string CopySuffix = "副本";
    private const string ImportedName = "导入的模板";
    private const int MaxImportChars = 1_000_000;
    internal const int MaxTemplatesPerObject = 50;

    /// <summary>上传图片的附件引用只在本租户内有效，导出 / 导入都不带。</summary>
    internal static PrintLayoutV2 WithoutAttachments(PrintLayoutV2 layout) =>
        layout with { Elements = [.. layout.Elements.Select(element => element.AttachmentId is null ? element : element with { AttachmentId = null })] };

    /// <summary>导入后元素 ID 重新分配（e1、e2…），避免与外来 ID 冲突；「跟随」引用同步改成新 ID，指向不存在元素的引用保持原样交给校验器拒绝。</summary>
    internal static PrintLayoutV2 Renumbered(PrintLayoutV2 layout)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < layout.Elements.Count; index++)
        {
            map.TryAdd(layout.Elements[index].Id, $"e{index + 1}");
        }

        return layout with
        {
            Elements =
            [
                .. layout.Elements.Select((element, index) => element with
                {
                    Id = $"e{index + 1}",
                    FollowId = element.FollowId is { } follow && map.TryGetValue(follow, out var mapped) ? mapped : element.FollowId,
                }),
            ],
        };
    }

    private async Task<AppError?> LimitReachedAsync(string objectCode, CancellationToken cancellationToken)
    {
        var count = await db.Templates.AsNoTracking().CountAsync(item => item.ObjectCode == objectCode, cancellationToken).ConfigureAwait(false);
        return count >= MaxTemplatesPerObject
            ? new AppError(PrintErrors.TemplateLimit, new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = MaxTemplatesPerObject })
            : null;
    }

    /// <summary>名称重名时在末尾加序号（「名称 2」「名称 3」…），总长不超过上限。</summary>
    private async Task<string> UniqueNameAsync(string objectCode, string wanted, CancellationToken cancellationToken)
    {
        var names = (await db.Templates.AsNoTracking().Where(item => item.ObjectCode == objectCode).Select(item => item.Name).ToListAsync(cancellationToken).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);
        var baseName = wanted.Length > PrintTemplate.NameMaxLength ? wanted[..PrintTemplate.NameMaxLength] : wanted;
        var candidate = baseName;
        for (var number = 2; names.Contains(candidate); number++)
        {
            var suffix = " " + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            candidate = (baseName.Length + suffix.Length > PrintTemplate.NameMaxLength ? baseName[..(PrintTemplate.NameMaxLength - suffix.Length)] : baseName) + suffix;
        }

        return candidate;
    }

    private Task<IReadOnlyList<PrintFieldDto>> FieldsOfAsync(string objectCode, CancellationToken cancellationToken) =>
        new PrintFieldExpander(fieldProvider, options.Value.ReferenceExpandDepth).ExpandAsync(objectCode, cancellationToken);

    private static PrintTemplateDto ToDto(PrintTemplate template)
    {
        var stored = PrintLayoutDocument.Read(template.LayoutJson);
        return new PrintTemplateDto
        {
            Id = template.Id,
            ObjectCode = template.ObjectCode,
            Name = template.Name,
            IsDefault = template.IsDefault,
            IsSystem = template.IsSystem,
            IsLegacy = stored.IsLegacy,
            Layout = stored.V2,
            Version = template.Version,
        };
    }
}
