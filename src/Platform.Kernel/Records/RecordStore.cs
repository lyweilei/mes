using BuildingBlocks.Concurrency;

namespace Platform.Kernel.Records;

/// <summary>记录对象的持久化（实现在各模块 Infrastructure，EF Core）。读写都要包在事务里。</summary>
public interface IRecordStore<TEntity>
    where TEntity : class
{
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken);

    Task<TEntity?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken);

    void Add(TEntity item);

    void Remove(TEntity item);

    /// <summary>丢弃尚未保存的跟踪变更（新增被拒绝或保存失败后调用）：同一上下文还会处理后续记录（如批量导入逐行保存），不能把失败的那一条带进下一次保存。</summary>
    void DiscardPending();

    /// <summary>以客户端带回的版本作为并发检查的原值（docs/standards/01 §6）。</summary>
    void ExpectVersion(TEntity item, long version);

    /// <summary>保存。并发冲突抛 <see cref="ConcurrencyConflictException"/>，编码重复（唯一索引）抛 <see cref="RecordCodeDuplicatedException"/>。</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>并发新增了同一编码，被唯一索引拦下。各对象的仓储抛它的子类（或它本身）。</summary>
public class RecordCodeDuplicatedException(string message, Exception innerException) : Exception(message, innerException);
