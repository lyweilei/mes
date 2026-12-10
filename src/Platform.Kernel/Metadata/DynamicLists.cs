using BuildingBlocks.Errors;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.Metadata;

/// <summary>
/// 内核动态列表（BE-010，PRD F-K03）：按当前租户的字段清单产出列表 Schema，并按它查询业务对象的表。
/// 模块的 <c>POST /api/{模块}/{资源}/query</c> 只需把请求转给 <see cref="QueryAsync"/>，不自行拼列表 SQL。Scoped。
/// </summary>
public interface IDynamicListService
{
    /// <summary>
    /// 列表 Schema（契约 §5）。对象未登记返回 <c>common.resource.not_found</c>；租户未确定返回 <c>auth.session.expired</c>。
    /// </summary>
    Task<Result<ListSchema>> GetSchemaAsync(string objectCode, CancellationToken cancellationToken);

    /// <summary>
    /// 列表查询（契约 §7）：筛选字段、运算符、值的形式与排序字段都按列表 Schema 校验（白名单），不符返回 400 <c>common.request.invalid</c>。
    /// 查询在对象所属模块的租户上下文的事务内执行，RLS 生效。
    /// </summary>
    Task<Result<ListQueryResponse>> QueryAsync(string objectCode, ListQueryRequest request, CancellationToken cancellationToken);
}
