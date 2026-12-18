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

    /// <summary>
    /// 先对部门行加排他锁再查：并发保存用户时对部门加的共享锁与它互斥，二者之一先提交，另一个才能继续，
    /// 因此「删除时没有用户」与「用户刚被分配到该部门」不会同时成立。
    /// </summary>
    public async Task<bool> HasUsersAsync(Guid departmentId, CancellationToken cancellationToken)
    {
        await db.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM basedata.department WHERE id = {departmentId} FOR UPDATE").ToListAsync(cancellationToken).ConfigureAwait(false);
        return await db.Users.AnyAsync(user => user.DepartmentIds.Contains(departmentId), cancellationToken).ConfigureAwait(false);
    }
}
