namespace Platform.Kernel.Permissions;

/// <summary>当前用户的功能权限。Scoped，同一请求内只读一次库；权限变更在下一个请求即生效（F-K07）。</summary>
public interface IPermissionService
{
    /// <summary>当前用户的有效功能权限；未登录或没有任何角色时为 <see cref="EffectivePermissions.None"/>。</summary>
    Task<EffectivePermissions> GetAsync(CancellationToken cancellationToken);
}

/// <summary>当前用户对某业务对象的数据范围。</summary>
public interface IDataScopeProvider
{
    /// <summary>角色上为该对象单独设定的范围优先，否则用角色的默认范围；多个角色取并集；租户管理员为全部。</summary>
    Task<DataScope> GetAsync(string objectCode, CancellationToken cancellationToken);
}

/// <summary>当前用户对某业务对象的字段权限。</summary>
public interface IFieldAccessProvider
{
    /// <summary>
    /// 每个角色未设置的字段按可编辑算，多个角色取最宽松的：只有所有角色都限制该字段时才受限。租户管理员不受限。
    /// </summary>
    Task<FieldAccess> GetAsync(string objectCode, CancellationToken cancellationToken);
}

/// <summary>角色目录：表单设计（F-K02）按角色分配表单时，需要知道当前用户的角色，以及设计里填的角色是否存在。</summary>
public interface IRoleDirectory
{
    /// <summary>当前用户所属的全部角色 ID；未登录或没有角色时为空。每个请求读一次库。</summary>
    Task<IReadOnlySet<Guid>> GetCurrentUserRoleIdsAsync(CancellationToken cancellationToken);

    /// <summary>角色的全部成员用户（审批流「角色」节点，BE-206）。</summary>
    Task<IReadOnlySet<Guid>> GetRoleUserIdsAsync(Guid roleId, CancellationToken cancellationToken);

    /// <summary>预置角色（<see cref="PresetRoles"/> 的键，如租户管理员）的全部成员；角色不存在时为空（通知租户管理员，BE-203）。</summary>
    Task<IReadOnlySet<Guid>> GetPresetRoleUserIdsAsync(string presetKey, CancellationToken cancellationToken);

    /// <summary>给定角色 ID 中真实存在的那些（当前租户内）。</summary>
    Task<IReadOnlySet<Guid>> GetExistingRoleIdsAsync(IReadOnlyCollection<Guid> roleIds, CancellationToken cancellationToken);
}

/// <summary>
/// 组织架构（部门、用户所属部门）由基础资料模块持有，内核只通过本抽象读取，用于展开数据权限范围。
/// 由基础资料模块实现，在调用方的租户上下文内执行。
/// </summary>
public interface IOrganizationDirectory
{
    /// <summary>用户所属的部门；没有则为空。</summary>
    Task<IReadOnlySet<Guid>> GetUserDepartmentIdsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>给定用户 ID 中真实存在的那些（设置角色成员时校验）。</summary>
    Task<IReadOnlySet<Guid>> GetExistingUserIdsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);

    /// <summary>部门的上级与负责人（审批流「上级」「部门负责人」节点，BE-206）；部门不存在时为空。</summary>
    Task<DepartmentInfo?> GetDepartmentAsync(Guid departmentId, CancellationToken cancellationToken);

    /// <summary>给定用户 ID 中已启用的那些。</summary>
    Task<IReadOnlySet<Guid>> GetEnabledUserIdsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);

    /// <summary>给定部门及其全部下级部门。</summary>
    Task<IReadOnlySet<Guid>> ExpandWithDescendantsAsync(IReadOnlyCollection<Guid> departmentIds, CancellationToken cancellationToken);
}

/// <summary>部门的上级与负责人。</summary>
public sealed record DepartmentInfo(Guid Id, string Name, Guid? ParentId, Guid? LeaderUserId);

/// <summary>开通租户时由业务模块调用的角色初始化入口（BE-402 开通流程中，基础资料创建管理员之后）。</summary>
public interface IRoleProvisioning
{
    /// <summary>创建（缺失的）预置角色及其功能权限，幂等。</summary>
    Task EnsurePresetRolesAsync(CancellationToken cancellationToken);

    /// <summary>把用户加入预置角色，幂等。</summary>
    Task AddUserToPresetRoleAsync(string presetKey, Guid userId, CancellationToken cancellationToken);

    /// <summary>预置角色下的全部用户 ID（如到期提醒发给「租户管理员」角色的成员，BE-404）；角色尚未创建返回空。需要租户上下文。</summary>
    Task<IReadOnlyList<Guid>> GetPresetRoleUserIdsAsync(string presetKey, CancellationToken cancellationToken);
}
