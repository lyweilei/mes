using BaseData.Contracts.Departments;
using BaseData.Contracts.MaterialCategories;
using BaseData.Contracts.Materials;
using BaseData.Contracts.Routings;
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

/// <summary>物料的显示名（引用字段的 <c>display</c>，如 BOM 的父项与子项）：「编码 名称」，已停用的物料也照常返回。</summary>
internal sealed class MaterialDisplayResolver(BaseDataDbContext db) : IReferenceDisplayResolver
{
    public string ObjectCode => MaterialObject.Code;

    public Task<IReadOnlyDictionary<Guid, string>> GetDisplayAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<IReadOnlyDictionary<Guid, string>>(
            async token => await db.Materials.AsNoTracking()
                .Where(material => ids.Contains(material.Id))
                .ToDictionaryAsync(material => material.Id, material => material.Code + " " + material.Name, token).ConfigureAwait(false),
            cancellationToken);
}

/// <summary>工艺路线的显示名（引用字段的 <c>display</c>，如物料的默认工艺路线）：「编码 名称」，已失效的路线也照常返回。</summary>
internal sealed class RoutingDisplayResolver(BaseDataDbContext db) : IReferenceDisplayResolver
{
    public string ObjectCode => RoutingObject.Code;

    public Task<IReadOnlyDictionary<Guid, string>> GetDisplayAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<IReadOnlyDictionary<Guid, string>>(
            async token => await db.Routings.AsNoTracking()
                .Where(routing => ids.Contains(routing.Id))
                .ToDictionaryAsync(routing => routing.Id, routing => routing.Code + " " + routing.Name, token).ConfigureAwait(false),
            cancellationToken);
}

/// <summary>部门的显示名（引用字段的 <c>display</c>）：已停用的部门也返回名称。</summary>
internal sealed class DepartmentDisplayResolver(BaseDataDbContext db) : IReferenceDisplayResolver
{
    public string ObjectCode => DepartmentObject.Code;

    public Task<IReadOnlyDictionary<Guid, string>> GetDisplayAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<IReadOnlyDictionary<Guid, string>>(
            async token => await db.Departments.AsNoTracking()
                .Where(department => ids.Contains(department.Id))
                .ToDictionaryAsync(department => department.Id, department => department.Name, token).ConfigureAwait(false),
            cancellationToken);
}
