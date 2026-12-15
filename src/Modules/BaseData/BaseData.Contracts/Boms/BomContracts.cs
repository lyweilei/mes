namespace BaseData.Contracts.Boms;

/// <summary>BOM 表头业务对象（PRD F-B06）。明细行是独立的业务对象 <see cref="BomLineObject"/>，字段、权限与自定义字段按它配置。</summary>
public static class BomObject
{
    public const string Code = "basedata.bom";

    public const string TableName = "basedata.bom";
}

/// <summary>BOM 明细行业务对象：表单里的明细子表 <c>lines</c> 的行对象（契约 §4.4）。</summary>
public static class BomLineObject
{
    public const string Code = "basedata.bom_line";

    public const string TableName = "basedata.bom_line";
}

/// <summary>提交审核。</summary>
public sealed record SubmitBomRequest
{
    /// <summary>发起部门：发起人属于多个部门且审批流用到部门时必填（F-K13）。</summary>
    public Guid? DepartmentId { get; init; }
}

/// <summary>提交审核的结果。</summary>
public sealed record SubmitBomResponse
{
    /// <summary>提交后的状态：开启审批为 <c>in_review</c>；租户关闭审批时直接生效为 <c>active</c>。</summary>
    public required string Status { get; init; }

    /// <summary>审批实例；没有走审批（开关关闭）时为空。</summary>
    public Guid? ApprovalInstanceId { get; init; }

    /// <summary>审批状态：<c>pending</c> 审批中、<c>suspended</c> 找不到审批人而异常挂起；没有走审批时为空。</summary>
    public string? ApprovalStatus { get; init; }
}

/// <summary>新建版本：复制来源 BOM 的表头与全部明细，得到一个草稿。</summary>
public sealed record CreateBomVersionRequest
{
    /// <summary>新版本号；省略时按「V + 序号」取同一父项下第一个未被占用的版本号。</summary>
    public string? VersionNo { get; init; }
}

/// <summary>多级展开的一个节点（树形与平铺共用同一份数据：按 <see cref="Key"/> / <see cref="ParentKey"/> 组树，按数组顺序即平铺顺序）。</summary>
public sealed record BomExpandNode
{
    /// <summary>节点在本次展开中的唯一键（沿途行号，如 <c>1.2.3</c>）。</summary>
    public required string Key { get; init; }

    /// <summary>上级节点的键；第一层为 <see langword="null"/>。</summary>
    public string? ParentKey { get; init; }

    /// <summary>层级，第一层为 1。</summary>
    public required int Level { get; init; }

    /// <summary>该节点作为子项所在的 BOM（它的父项的 BOM）。</summary>
    public required Guid BomId { get; init; }

    public required int LineNo { get; init; }

    public required Guid MaterialId { get; init; }

    public required string MaterialCode { get; init; }

    public required string MaterialName { get; init; }

    public string? Spec { get; init; }

    public required string MaterialType { get; init; }

    /// <summary>计量单位名称。</summary>
    public required string UomName { get; init; }

    /// <summary>用量（接口里的数量是字符串）：每个上级物料所需的数量。当前用户对明细行「用量」没有查看权限时为空（字段权限，F-K07）。</summary>
    public string? Qty { get; init; }

    /// <summary>损耗率（%）；没有查看权限时为空。</summary>
    public string? LossRate { get; init; }

    /// <summary>是否关键件；没有查看权限时为空。</summary>
    public bool? IsKeyPart { get; init; }

    /// <summary>累计用量：折算到被展开的根（含各级损耗），按本物料的单位精度舍入，仅作展示。由用量与损耗率推出，任一不可见时为空。</summary>
    public string? CumulativeQty { get; init; }

    /// <summary>该物料有生效的 BOM（能继续向下展开）。</summary>
    public required bool HasChildren { get; init; }

    /// <summary>本节点没有继续展开：层级已到上限而它还有下级。</summary>
    public bool Truncated { get; init; }
}

/// <summary>多级展开结果。</summary>
public sealed record BomExpandResponse
{
    public required Guid BomId { get; init; }

    public required Guid ParentMaterialId { get; init; }

    public required string ParentMaterialCode { get; init; }

    public required string ParentMaterialName { get; init; }

    /// <summary>展开的数量基数（根的数量），累计用量按它折算。</summary>
    public required string Quantity { get; init; }

    /// <summary>本次展开的层级上限。</summary>
    public required int Levels { get; init; }

    public required IReadOnlyList<BomExpandNode> Nodes { get; init; }
}

/// <summary>反查结果的一项：某物料作为子项被某 BOM 使用。</summary>
public sealed record BomWhereUsedItem
{
    /// <summary>层级：1 为直接使用，2 为使用了上一层父项的 BOM，依此类推。</summary>
    public required int Level { get; init; }

    public required Guid BomId { get; init; }

    public required string BomCode { get; init; }

    public required string VersionNo { get; init; }

    public required string Status { get; init; }

    public required Guid ParentMaterialId { get; init; }

    public required string ParentMaterialCode { get; init; }

    public required string ParentMaterialName { get; init; }

    public required int LineNo { get; init; }

    /// <summary>被使用的物料在该行的用量；没有查看权限时为空（字段权限，F-K07）。</summary>
    public string? Qty { get; init; }

    /// <summary>损耗率（%）；没有查看权限时为空。</summary>
    public string? LossRate { get; init; }

    /// <summary>是否关键件；没有查看权限时为空。</summary>
    public bool? IsKeyPart { get; init; }
}

/// <summary>反查结果。</summary>
public sealed record BomWhereUsedResponse
{
    public required Guid MaterialId { get; init; }

    public required IReadOnlyList<BomWhereUsedItem> Items { get; init; }

    public required long Total { get; init; }

    public required int Page { get; init; }

    public required int PageSize { get; init; }
}
