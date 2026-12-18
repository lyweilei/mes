using BuildingBlocks.Concurrency;
using Sample.Domain.Vouchers;

namespace Sample.Application.Vouchers;

/// <summary>样例单据的持久化（实现在 Infrastructure，EF Core）。读写都要包在事务里（ExecuteInTransactionAsync）。</summary>
public interface IVoucherRepository
{
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken);

    /// <summary>同上，但仅当 commitWhen 对结果为真时提交，否则回滚（失败的状态流转不留痕）。</summary>
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, Func<T, bool> commitWhen, CancellationToken cancellationToken);

    Task<Voucher?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken);

    void Add(Voucher item);

    void Remove(Voucher item);

    /// <summary>以客户端带回的版本作为并发检查的原值（docs/standards/01 §6）。</summary>
    void ExpectVersion(Voucher item, long version);

    /// <summary>保存。并发冲突抛 <see cref="ConcurrencyConflictException"/>，编号重复（唯一索引）抛 <see cref="VoucherCodeDuplicatedException"/>。</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>并发新增了同一编号，被唯一索引 <c>ux_voucher_tenant_id_code</c> 拦下。</summary>
public sealed class VoucherCodeDuplicatedException(Exception innerException)
    : Exception("样例单据编号重复。", innerException);
