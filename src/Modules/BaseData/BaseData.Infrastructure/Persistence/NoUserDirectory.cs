using BaseData.Application.Departments;

namespace BaseData.Infrastructure.Persistence;

/// <summary>用户表（BE-102）尚未引入时的默认实现：没有任何用户，所以暂时不能设置负责人，也没有部门被用户占用。</summary>
internal sealed class NoUserDirectory : IDepartmentUserDirectory
{
    public Task<DepartmentUserInfo?> FindUserAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult<DepartmentUserInfo?>(null);

    public Task<bool> HasUsersAsync(Guid departmentId, CancellationToken cancellationToken) => Task.FromResult(false);
}
