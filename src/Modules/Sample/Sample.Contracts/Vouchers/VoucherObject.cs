namespace Sample.Contracts.Vouchers;

/// <summary>样例单据业务对象（BE-408 空壳模块：一张表、一个单据）。</summary>
public static class VoucherObject
{
    /// <summary>业务对象代码，用于字段管理、表单 / 列表 Schema、编码规则、状态机等内核接口的 <c>objectCode</c>。</summary>
    public const string Code = "sample.voucher";

    /// <summary>带 schema 的表名。</summary>
    public const string TableName = "sample.voucher";
}
