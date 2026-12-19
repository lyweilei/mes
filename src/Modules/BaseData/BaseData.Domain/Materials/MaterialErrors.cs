using BuildingBlocks.Errors;

namespace BaseData.Domain.Materials;

/// <summary>物料的错误码（docs/standards/04 §5 basedata）。</summary>
public static class MaterialErrors
{
    /// <summary>物料已被 BOM、工艺路线或业务单据引用，不允许修改计量单位（F-B03）。</summary>
    public static readonly ErrorCode UnitLocked = new("basedata.material.unit_locked", ErrorKind.BusinessRule);

    /// <summary>只有自制件可设置默认工艺路线（F-B03）。</summary>
    public static readonly ErrorCode DefaultRoutingNotAllowed = new("basedata.material.default_routing_not_allowed", ErrorKind.BusinessRule);
}
