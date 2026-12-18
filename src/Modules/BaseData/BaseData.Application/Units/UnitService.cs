using System.Text.Json.Nodes;
using BaseData.Contracts.Units;
using BaseData.Domain.Units;
using BuildingBlocks.Errors;
using Platform.Kernel.Errors;
using Platform.Kernel.Lists;
using Platform.Kernel.Quantities;
using Platform.Kernel.Records;

namespace BaseData.Application.Units;

/// <summary>
/// 计量单位用例（F-B01，BE-113）：读写、校验、编码、并发、列表查询等通用流程由内核 <see cref="RecordService{TEntity}"/> 提供，
/// 本类只声明计量单位自己的差异：字段映射（精度位数为整数、状态与布尔列互转）、候选项、被物料使用后不可删除（只能停用）、
/// 开通租户时预置常用单位。精度与取舍规则修改只影响之后的录入与计算。
/// </summary>
public sealed class UnitService(IUnitRepository repository, IUnitUsage usage, RecordServiceDependencies dependencies)
    : RecordService<Unit>(repository, dependencies)
{
    /// <summary>开通租户时预置的常用单位：编码、名称、精度位数、取舍规则（PRD F-B01）。</summary>
    public static IReadOnlyList<(string Code, string Name, int Scale, RoundingRule Rounding)> DefaultUnits { get; } =
    [
        ("PCS", "个", 0, RoundingRule.HalfUp),
        ("ITEM", "件", 0, RoundingRule.HalfUp),
        ("SET", "套", 0, RoundingRule.HalfUp),
        ("BOX", "箱", 0, RoundingRule.HalfUp),
        ("KG", "千克", 3, RoundingRule.HalfUp),
        ("G", "克", 2, RoundingRule.HalfUp),
        ("T", "吨", 3, RoundingRule.HalfUp),
        ("M", "米", 3, RoundingRule.HalfUp),
        ("MM", "毫米", 2, RoundingRule.HalfUp),
        ("L", "升", 3, RoundingRule.HalfUp),
    ];

    protected override string ObjectCode => UnitObject.Code;

    protected override IReadOnlyList<RecordInputField> InputFields { get; } =
    [
        new(UnitFields.Code),
        new(UnitFields.Name),
        new(UnitFields.Scale, RecordInputKind.WholeNumber),
        new(UnitFields.Rounding),
        new(UnitFields.Status),
    ];

    protected override RecordAccessors<Unit> Accessors { get; } = new(item => item.Id, item => item.Code, item => item.Version, item => item.Ext);

    /// <summary>候选项（引用字段 <c>lookupUrl</c>，契约 §3.4）：只含启用的单位。</summary>
    public async Task<Result<LookupResponse>> LookupAsync(string? keyword, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        if (!Dependencies.TenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var (currentPage, size) = Paging.Normalize(page, pageSize);
        var (items, total) = await repository.ExecuteInTransactionAsync(token => repository.LookupAsync(keyword, currentPage, size, token), cancellationToken).ConfigureAwait(false);
        return new LookupResponse { Items = [.. items.Select(unit => new LookupItem { Id = unit.Id, Label = unit.Name })], Total = total, Page = currentPage, PageSize = size };
    }

    protected override Result<Unit> CreateEntity(RecordValues input, string? code, JsonObject ext, DateTimeOffset now, Guid userId) =>
        Unit.Create(code, input.Text(UnitFields.Name), input.WholeNumber(UnitFields.Scale), input.Text(UnitFields.Rounding), input.Text(UnitFields.Status), ext, now, userId);

    protected override Result UpdateEntity(Unit item, RecordValues input, JsonObject ext, DateTimeOffset now, Guid userId) =>
        item.Update(
            input.Has(UnitFields.Name) ? input.Text(UnitFields.Name) : item.Name,
            input.Has(UnitFields.Scale) ? input.WholeNumber(UnitFields.Scale) : item.Scale,
            input.Has(UnitFields.Rounding) ? input.Text(UnitFields.Rounding) : QuantityRounding.ToWire(item.Rounding),
            input.Has(UnitFields.Status) ? input.Text(UnitFields.Status) : item.Status,
            ext,
            now,
            userId);

    protected override void WriteValues(Unit item, RecordValueWriter writer)
    {
        writer.Add(UnitFields.Code, item.Code);
        writer.Add(UnitFields.Name, item.Name);
        writer.Add(UnitFields.Scale, item.Scale);
        writer.Add(UnitFields.Rounding, QuantityRounding.ToWire(item.Rounding));
        writer.Add(UnitFields.Status, item.Status);
    }

    /// <summary>删除：被物料使用的单位不可删除，只能停用（F-B01）。</summary>
    protected override async Task<Result> CheckDeletableAsync(Unit item, CancellationToken cancellationToken) =>
        await usage.IsUsedAsync(item.Id, cancellationToken).ConfigureAwait(false) ? CommonErrors.RecordReferenced : Result.Ok();

    /// <summary>
    /// 开通租户时预置常用单位（<see cref="DefaultUnits"/>）。幂等：已存在的编码跳过（租户改过的不覆盖）；并发开通由唯一索引兜底，已被他人建好视为成功。
    /// </summary>
    public async Task EnsureDefaultUnitsAsync(CancellationToken cancellationToken)
    {
        if (!Dependencies.TenantContext.IsResolved)
        {
            throw new InvalidOperationException("预置计量单位前必须确定租户上下文。");
        }

        try
        {
            await repository.ExecuteInTransactionAsync(
                async token =>
                {
                    var now = Dependencies.Time.GetUtcNow();
                    foreach (var (code, name, scale, rounding) in DefaultUnits)
                    {
                        if (await repository.CodeExistsAsync(code, token).ConfigureAwait(false))
                        {
                            continue;
                        }

                        var created = Unit.Create(code, name, scale, QuantityRounding.ToWire(rounding), UnitStatuses.Active, [], now, null);
                        repository.Add(created.Value); // 预置数据必然合法
                    }

                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return true;
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (UnitCodeDuplicatedException)
        {
            // 并发开通：另一个事务已建好，整体回滚，由它的结果为准；再来一遍补齐缺的
            await EnsureDefaultUnitsAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
