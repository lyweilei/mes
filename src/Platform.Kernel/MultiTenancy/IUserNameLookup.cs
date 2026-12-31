namespace Platform.Kernel.MultiTenancy;

/// <summary>按用户 ID 取显示名称（打印的系统变量「当前用户」等）。实现在持有用户数据的业务模块（基础资料【用户】），按当前租户读取；没有实现或找不到返回空。Scoped。</summary>
public interface IUserNameLookup
{
    /// <summary>当前租户内该用户的姓名；用户不存在返回空。</summary>
    Task<string?> FindNameAsync(Guid userId, CancellationToken cancellationToken);
}
