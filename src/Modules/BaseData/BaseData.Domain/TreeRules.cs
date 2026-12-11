namespace BaseData.Domain;

/// <summary>树形资料（部门、物料分类）共用的规则：上级不能是自己或自己的下级。</summary>
public static class TreeRules
{
    /// <summary>
    /// 把 <paramref name="id"/> 的上级设为 <paramref name="newParentId"/> 是否构成循环：新上级是它自己，
    /// 或沿新上级向上走能走到它（即新上级是它的下级）。<paramref name="parentOf"/> 为全部节点的「ID → 上级 ID」。
    /// </summary>
    public static bool WouldCreateCycle(Guid id, Guid? newParentId, IReadOnlyDictionary<Guid, Guid?> parentOf)
    {
        ArgumentNullException.ThrowIfNull(parentOf);

        var visited = new HashSet<Guid>();
        for (var current = newParentId; current is { } node; parentOf.TryGetValue(node, out current))
        {
            if (node == id)
            {
                return true;
            }

            if (!visited.Add(node))
            {
                return true; // 库中已有环：一律拒绝，避免死循环
            }
        }

        return false;
    }
}
