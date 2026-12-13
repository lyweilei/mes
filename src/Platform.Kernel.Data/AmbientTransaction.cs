using System.Data.Common;

namespace Platform.Kernel.Data;

/// <summary>
/// 同一请求（DI 作用域）内的「主事务」：第一个开启事务的 <see cref="TenantDbContext"/> 把连接与事务登记在这里，
/// 其他模块的上下文在其执行期间加入同一事务（跨模块写入同成同败）。
/// </summary>
internal sealed class AmbientTransaction
{
    public Shared? Current { get; set; }

    internal sealed record Shared(DbConnection Connection, DbTransaction Transaction);
}
