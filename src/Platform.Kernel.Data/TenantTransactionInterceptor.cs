using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using NpgsqlTypes;

namespace Platform.Kernel.Data;

/// <summary>
/// 事务开始（或接入外部事务）时设置事务级 RLS 变量（方案 §3.3、docs/standards/06 §7）：
/// <c>SELECT set_config('app.tenant_id', @tenantId, true)</c>。第三个参数 <c>true</c> 表示随事务结束失效，
/// 连接归还连接池后不会把租户带给下一个请求。禁止会话级 <c>SET</c>。
/// </summary>
/// <remarks>
/// 租户未确定时不设置变量：策略结果为空集（失败即关闭）。Dapper 手写查询与 EF 共用连接，
/// 只要在同一事务里执行（<c>Database.BeginTransactionAsync</c> 后用 <c>GetDbConnection()</c> / <c>GetDbTransaction()</c>），RLS 同样生效。
/// </remarks>
internal sealed class TenantTransactionInterceptor : DbTransactionInterceptor
{
    /// <summary>RLS 策略读取的会话变量名。</summary>
    public const string TenantSettingName = "app.tenant_id";

    private const string SetTenantSql = "SELECT set_config('" + TenantSettingName + "', @tenant_id, true)";

    public override DbTransaction TransactionStarted(DbConnection connection, TransactionEndEventData eventData, DbTransaction result)
    {
        using var command = CreateCommand(connection, eventData, result);
        command?.ExecuteNonQuery();
        return result;
    }

    public override async ValueTask<DbTransaction> TransactionStartedAsync(
        DbConnection connection, TransactionEndEventData eventData, DbTransaction result, CancellationToken cancellationToken = default)
    {
        await using var command = CreateCommand(connection, eventData, result);
        if (command is not null)
        {
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    public override DbTransaction TransactionUsed(DbConnection connection, TransactionEventData eventData, DbTransaction result)
    {
        using var command = CreateCommand(connection, eventData, result);
        command?.ExecuteNonQuery();
        return result;
    }

    public override async ValueTask<DbTransaction> TransactionUsedAsync(
        DbConnection connection, TransactionEventData eventData, DbTransaction result, CancellationToken cancellationToken = default)
    {
        await using var command = CreateCommand(connection, eventData, result);
        if (command is not null)
        {
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    private static DbCommand? CreateCommand(DbConnection connection, TransactionEventData eventData, DbTransaction transaction)
    {
        if (eventData.Context is not TenantDbContext { TenantContext.TenantId: { } tenantId })
        {
            return null;
        }

        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = SetTenantSql;
        command.Parameters.Add(new NpgsqlParameter("tenant_id", NpgsqlDbType.Text) { Value = tenantId.ToString("D") });
        return command;
    }
}
