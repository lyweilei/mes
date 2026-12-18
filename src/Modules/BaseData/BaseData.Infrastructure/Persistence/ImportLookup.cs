using BaseData.Application.Import;
using Microsoft.EntityFrameworkCore;

namespace BaseData.Infrastructure.Persistence;

internal sealed class ImportLookup(BaseDataDbContext db) : IImportLookup
{
    public Task<IReadOnlyList<Guid>> FindUnitsAsync(string text, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<IReadOnlyList<Guid>>(
            async token =>
            {
                var byCode = await db.Units.AsNoTracking().Where(unit => unit.Code == text).Select(unit => unit.Id).ToListAsync(token).ConfigureAwait(false);
                return byCode.Count > 0
                    ? byCode
                    : await db.Units.AsNoTracking().Where(unit => unit.Name == text).Select(unit => unit.Id).Take(2).ToListAsync(token).ConfigureAwait(false);
            },
            cancellationToken);

    public Task<IReadOnlyList<Guid>> FindCategoriesAsync(string text, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<IReadOnlyList<Guid>>(
            async token =>
            {
                var byCode = await db.MaterialCategories.AsNoTracking().Where(category => category.Code == text).Select(category => category.Id).ToListAsync(token).ConfigureAwait(false);
                return byCode.Count > 0
                    ? byCode
                    : await db.MaterialCategories.AsNoTracking().Where(category => category.Name == text).Select(category => category.Id).Take(2).ToListAsync(token).ConfigureAwait(false);
            },
            cancellationToken);

    public Task<IReadOnlyDictionary<string, Guid>> FindMaterialsByCodeAsync(IReadOnlyCollection<string> codes, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<IReadOnlyDictionary<string, Guid>>(
            async token =>
            {
                var found = await db.Materials.AsNoTracking()
                    .Where(material => codes.Contains(material.Code))
                    .Select(material => new { material.Code, material.Id })
                    .ToListAsync(token)
                    .ConfigureAwait(false);
                return found.ToDictionary(item => item.Code, item => item.Id, StringComparer.Ordinal);
            },
            cancellationToken);

    public Task<bool> MaterialCodeExistsAsync(string code, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(token => db.Materials.AnyAsync(material => material.Code == code, token), cancellationToken);

    public Task<bool> BomCodeExistsAsync(string code, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(token => db.Boms.AnyAsync(bom => bom.Code == code, token), cancellationToken);

    public Task<IReadOnlyList<Guid>> FindDepartmentsAsync(string text, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<IReadOnlyList<Guid>>(
            async token =>
            {
                var byCode = await db.Departments.AsNoTracking().Where(department => department.Code == text).Select(department => department.Id).ToListAsync(token).ConfigureAwait(false);
                return byCode.Count > 0
                    ? byCode
                    : await db.Departments.AsNoTracking().Where(department => department.Name == text).Select(department => department.Id).Take(2).ToListAsync(token).ConfigureAwait(false);
            },
            cancellationToken);

    public Task<bool> UserAccountExistsAsync(string account, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(token => db.Users.AnyAsync(user => user.Account == account, token), cancellationToken);
}
