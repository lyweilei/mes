namespace BaseData.Domain.Departments;

/// <summary>部门树的规则（F-B07：不能把部门的上级设为它自己或它的下级）。</summary>
public static class DepartmentTree
{
    /// <summary>把 <paramref name="departmentId"/> 的上级设为 <paramref name="newParentId"/> 是否构成循环，见 <see cref="TreeRules.WouldCreateCycle"/>。</summary>
    public static bool WouldCreateCycle(Guid departmentId, Guid? newParentId, IReadOnlyDictionary<Guid, Guid?> parentOf) =>
        TreeRules.WouldCreateCycle(departmentId, newParentId, parentOf);
}
