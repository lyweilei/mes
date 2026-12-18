namespace Sample.Contracts.Vouchers;

/// <summary>样例单据状态流转请求：带回读到的 <c>version</c>，防止基于过期状态流转。</summary>
public sealed class TransitionVoucherRequest
{
    public long Version { get; init; }
}
