using BuildingBlocks.Errors;

namespace BaseData.Domain.Boms;

/// <summary>BOM 的错误码（docs/standards/04 §5 basedata）。</summary>
public static class BomErrors
{
    /// <summary>BOM 存在循环引用（A 用 B，B 又直接或间接用 A）。参数：<c>path</c>（物料编码链，如 <c>A → B → A</c>）。作为字段错误时挂在出现循环的行的子项上。</summary>
    public static readonly ErrorCode CircularReference = new("basedata.bom.circular_reference", ErrorKind.BusinessRule);

    /// <summary>父项物料必须是自制件或委外件（F-B06 规则 1）。</summary>
    public static readonly ErrorCode InvalidParent = new("basedata.bom.invalid_parent", ErrorKind.BusinessRule);

    /// <summary>非草稿的 BOM 不能直接修改，需新建版本（F-B06 规则 3）。</summary>
    public static readonly ErrorCode VersionLocked = new("basedata.bom.version_locked", ErrorKind.BusinessRule);

    /// <summary>同一父项物料的版本号重复。参数：<c>versionNo</c>。</summary>
    public static readonly ErrorCode VersionDuplicated = new("basedata.bom.version_duplicated", ErrorKind.BusinessRule);

    /// <summary>只有草稿的 BOM 可以删除；其余状态只能失效（留痕）。</summary>
    public static readonly ErrorCode NotDeletable = new("basedata.bom.not_deletable", ErrorKind.BusinessRule);

    /// <summary>只有已生效或已失效的 BOM 可以新建版本。</summary>
    public static readonly ErrorCode CannotCreateVersion = new("basedata.bom.cannot_create_version", ErrorKind.BusinessRule);

    /// <summary>用量按子项单位精度舍入后为 0（用量小于单位能表示的最小值）。参数：<c>scale</c>。</summary>
    public static readonly ErrorCode QuantityTooSmall = new("basedata.bom.quantity_too_small", ErrorKind.BusinessRule);

    /// <summary>多级展开的累计用量超出可计算范围（各级用量与数量基数相乘过大）。</summary>
    public static readonly ErrorCode QuantityOverflow = new("basedata.bom.quantity_overflow", ErrorKind.BusinessRule);
}
