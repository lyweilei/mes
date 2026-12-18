using BaseData.Contracts.Departments;
using Platform.Kernel.Lists;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions;

namespace BaseData.Application.Departments;

/// <summary>
/// 部门的数据范围（F-K07）：数据范围内的部门；范围含「本人」时再加上自己所属的部门。内核动态列表（查询、导出）与
/// <c>RecordService</c> 的读取 / 修改 / 删除都按它过滤，范围之外按「不存在」处理。
/// </summary>
public sealed class DepartmentRowScope(IDataScopeProvider scopes, IOrganizationDirectory organization, ITenantContext tenantContext) : IListRowScope
{
    public string ObjectCode => DepartmentObject.Code;

    public async Task<IReadOnlySet<Guid>?> GetVisibleIdsAsync(CancellationToken cancellationToken)
    {
        var scope = await scopes.GetAsync(BaseDataDataScopes.Department, cancellationToken).ConfigureAwait(false);
        if (scope.All)
        {
            return null;
        }

        var visible = new HashSet<Guid>(scope.DepartmentIds);
        if (scope.Self && tenantContext.UserId is { } me)
        {
            visible.UnionWith(await organization.GetUserDepartmentIdsAsync(me, cancellationToken).ConfigureAwait(false));
        }

        return visible;
    }
}
