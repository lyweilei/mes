using System.Text.Json;
using BuildingBlocks.Errors;
using Platform.Kernel.Auditing;

namespace Platform.Kernel.Workflow;

/// <summary>流转钩子 / 前置条件收到的上下文。</summary>
/// <param name="ObjectCode">业务对象代码。</param>
/// <param name="RecordId">单据 ID。</param>
/// <param name="Action">本次动作。</param>
/// <param name="From">流转前状态。</param>
/// <param name="To">流转后状态。</param>
/// <param name="Subject">调用方传入的单据对象（聚合或 DTO），供前置条件检查；可为空。</param>
/// <param name="Services">当前请求的服务容器，用于取内核或模块服务。</param>
public sealed record TransitionContext(string ObjectCode, Guid RecordId, string Action, string From, string To, object? Subject, IServiceProvider Services);

/// <summary>前置条件 / 钩子委托：失败的结果会中止流转并原样返回给调用方。</summary>
public delegate Task<Result> TransitionStep(TransitionContext context, CancellationToken cancellationToken);

/// <summary>一条流转：动作在 <see cref="From"/> 中任一状态下可执行，成功后进入 <see cref="To"/>。</summary>
/// <param name="Action">动作代码（小写蛇形），在同一来源状态下唯一。显示名资源键 <c>action.{对象代码}.{动作}</c>。</param>
/// <param name="From">可执行的来源状态。</param>
/// <param name="To">目标状态。</param>
/// <param name="PermissionCode">执行所需的功能权限项（F-K05：每个动作对应一个功能权限）；必须是本模块声明过的。</param>
public sealed record TransitionDefinition(string Action, IReadOnlyList<string> From, string To, string PermissionCode)
{
    /// <summary>前置条件，在权限通过之后、流转之前检查（如「生效」需所有 BOM 行物料已启用）。失败应返回 <see cref="WorkflowErrors.PreconditionFailedBecause(string)"/> 或模块自己的错误码。</summary>
    public TransitionStep? Guard { get; init; }

    /// <summary>流转前钩子，前置条件通过之后执行；与调用方同一事务，失败则整体回滚。</summary>
    public TransitionStep? Before { get; init; }

    /// <summary>流转后钩子，状态已确定之后执行；与调用方同一事务，失败则整体回滚。</summary>
    public TransitionStep? After { get; init; }
}

/// <summary>
/// 单据状态机声明（PRD F-K05）。状态与流转随模块交付、固化在代码里，租户不能增删改；租户只能调整「哪些角色有哪个动作的权限」（F-K07）。
/// 状态显示名资源键 <c>state.{对象代码}.{状态}</c>，动作显示名资源键 <c>action.{对象代码}.{动作}</c>。
/// </summary>
/// <param name="ObjectCode">业务对象代码，以模块代码开头，如 <c>basedata.bom</c>。</param>
/// <param name="InitialState">新建单据的初始状态。</param>
/// <param name="States">全部状态（小写蛇形）。</param>
/// <param name="Transitions">全部流转。</param>
public sealed record StateMachineDefinition(string ObjectCode, string InitialState, IReadOnlyList<string> States, IReadOnlyList<TransitionDefinition> Transitions)
{
    public string StateKey(string state) => $"state.{ObjectCode}.{state}";

    public string ActionKey(string action) => $"action.{ObjectCode}.{action}";
}

/// <summary>当前用户在某状态下可执行的动作。</summary>
public sealed record AvailableAction(string Action, string To, string PermissionCode);

/// <summary>一次成功的流转。</summary>
public sealed record TransitionOutcome(string ObjectCode, Guid RecordId, string Action, string From, string To)
{
    /// <summary>状态变更必须记入操作日志（F-K05）：调用方在业务事务内用 <c>TenantDbContext.WriteAuditAsync</c> 写入本条。</summary>
    public AuditEntry ToAuditEntry(string? recordLabel = null) => new()
    {
        Category = AuditCategories.Data,
        Action = AuditActions.Update,
        ObjectCode = ObjectCode,
        RecordId = RecordId,
        RecordLabel = recordLabel,
        Detail = $"transition:{Action}",
        Changes =
        [
            new FieldChange
            {
                Field = "status",
                Old = JsonSerializer.SerializeToElement(From),
                New = JsonSerializer.SerializeToElement(To),
            },
        ],
    };
}

/// <summary>
/// 单据状态机服务。状态保存在业务实体上（由业务模块持久化），本服务只负责：判断流转是否合法、校验权限、执行前置条件与钩子。
/// 调用方应在同一事务里：先 <see cref="FireAsync"/>，成功后写入新状态与 <see cref="TransitionOutcome.ToAuditEntry"/>。
/// </summary>
public interface IStateMachineService
{
    /// <summary>对象是否声明了状态机。</summary>
    bool Exists(string objectCode);

    /// <summary>某状态下当前用户有权限执行的动作（列表与详情页按钮据此显示；前置条件需要单据数据，不在此判断）。</summary>
    Task<Result<IReadOnlyList<AvailableAction>>> GetAvailableActionsAsync(string objectCode, string currentState, CancellationToken cancellationToken);

    /// <summary>
    /// 执行动作：状态不允许 → <see cref="WorkflowErrors.ActionNotAllowed"/>；无权限 → <c>perm.function.denied</c>；
    /// 然后依次执行前置条件、流转前钩子、流转后钩子。
    /// </summary>
    Task<Result<TransitionOutcome>> FireAsync(string objectCode, Guid recordId, string currentState, string action, object? subject, CancellationToken cancellationToken);

    /// <summary>
    /// 系统触发的流转（审批回调等）：与 <see cref="FireAsync"/> 相同，但<b>不检查当前用户的功能权限</b>。
    /// 触发它的是审批结果，审批人是否有资格已由审批节点决定（ADR 0053 #7），他不一定持有单据上的动作权限。
    /// 只用于审批回调这类内核已完成授权的场景；用户直接发起的动作必须用 <see cref="FireAsync"/>。
    /// </summary>
    Task<Result<TransitionOutcome>> FireAsSystemAsync(string objectCode, Guid recordId, string currentState, string action, object? subject, CancellationToken cancellationToken);
}

/// <summary>状态机错误码（docs/standards/04 §5 kernel）。</summary>
public static class WorkflowErrors
{
    /// <summary>当前状态不能执行该动作。参数：<c>status</c>、<c>action</c>（状态与动作代码，前端按 <c>state.*</c> / <c>action.*</c> 资源键转显示名）。</summary>
    public static readonly ErrorCode ActionNotAllowed = new("kernel.workflow.action_not_allowed", ErrorKind.BusinessRule);

    /// <summary>不满足执行条件。参数：<c>reason</c>。</summary>
    public static readonly ErrorCode PreconditionFailed = new("kernel.workflow.precondition_failed", ErrorKind.BusinessRule);

    /// <summary>对象没有声明状态机。</summary>
    public static readonly ErrorCode ObjectUnknown = new("kernel.workflow.object_unknown", ErrorKind.NotFound);

    /// <summary>构造前置条件失败的错误。</summary>
    public static AppError PreconditionFailedBecause(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return new AppError(PreconditionFailed, new Dictionary<string, object?>(StringComparer.Ordinal) { ["reason"] = reason });
    }
}
