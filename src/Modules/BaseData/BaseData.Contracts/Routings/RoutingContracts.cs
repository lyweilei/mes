namespace BaseData.Contracts.Routings;

/// <summary>工艺路线表头业务对象（PRD F-B05）。适用物料与工序行是独立的业务对象，字段、权限与自定义字段按它们配置。</summary>
public static class RoutingObject
{
    public const string Code = "basedata.routing";

    public const string TableName = "basedata.routing";
}

/// <summary>工艺路线适用物料行业务对象：表单里的子表 <c>materials</c> 的行对象（契约 §4.4）。</summary>
public static class RoutingMaterialObject
{
    public const string Code = "basedata.routing_material";

    public const string TableName = "basedata.routing_material";
}

/// <summary>工艺路线工序行业务对象：表单里的子表 <c>steps</c> 的行对象（契约 §4.4）。</summary>
public static class RoutingStepObject
{
    public const string Code = "basedata.routing_step";

    public const string TableName = "basedata.routing_step";
}

/// <summary>提交审核。</summary>
public sealed record SubmitRoutingRequest
{
    /// <summary>发起部门：发起人属于多个部门且审批流用到部门时必填（F-K13）。</summary>
    public Guid? DepartmentId { get; init; }
}

/// <summary>提交审核的结果。</summary>
public sealed record SubmitRoutingResponse
{
    /// <summary>提交后的状态：开启审批为 <c>in_review</c>；租户关闭审批时直接生效为 <c>active</c>。</summary>
    public required string Status { get; init; }

    /// <summary>审批实例；没有走审批（开关关闭）时为空。</summary>
    public Guid? ApprovalInstanceId { get; init; }

    /// <summary>审批状态：<c>pending</c> 审批中、<c>suspended</c> 找不到审批人而异常挂起；没有走审批时为空。</summary>
    public string? ApprovalStatus { get; init; }
}

/// <summary>新建版本：复制来源路线的表头、适用物料与全部工序行，得到一个草稿。</summary>
public sealed record CreateRoutingVersionRequest
{
    /// <summary>新版本号；省略时按「V + 序号」取同一版本链下第一个未被占用的版本号。</summary>
    public string? VersionNo { get; init; }
}
