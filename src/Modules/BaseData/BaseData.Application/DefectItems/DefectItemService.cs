using System.Text.Json.Nodes;
using BaseData.Contracts.DefectItems;
using BaseData.Domain.DefectItems;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using Platform.Kernel.Errors;
using Platform.Kernel.Lists;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Records;
using Platform.Kernel.Schemas;

namespace BaseData.Application.DefectItems;

/// <summary>
/// 不良品项用例（F-B11，BE-208）：读写、校验、编码、并发、列表查询等通用流程由内核 <see cref="RecordService{TEntity}"/> 提供，
/// 本类只声明 不良品项 自己的差异：字段映射、候选项、被引用后不可删除（只能停用）。
/// </summary>
public sealed class DefectItemService(
    IDefectItemRepository repository,
    IDefectItemReferences usage,
    RecordServiceDependencies dependencies,
    ITenantContext tenantContext)
    : RecordService<DefectItem>(repository, dependencies)
{
    protected override string ObjectCode => DefectItemObject.Code;

    protected override IReadOnlyList<RecordInputField> InputFields { get; } =
        [new(DefectItemFields.Code), new(DefectItemFields.Name), new(DefectItemFields.Status)];

    protected override RecordAccessors<DefectItem> Accessors { get; } = new(item => item.Id, item => item.Code, item => item.Version, item => item.Ext);

    /// <summary>候选项（引用字段 <c>lookupUrl</c>，契约 §3.4）：只含启用的不良品项，标签为「编号 名称」。</summary>
    public async Task<Result<LookupResponse>> LookupAsync(string? keyword, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var (currentPage, size) = Paging.Normalize(page, pageSize);
        return await repository.ExecuteInTransactionAsync<Result<LookupResponse>>(
            async token =>
            {
                var (items, total) = await repository.LookupAsync(keyword, currentPage, size, token).ConfigureAwait(false);
                return new LookupResponse
                {
                    Items = [.. items.Select(item => new LookupItem { Id = item.Id, Label = $"{item.Code} {item.Name}" })],
                    Total = total,
                    Page = currentPage,
                    PageSize = size,
                };
            },
            cancellationToken).ConfigureAwait(false);
    }

    protected override Result<DefectItem> CreateEntity(RecordValues input, string? code, JsonObject ext, DateTimeOffset now, Guid userId) =>
        DefectItem.Create(code, input.Text(DefectItemFields.Name), input.Text(DefectItemFields.Status), ext, now, userId);

    protected override Result UpdateEntity(DefectItem item, RecordValues input, JsonObject ext, DateTimeOffset now, Guid userId) =>
        item.Update(
            input.Has(DefectItemFields.Name) ? input.Text(DefectItemFields.Name) : item.Name,
            input.Has(DefectItemFields.Status) ? input.Text(DefectItemFields.Status) : item.Status,
            ext,
            now,
            userId);

    protected override void WriteValues(DefectItem item, RecordValueWriter writer)
    {
        writer.Add(DefectItemFields.Code, item.Code);
        writer.Add(DefectItemFields.Name, item.Name);
        writer.Add(DefectItemFields.Status, item.Status);
    }

    /// <summary>删除：被工序引用或已在报工中使用后不可删，只能停用。</summary>
    protected override async Task<Result> CheckDeletableAsync(DefectItem item, CancellationToken cancellationToken) =>
        await usage.IsReferencedAsync(item.Id, cancellationToken).ConfigureAwait(false)
            ? CommonErrors.RecordReferenced
            : Result.Ok();

    /// <summary>判定后、删除前被引用：外键兜底。</summary>
    protected override AppError? TranslateSaveFailure(Exception exception) =>
        exception is DefectItemReferencedException ? new AppError(CommonErrors.RecordReferenced) : null;
}
