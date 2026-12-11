using Platform.Kernel.Permissions;

namespace BaseData.Application;

/// <summary>数据范围的可见性判定（F-K07）：本人 / 所属部门 / 所属部门及下级 / 全部，已由内核合并为 <see cref="DataScope"/>。</summary>
public static class DataScopeRules
{
    /// <summary>用户是否在范围内：范围含「本人」且就是自己，或用户所属任一部门在可见部门中。无部门的用户只有本人范围或「全部」才能看到。</summary>
    public static bool CanSeeUser(DataScope scope, Guid? me, Guid userId, IEnumerable<Guid> userDepartmentIds)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(userDepartmentIds);

        return scope.All
            || (scope.Self && me == userId)
            || userDepartmentIds.Any(scope.DepartmentIds.Contains);
    }

    /// <summary>部门是否在范围内：在可见部门中，或范围含「本人」且是用户自己所属的部门。</summary>
    public static bool CanSeeDepartment(DataScope scope, Guid departmentId, IReadOnlySet<Guid> myDepartmentIds)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(myDepartmentIds);

        return scope.All
            || scope.DepartmentIds.Contains(departmentId)
            || (scope.Self && myDepartmentIds.Contains(departmentId));
    }
}
