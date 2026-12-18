using BaseData.Contracts.Users;
using Platform.Kernel.Lists;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions;

namespace BaseData.Application.Users;

/// <summary>
/// 用户的数据范围（F-K07）：所属部门与范围内部门有交集的用户；范围含「本人」时再加上自己。内核动态列表（查询、导出）与
/// <c>RecordService</c> 的读取 / 修改按它过滤，范围之外按「不存在」处理。规则同 <c>DataScopeRules.CanSeeUser</c>。
/// </summary>
public sealed class UserRowScope(IDataScopeProvider scopes, IUserRepository repository, ITenantContext tenantContext) : IListRowScope
{
    public string ObjectCode => UserObject.Code;

    public async Task<IReadOnlySet<Guid>?> GetVisibleIdsAsync(CancellationToken cancellationToken)
    {
        var scope = await scopes.GetAsync(BaseDataDataScopes.User, cancellationToken).ConfigureAwait(false);
        if (scope.All)
        {
            return null;
        }

        var visible = new HashSet<Guid>();
        if (scope.DepartmentIds.Count > 0)
        {
            visible.UnionWith(await repository.ExecuteInTransactionAsync(
                token => repository.FindUserIdsInDepartmentsAsync(scope.DepartmentIds, token), cancellationToken).ConfigureAwait(false));
        }

        if (scope.Self && tenantContext.UserId is { } me)
        {
            visible.Add(me);
        }

        return visible;
    }
}
