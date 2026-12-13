using BuildingBlocks.Errors;

namespace Platform.Kernel.Approval;

/// <summary>审批节点类型（PRD F-K13）。</summary>
public enum ApprovalNodeKind
{
    /// <summary>指定用户（可多人）。</summary>
    User,

    /// <summary>角色：角色下全部成员。</summary>
    Role,

    /// <summary>上级：发起人所属部门的负责人；发起人本人是负责人时取上级部门的负责人，可向上找 N 级。</summary>
    Superior,

    /// <summary>部门负责人：指定部门的负责人，不指定则为发起人所属部门的负责人。</summary>
    DepartmentLeader,
}

/// <summary>多人节点的签署方式。</summary>
public enum ApprovalSignMode
{
    /// <summary>会签：全部审批人同意才通过。</summary>
    All,

    /// <summary>或签：任一人同意即通过。</summary>
    Any,
}

/// <summary>一个审批节点的配置。只有与 <see cref="Kind"/> 对应的属性有意义。</summary>
public sealed record ApprovalNode
{
    public required ApprovalNodeKind Kind { get; init; }

    public ApprovalSignMode SignMode { get; init; } = ApprovalSignMode.All;

    /// <summary>指定用户（<see cref="ApprovalNodeKind.User"/>）。</summary>
    public IReadOnlyList<Guid> UserIds { get; init; } = [];

    /// <summary>角色（<see cref="ApprovalNodeKind.Role"/>）。</summary>
    public Guid? RoleId { get; init; }

    /// <summary>向上找几级，1–10（<see cref="ApprovalNodeKind.Superior"/>），默认 1。</summary>
    public int? Level { get; init; }

    /// <summary>指定部门（<see cref="ApprovalNodeKind.DepartmentLeader"/>）；为空表示发起人所属部门。</summary>
    public Guid? DepartmentId { get; init; }
}

/// <summary>模块声明的「可配置审批流的业务对象」。显示名资源键 <c>approval.{对象代码}</c>。</summary>
/// <param name="ObjectCode">业务对象代码，以模块代码开头，如 <c>basedata.bom</c>。</param>
public sealed record ApprovalObjectDefinition(string ObjectCode)
{
    public string NameKey => $"approval.{ObjectCode}";
}

/// <summary>审批结果回调的上下文。</summary>
public sealed record ApprovalCallbackContext(string ObjectCode, Guid RecordId, Guid InitiatorUserId, Guid InstanceId);

/// <summary>
/// 业务模块对审批结果的响应：通过后触发单据的状态动作（如 BOM「审核中 → 已生效」），驳回 / 撤回后回到草稿。
/// 每个审批对象注册一个实现（Scoped）；回调在审批状态保存的同一个数据库事务内执行：回调里用自己的 <c>TenantDbContext.ExecuteInTransactionAsync</c> 写业务单据，会自动加入审批的事务（同一请求内共享连接与事务）；回调返回失败或抛出异常、或审批状态保存失败（如并发冲突），整个事务回滚，单据与审批一起不生效，可重试。回调内不得另开连接或在事务外写库。
/// </summary>
public interface IApprovalCallback
{
    string ObjectCode { get; }

    Task<Result> OnApprovedAsync(ApprovalCallbackContext context, CancellationToken cancellationToken);

    Task<Result> OnRejectedAsync(ApprovalCallbackContext context, CancellationToken cancellationToken);

    Task<Result> OnWithdrawnAsync(ApprovalCallbackContext context, CancellationToken cancellationToken);
}

/// <summary>提交审批的结果。</summary>
/// <param name="InstanceId">审批实例。</param>
/// <param name="Status">实例状态：<c>pending</c>（审批中）、<c>suspended</c>（找不到审批人，异常挂起）。</param>
public sealed record ApprovalSubmitOutcome(Guid InstanceId, string Status);

/// <summary>业务模块使用的审批入口。</summary>
public interface IApprovalService
{
    /// <summary>对象是否声明了审批、且当前租户已开启（F-K13「按租户开关」）。关闭时由有权限的人直接执行状态动作。</summary>
    Task<bool> IsEnabledAsync(string objectCode, CancellationToken cancellationToken);

