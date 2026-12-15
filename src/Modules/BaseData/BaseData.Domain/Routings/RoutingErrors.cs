using BuildingBlocks.Errors;

namespace BaseData.Domain.Routings;

/// <summary>工艺路线的错误码（docs/standards/04 §5 basedata）。</summary>
public static class RoutingErrors
{
    /// <summary>非草稿的工艺路线不能直接修改，需新建版本（F-B05 规则 1）。</summary>
    public static readonly ErrorCode VersionLocked = new("basedata.routing.version_locked", ErrorKind.BusinessRule);

    /// <summary>同一路线（同一版本链）下版本号重复。参数：<c>versionNo</c>。</summary>
    public static readonly ErrorCode VersionDuplicated = new("basedata.routing.version_duplicated", ErrorKind.BusinessRule);

    /// <summary>只有草稿的工艺路线可以删除；其余状态只能失效（留痕）。</summary>
    public static readonly ErrorCode NotDeletable = new("basedata.routing.not_deletable", ErrorKind.BusinessRule);

    /// <summary>只有已生效或已失效的工艺路线可以新建版本。</summary>
    public static readonly ErrorCode CannotCreateVersion = new("basedata.routing.cannot_create_version", ErrorKind.BusinessRule);

    /// <summary>适用物料已有另一条生效的工艺路线（F-B05 规则 2：同一物料同一时间只有一个默认生效路线）。参数：<c>material</c>（物料编码）、<c>routing</c>（已生效路线的编码）。作为字段错误时挂在对应的适用物料行上。</summary>
    public static readonly ErrorCode MaterialConflict = new("basedata.routing.material_conflict", ErrorKind.BusinessRule);
}
