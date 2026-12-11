namespace BuildingBlocks.Auditing;

/// <summary>
/// 标记租户实体的变更要被内核统一记入操作日志（F-K10，ADR 0033）：保存时由数据层拦截器按属性比对前后值，
/// 与业务写入在同一事务里写入 <c>kernel.audit_log</c>。
/// </summary>
/// <param name="objectCode">业务对象代码（如 <c>basedata.material</c>），与表单 / 列表 Schema 的 <c>objectCode</c> 一致。</param>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class AuditedAttribute(string objectCode) : Attribute
{
    public string ObjectCode { get; } = objectCode;

    /// <summary>日志分类，取 <c>AuditCategories</c> 的值：业务数据 <c>data</c>（缺省）、配置 <c>config</c>、权限 <c>permission</c>。</summary>
    public string Category { get; init; } = "data";

    /// <summary>用作「记录标识」显示的属性名（如 <c>Code</c>），为空则只记录 ID。</summary>
    public string? LabelProperty { get; init; }
}

/// <summary>
/// 只追加的表（操作日志）：建表时由数据层追加触发器，拒绝 UPDATE / DELETE / TRUNCATE，并收回应用角色的修改权限（F-K10「不可修改、不可删除」）。
/// </summary>
public interface IAppendOnly;
