using System.Text.Json;
using System.Text.Json.Nodes;
using BaseData.Domain;
using BaseData.Domain.MaterialCategories;
using BuildingBlocks.Errors;
using Platform.Kernel.Errors;
using Platform.Kernel.Lists;
using Platform.Kernel.Metadata;
using Platform.Kernel.Records;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace BaseData.Application.MaterialCategories;

/// <summary>
/// 物料分类用例（F-B02，BE-114）：读写、校验、编码、并发、列表查询等通用流程由内核 <see cref="RecordService{TEntity}"/> 提供，
/// 本类只声明分类自己的差异：字段映射；上级必须存在，且不能是自己或自己的下级（改上级前先锁树）；有子分类或物料的分类不可删除。
/// 列表是租户的全部分类（平铺），前端按 <c>parentId</c> 组树。
/// </summary>
public sealed class MaterialCategoryService(IMaterialCategoryRepository repository, IMaterialCategoryUsage usage, RecordServiceDependencies dependencies)
    : RecordService<MaterialCategory>(repository, dependencies)
{
    protected override string ObjectCode => BaseData.Contracts.MaterialCategories.MaterialCategoryObject.Code;

    protected override IReadOnlyList<RecordInputField> InputFields { get; } =
    [
        new(MaterialCategoryFields.Code),
        new(MaterialCategoryFields.Name),
        new(MaterialCategoryFields.ParentId, RecordInputKind.Reference),
        new(MaterialCategoryFields.CodeSegment),
    ];

    protected override RecordAccessors<MaterialCategory> Accessors { get; } = new(item => item.Id, item => item.Code, item => item.Version, item => item.Ext);

    protected override bool ChecksReferences => true;

    /// <summary>候选项（引用字段 <c>lookupUrl</c>，契约 §3.4）。</summary>
    public async Task<Result<LookupResponse>> LookupAsync(string? keyword, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        if (!Dependencies.TenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var (currentPage, size) = Paging.Normalize(page, pageSize);
        var (items, total) = await repository.ExecuteInTransactionAsync(token => repository.LookupAsync(keyword, currentPage, size, token), cancellationToken).ConfigureAwait(false);
        return new LookupResponse { Items = [.. items.Select(category => new LookupItem { Id = category.Id, Label = category.Name })], Total = total, Page = currentPage, PageSize = size };
    }

    protected override Result<MaterialCategory> CreateEntity(RecordValues input, string? code, JsonObject ext, DateTimeOffset now, Guid userId) =>
        MaterialCategory.Create(code, input.Text(MaterialCategoryFields.Name), input.Reference(MaterialCategoryFields.ParentId), input.Text(MaterialCategoryFields.CodeSegment), ext, now, userId);

    protected override Result UpdateEntity(MaterialCategory item, RecordValues input, JsonObject ext, DateTimeOffset now, Guid userId) =>
        item.Update(
            input.Has(MaterialCategoryFields.Name) ? input.Text(MaterialCategoryFields.Name) : item.Name,
            ParentIdOf(input, item),
            input.Has(MaterialCategoryFields.CodeSegment) ? input.Text(MaterialCategoryFields.CodeSegment) : item.CodeSegment,
            ext,
            now,
            userId);

    protected override void WriteValues(MaterialCategory item, RecordValueWriter writer)
    {
        writer.Add(MaterialCategoryFields.Code, item.Code);
        writer.Add(MaterialCategoryFields.Name, item.Name);
        writer.Add(MaterialCategoryFields.ParentId, item.ParentId);
        writer.Add(MaterialCategoryFields.CodeSegment, item.CodeSegment);
    }

    /// <summary>上级必须存在；修改上级时先锁树再读，上级不能是自己或自己的下级（并发修改合起来也不会成环）。</summary>
    protected override async Task<Result> CheckReferencesAsync(RecordValues input, MaterialCategory? existing, CancellationToken cancellationToken)
    {
        var parentId = existing is null ? input.Reference(MaterialCategoryFields.ParentId) : ParentIdOf(input, existing);
        if (existing is not null && parentId != existing.ParentId)
        {
            await repository.LockTreeAsync(cancellationToken).ConfigureAwait(false);
            var parentOf = await repository.GetParentMapAsync(cancellationToken).ConfigureAwait(false);
            if (TreeRules.WouldCreateCycle(existing.Id, parentId, parentOf))
            {
                return MaterialCategoryErrors.CircularParent;
            }
        }

        if ((existing is null || parentId != existing.ParentId)
            && parentId is { } parent && await repository.FindAsync(parent, cancellationToken).ConfigureAwait(false) is null)
        {
            return ParentInvalid();
        }

        return Result.Ok();
    }

    /// <summary>删除：有子分类或物料时不可删除（F-B02）。</summary>
    protected override async Task<Result> CheckDeletableAsync(MaterialCategory item, CancellationToken cancellationToken)
    {
        if (await repository.HasChildrenAsync(item.Id, cancellationToken).ConfigureAwait(false))
        {
            return MaterialCategoryErrors.HasChildren;
        }

        return await usage.HasMaterialsAsync(item.Id, cancellationToken).ConfigureAwait(false) ? CommonErrors.RecordReferenced : Result.Ok();
    }

    protected override async Task AddDisplayAsync(MaterialCategory item, ObjectFieldSet fields, IDictionary<string, JsonElement> display, CancellationToken cancellationToken)
    {
        if (item.ParentId is { } parentId
            && fields.Fields.Any(field => field.Key == MaterialCategoryFields.ParentId)
            && await repository.FindAsync(parentId, cancellationToken).ConfigureAwait(false) is { } parent)
        {
            display[MaterialCategoryFields.ParentId] = JsonSerializer.SerializeToElement(parent.Name);
        }
    }

    /// <summary>校验之后上级被并发删除（新增 / 修改）；或之后又有人在它下面新增了分类（删除）：外键兜底。</summary>
    protected override AppError? TranslateSaveFailure(Exception exception) => exception switch
    {
        MaterialCategoryRelationViolatedException => ParentInvalid(),
        MaterialCategoryChildrenAppearedException => MaterialCategoryErrors.HasChildren,
        _ => null,
    };

    private static Guid? ParentIdOf(RecordValues input, MaterialCategory item) =>
        input.Has(MaterialCategoryFields.ParentId) ? input.Reference(MaterialCategoryFields.ParentId) : item.ParentId;

    private static AppError ParentInvalid() =>
        AppError.Validation(FieldError.Validation(MaterialCategoryFields.ParentId, "validation.reference_invalid"));
}
