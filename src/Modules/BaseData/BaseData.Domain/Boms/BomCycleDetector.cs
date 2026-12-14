namespace BaseData.Domain.Boms;

/// <summary>
/// 循环引用检测（F-B06 规则 2）：把「待保存 BOM 的父项」当作起点，看它的子项能否沿着各物料的<b>生效 BOM</b>回到父项。
/// 纯函数，不访问数据库：调用方先取出从各子项出发可达的全部「父项 → 子项」边。
/// </summary>
public static class BomCycleDetector
{
    /// <summary>
    /// 找出循环路径。返回 <see langword="null"/> 表示没有循环；否则返回 <c>[父项, 子项, …, 父项]</c> 的物料 ID 链
    /// （首尾相同，如父项 A 直接用 A 得到 <c>[A, A]</c>）。出现多个循环时，按子项出现顺序返回第一个，同一输入结果确定。
    /// </summary>
    /// <param name="parentId">待保存 BOM 的父项物料。</param>
    /// <param name="childIds">待保存 BOM 各行的子项物料（按行顺序）。</param>
    /// <param name="activeChildren">各物料的生效 BOM 的子项：物料 → 它的子项。不含待保存 BOM 自己的父项那一条。</param>
    public static IReadOnlyList<Guid>? FindCycle(Guid parentId, IReadOnlyList<Guid> childIds, IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> activeChildren)
    {
        ArgumentNullException.ThrowIfNull(childIds);
        ArgumentNullException.ThrowIfNull(activeChildren);

        var visited = new HashSet<Guid>();
        foreach (var child in childIds)
        {
            if (child == parentId)
            {
                return [parentId, parentId];
            }

            var path = new List<Guid> { parentId, child };
            if (Walk(child, parentId, activeChildren, visited, path))
            {
                return path;
            }
        }

        return null;
    }

    /// <summary>深度优先；<paramref name="visited"/> 在多个子项之间共享：已走过且没找到回路的物料不再重复走。</summary>
    private static bool Walk(Guid current, Guid target, IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> children, HashSet<Guid> visited, List<Guid> path)
    {
        if (!visited.Add(current) || !children.TryGetValue(current, out var next))
        {
            return false;
        }

        foreach (var node in next)
        {
            path.Add(node);
            if (node == target || Walk(node, target, children, visited, path))
            {
                return true;
            }

            path.RemoveAt(path.Count - 1);
        }

        return false;
    }
}
