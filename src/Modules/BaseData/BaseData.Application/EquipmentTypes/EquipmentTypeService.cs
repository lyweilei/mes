using System.Text.Json.Nodes;
using BaseData.Contracts.EquipmentTypes;
using BaseData.Domain.EquipmentTypes;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using Platform.Kernel.Errors;
using Platform.Kernel.Lists;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Records;
using Platform.Kernel.Schemas;

namespace BaseData.Application.EquipmentTypes;

/// <summary>
/// 设备类型用例（F-B08，BE-305）：读写、校验、编码、并发、列表查询等通用流程由内核 <see cref="RecordService{TEntity}"/> 提供，
/// 本类只声明 设备类型 自己的差异：字段映射、候选项、被引用后不可删除（只能停用）。
/// </summary>
public sealed class EquipmentTypeService(
    IEquipmentTypeRepository repository,
    IEquipmentTypeReferences usage,
    RecordServiceDependencies dependencies,
    ITenantContext tenantContext)
    : RecordService<EquipmentType>(repository, dependencies)
{
    protected override string ObjectCode => EquipmentTypeObject.Code;

    protected override IReadOnlyList<RecordInputField> InputFields { get; } =
        [new(EquipmentTypeFields.Code), new(EquipmentTypeFields.Name), new(EquipmentTypeFields.Status)];

    protected override RecordAccessors<EquipmentType> Accessors { get; } = new(item => item.Id, item => item.Code, item => item.Version, item => item.Ext);

    /// <summary>候选项（引用字段 <c>lookupUrl</c>，契约 §3.4）：只含启用的设备类型，标签为「编号 名称」。</summary>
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

    protected override Result<EquipmentType> CreateEntity(RecordValues input, string? code, JsonObject ext, DateTimeOffset now, Guid userId) =>
        EquipmentType.Create(code, input.Text(EquipmentTypeFields.Name), input.Text(EquipmentTypeFields.Status), ext, now, userId);

    protected override Result UpdateEntity(EquipmentType item, RecordValues input, JsonObject ext, DateTimeOffset now, Guid userId) =>
        item.Update(
            input.Has(EquipmentTypeFields.Name) ? input.Text(EquipmentTypeFields.Name) : item.Name,
            input.Has(EquipmentTypeFields.Status) ? input.Text(EquipmentTypeFields.Status) : item.Status,
            ext,
            now,
            userId);

    protected override void WriteValues(EquipmentType item, RecordValueWriter writer)
    {
        writer.Add(EquipmentTypeFields.Code, item.Code);
        writer.Add(EquipmentTypeFields.Name, item.Name);
        writer.Add(EquipmentTypeFields.Status, item.Status);
    }

    /// <summary>删除：被设备引用后不可删，只能停用。</summary>
    protected override async Task<Result> CheckDeletableAsync(EquipmentType item, CancellationToken cancellationToken) =>
        await usage.IsReferencedAsync(item.Id, cancellationToken).ConfigureAwait(false)
            ? CommonErrors.RecordReferenced
            : Result.Ok();

    /// <summary>判定后、删除前被引用：外键兜底。</summary>
    protected override AppError? TranslateSaveFailure(Exception exception) =>
        exception is EquipmentTypeReferencedException ? new AppError(CommonErrors.RecordReferenced) : null;
}
