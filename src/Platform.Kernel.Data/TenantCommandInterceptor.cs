using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Platform.Kernel.Data;

/// <summary>
/// 租户上下文发出的每条命令都必须在事务内（方案 §3.3「只读查询同样要包在事务里」）。事务外 RLS 变量未设置，
/// 查询会静默返回空集；这里改为直接抛出异常，让遗漏事务的代码在开发期就暴露，而不是表现为「数据不见了」。
/// </summary>
internal sealed class TenantCommandInterceptor : DbCommandInterceptor
{
    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        EnsureTransaction(command, eventData);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        EnsureTransaction(command, eventData);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        EnsureTransaction(command, eventData);
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        EnsureTransaction(command, eventData);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        EnsureTransaction(command, eventData);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        EnsureTransaction(command, eventData);
        return ValueTask.FromResult(result);
    }

    private static void EnsureTransaction(DbCommand command, CommandEventData eventData)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(eventData);

        if (eventData.Context is TenantDbContext context && command.Transaction is null)
        {
            throw new InvalidOperationException(
                $"{context.GetType().Name} 的数据库访问必须在事务内执行，否则 RLS 租户变量未设置（方案 §3.3）。"
                + $"请使用 {nameof(TenantDbContext.ExecuteInTransactionAsync)} 或 Database.BeginTransactionAsync。");
        }
    }
}
