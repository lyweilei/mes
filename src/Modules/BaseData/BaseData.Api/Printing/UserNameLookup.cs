using BaseData.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Platform.Kernel.MultiTenancy;

namespace BaseData.Api.Printing;

/// <summary>按用户 ID 取姓名（租户事务内读取，其他租户的用户读不到）。</summary>
public sealed class UserNameLookup(BaseDataDbContext db) : IUserNameLookup
{
    public Task<string?> FindNameAsync(Guid userId, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<string?>(
            token => db.Users.AsNoTracking().Where(user => user.Id == userId).Select(user => user.Name).FirstOrDefaultAsync(token),
            cancellationToken);
}
