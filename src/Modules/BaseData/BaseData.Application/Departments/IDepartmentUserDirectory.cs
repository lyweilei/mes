namespace BaseData.Application.Departments;

/// <summary>
/// 部门对用户（F-B09）的两个依赖：负责人必须是存在的用户；有用户属于该部门时不可删除。用户表在 BE-102 引入，
/// 届时由用户模块实现替换默认实现（<c>NoUserDirectory</c>：当前没有任何用户）。在部门用例的事务内调用。
/// </summary>
public interface IDepartmentUserDirectory
{
    /// <summary>按 ID 查用户；不存在（含属于其他租户）返回 <see langword="null"/>。</summary>
    Task<DepartmentUserInfo?> FindUserAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>是否有用户属于该部门（不论启用与否）。</summary>
    Task<bool> HasUsersAsync(Guid departmentId, CancellationToken cancellationToken);
}

/// <param name="Name">用户姓名，用于「已停用」提示。</param>
/// <param name="IsEnabled">用户是否启用。</param>
public sealed record DepartmentUserInfo(string Name, bool IsEnabled);
