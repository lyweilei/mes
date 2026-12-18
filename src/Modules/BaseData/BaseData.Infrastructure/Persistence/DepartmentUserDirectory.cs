using BaseData.Application.Departments;
using Microsoft.EntityFrameworkCore;

namespace BaseData.Infrastructure.Persistence;

/// <summary>部门对用户的两个依赖（负责人必须存在；有用户不可删除）：同一模块、同一 DbContext，直接查用户表。</summary>
internal sealed class DepartmentUserDirectory(BaseDataDbContext db) : IDepartmentUserDirectory
{
    public async Task<DepartmentUserInfo?> FindUserAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.Users.AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new DepartmentUserInfo(user.Name, user.Status == Domain.Users.UserStatuses.Active))
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

    public Task<bool> HasUsersAsync(Guid departmentId, CancellationToken cancellationToken) =>
        db.Users.AnyAsync(user => user.DepartmentIds.Contains(departmentId), cancellationToken);
}
