namespace BaseData.Domain.Departments;

/// <summary>部门树的规则（F-B07：不能把部门的上级设为它自己或它的下级）。</summary>
public static class DepartmentTree
{
    /// <summary>
    /// 把 <paramref name="departmentId"/> 的上级设为 <paramref name="newParentId"/> 是否构成循环：新上级是它自己，
    /// 或沿新上级向上走能走到它（即新上级是它的下级）。<paramref name="parentOf"/> 为全部部门的「ID → 上级 ID」。
    /// </summary>
    public static bool WouldCreateCycle(Guid departmentId, Guid? newParentId, IReadOnlyDictionary<Guid, Guid?> parentOf)
    {
        ArgumentNullException.ThrowIfNull(parentOf);

        var visited = new HashSet<Guid>();
        for (var current = newParentId; current is { } id; parentOf.TryGetValue(id, out current))
        {
            if (id == departmentId)
            {
                return true;
            }

            if (!visited.Add(id))
            {
                return true; // 库中已有环：一律拒绝，避免死循环
            }
        }

        return false;
    }
}
