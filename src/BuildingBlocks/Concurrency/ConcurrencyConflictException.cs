namespace BuildingBlocks.Concurrency;

/// <summary>
/// 乐观并发冲突：要修改或删除的记录已被他人修改或删除（版本不一致）。由数据层在保存时抛出，使事务回滚；
/// 用例在事务之外把它转换为 409 <c>common.concurrency.conflict</c>（或按语义转换为 404）。未被转换的由内核 Web 层兜底为 409。
/// </summary>
public sealed class ConcurrencyConflictException : Exception
{
    public ConcurrencyConflictException()
        : base("数据已被他人修改。")
    {
    }

    public ConcurrencyConflictException(string message)
        : base(message)
    {
    }

    public ConcurrencyConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
