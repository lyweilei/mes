using Platform.Kernel.Records;
using Sample.Domain.Vouchers;

namespace Sample.Application.Vouchers;

/// <summary>样例单据的持久化（实现在 Infrastructure，EF Core）。读写都要包在事务里（<see cref="IRecordStore{TEntity}"/>）。</summary>
public interface IVoucherRepository : IRecordStore<Voucher>
{
    /// <summary>同 <see cref="IRecordStore{TEntity}.ExecuteInTransactionAsync{T}"/>，但仅当 commitWhen 对结果为真时提交，否则回滚（失败的状态流转不留痕）。</summary>
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, Func<T, bool> commitWhen, CancellationToken cancellationToken);
}

/// <summary>并发新增了同一编号，被唯一索引 <c>ux_voucher_tenant_id_code</c> 拦下。</summary>
public sealed class VoucherCodeDuplicatedException(Exception innerException)
    : RecordCodeDuplicatedException("样例单据编号重复。", innerException);
