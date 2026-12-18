using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Permissions;

namespace BaseData.Infrastructure.Persistence;

/// <summary>组织架构查询：给权限内核展开数据范围（用户所属部门、部门及下级）。同一模块、同一 DbContext，直接查表。</summary>
internal sealed class OrganizationDirectory(BaseDataDbContext db) : IOrganizationDirectory
{
    public Task<IReadOnlySet<Guid>> GetUserDepartmentIdsAsync(Guid userId, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<IReadOnlySet<Guid>>(
            async token => (await db.Users.AsNoTracking()
                .Where(user => user.Id == userId)
                .Select(user => user.DepartmentIds)
                .SingleOrDefaultAsync(token).ConfigureAwait(false) ?? []).ToHashSet(),
            cancellationToken);

    public Task<IReadOnlySet<Guid>> GetExistingUserIdsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<IReadOnlySet<Guid>>(
            async token => (await db.Users.AsNoTracking()
                .Where(user => userIds.Contains(user.Id))
                .Select(user => user.Id)
                .ToListAsync(token).ConfigureAwait(false)).ToHashSet(),
            cancellationToken);

    public Task<DepartmentInfo?> GetDepartmentAsync(Guid departmentId, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(
            async token => await db.Departments.AsNoTracking()
                .Where(department => department.Id == departmentId)
                .Select(department => new DepartmentInfo(department.Id, department.Name, department.ParentDepartmentId, department.LeaderUserId))
                .SingleOrDefaultAsync(token).ConfigureAwait(false),
            cancellationToken);

    public Task<IReadOnlySet<Guid>> GetEnabledUserIdsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<IReadOnlySet<Guid>>(
            async token => (await db.Users.AsNoTracking()
                .Where(user => userIds.Contains(user.Id) && user.Status == Domain.Users.UserStatuses.Active)
                .Select(user => user.Id)
                .ToListAsync(token).ConfigureAwait(false)).ToHashSet(),
            cancellationToken);

    public Task<IReadOnlySet<Guid>> ExpandWithDescendantsAsync(IReadOnlyCollection<Guid> departmentIds, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<IReadOnlySet<Guid>>(
            async token =>
            {
                var parents = await db.Departments.AsNoTracking()
                    .Select(department => new { department.Id, department.ParentDepartmentId })
                    .ToListAsync(token).ConfigureAwait(false);
                var childrenOf = parents.Where(item => item.ParentDepartmentId is not null)
                    .ToLookup(item => item.ParentDepartmentId!.Value, item => item.Id);

                // 广度优先；visited 同时防止库中出现环时死循环
                var result = new HashSet<Guid>(departmentIds);
                var queue = new Queue<Guid>(departmentIds);
                while (queue.TryDequeue(out var current))
                {
                    foreach (var child in childrenOf[current].Where(result.Add))
                    {
                        queue.Enqueue(child);
                    }
                }

                return result;
            },
            cancellationToken);
}