    /// <summary>
    /// 提交审批：发起人为当前用户。发起人属于多个部门且流程用到部门时，必须用 <paramref name="departmentId"/> 选定发起部门。
    /// 找不到审批人时返回成功但状态为 <c>suspended</c>（异常挂起，单据保持「审核中」）。
    /// </summary>
    Task<Result<ApprovalSubmitOutcome>> SubmitAsync(string objectCode, Guid recordId, string? recordLabel, Guid? departmentId, CancellationToken cancellationToken);
}

/// <summary>
/// 审批相关的站内消息（F-K13）：流程异常挂起时通知租户管理员，新待办产生时通知审批人。
/// 通知在审批状态保存之后发出，失败不影响审批本身。
/// </summary>
public interface IApprovalNotifier
{
    /// <param name="objectCode">业务对象代码。</param>
    /// <param name="recordId">单据 ID。</param>
    /// <param name="recordLabel">单据标识（如编码）。</param>
    /// <param name="instanceId">审批实例。</param>
    /// <param name="reasonKey">挂起原因键，资源键 <c>ui.kernel.approval.reason.{key}</c>。</param>
    /// <param name="reasonArgs">原因文案参数。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task NotifySuspendedAsync(
        string objectCode, Guid recordId, string? recordLabel, Guid instanceId, string reasonKey, IReadOnlyDictionary<string, string> reasonArgs, CancellationToken cancellationToken);

    /// <summary>新待办产生后通知审批人（审批待办进入消息中心，F-K13）。</summary>
    /// <param name="objectCode">业务对象代码。</param>
    /// <param name="recordId">单据 ID。</param>
    /// <param name="recordLabel">单据标识。</param>
    /// <param name="assignees">本次新产生待办的审批人。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task NotifyTodoAsync(string objectCode, Guid recordId, string? recordLabel, IReadOnlyCollection<Guid> assignees, CancellationToken cancellationToken);
}

/// <summary>审批错误码（docs/standards/04 §5 kernel）。</summary>
public static class ApprovalErrors
{
    /// <summary>该对象没有声明审批。</summary>
    public static readonly ErrorCode ObjectUnknown = new("kernel.approval.object_unknown", ErrorKind.NotFound);

    /// <summary>该对象的审批流未开启或未配置。</summary>
    public static readonly ErrorCode NotEnabled = new("kernel.approval.not_enabled", ErrorKind.BusinessRule);

    /// <summary>该单据已有进行中的审批。</summary>
    public static readonly ErrorCode AlreadySubmitted = new("kernel.approval.already_submitted", ErrorKind.Conflict);

    /// <summary>发起人属于多个部门，需选择发起部门。</summary>
    public static readonly ErrorCode DepartmentRequired = new("kernel.approval.department_required", ErrorKind.BusinessRule);

    /// <summary>所选部门不是发起人所属部门。</summary>
    public static readonly ErrorCode DepartmentInvalid = new("kernel.approval.department_invalid", ErrorKind.BusinessRule);

    /// <summary>当前不是该用户的审批节点（任务不属于他、或已处理）。</summary>
    public static readonly ErrorCode NotCurrentApprover = new("kernel.approval.not_current_approver", ErrorKind.Forbidden);

    /// <summary>流程已被处理，不能撤回（只有发起人在首节点处理前可撤回）。</summary>
    public static readonly ErrorCode CannotWithdraw = new("kernel.approval.cannot_withdraw", ErrorKind.BusinessRule);

    /// <summary>转交对象不可用（已停用、不存在，或已是本节点审批人）。</summary>
    public static readonly ErrorCode TransferTargetInvalid = new("kernel.approval.transfer_target_invalid", ErrorKind.BusinessRule);

    /// <summary>审批流配置不合法（节点为空、缺少用户 / 角色等）。</summary>
    public static readonly ErrorCode FlowInvalid = new("kernel.approval.flow_invalid", ErrorKind.BusinessRule);

    /// <summary>审批流程不在可处理的状态。</summary>
    public static readonly ErrorCode InstanceNotActive = new("kernel.approval.instance_not_active", ErrorKind.BusinessRule);
}
