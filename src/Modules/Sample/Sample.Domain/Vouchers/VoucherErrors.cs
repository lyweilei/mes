using BuildingBlocks.Errors;

namespace Sample.Domain.Vouchers;

/// <summary>样例单据错误码（docs/standards/04 §5 sample）。</summary>
public static class VoucherErrors
{
    /// <summary>只有草稿状态的样例单据可以修改或删除。</summary>
    public static readonly ErrorCode NotEditable = new("sample.voucher.not_editable", ErrorKind.BusinessRule);
}
