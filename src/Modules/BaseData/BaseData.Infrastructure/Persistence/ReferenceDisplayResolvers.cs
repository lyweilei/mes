using BaseData.Contracts.MaterialCategories;
using BaseData.Contracts.Units;
using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Lists;

namespace BaseData.Infrastructure.Persistence;

/// <summary>物料分类的显示名（引用字段的 <c>display</c>）：已停用 / 任何状态的分类都照常返回名称。</summary>
internal sealed class MaterialCategoryDisplayResolver(BaseDataDbContext db) : IReferenceDisplayResolver
{
    public string ObjectCode => MaterialCategoryObject.Code;

    public Task<IReadOnlyDictionary<Guid, string>> GetDisplayAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<IReadOnlyDictionary<Guid, string>>(
            async token => await db.MaterialCategories.AsNoTracking()
                .Where(category => ids.Contains(category.Id))
                .ToDictionaryAsync(category => category.Id, category => category.Name, token).ConfigureAwait(false),
            cancellationToken);
}

/// <summary>计量单位的显示名（引用字段的 <c>display</c>）：已停用的单位也返回名称。</summary>
internal sealed class UnitDisplayResolver(BaseDataDbContext db) : IReferenceDisplayResolver
{
    public string ObjectCode => UnitObject.Code;

    public Task<IReadOnlyDictionary<Guid, string>> GetDisplayAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<IReadOnlyDictionary<Guid, string>>(
            async token => await db.Units.AsNoTracking()
                .Where(unit => ids.Contains(unit.Id))
                .ToDictionaryAsync(unit => unit.Id, unit => unit.Name, token).ConfigureAwait(false),
            cancellationToken);
}
