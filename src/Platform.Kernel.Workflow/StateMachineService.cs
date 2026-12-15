using BuildingBlocks.Errors;
using Platform.Kernel.Errors;
using Platform.Kernel.Modularity;
using Platform.Kernel.Permissions;
using Stateless;

namespace Platform.Kernel.Workflow;

/// <summary>
/// 状态机服务（BE-201）。每次调用以调用方给出的当前状态构造 Stateless 状态机（状态由业务实体持久化，本服务无状态、可并发），
/// 由 Stateless 判定流转是否合法；之后按「权限 → 前置条件 → 流转前钩子 → 流转 → 流转后钩子」执行。
/// 并发修改由业务实体自己的乐观并发保证（两个人同时点同一动作，后提交者会因版本冲突失败）。
/// </summary>
internal sealed class StateMachineService(
    StateMachineCatalog catalog,
    IPermissionService permissions,
    IServiceProvider services) : IStateMachineService
{
    public bool Exists(string objectCode) => catalog.Find(objectCode) is not null;

    public async Task<Result<IReadOnlyList<AvailableAction>>> GetAvailableActionsAsync(string objectCode, string currentState, CancellationToken cancellationToken)
    {
        var definition = catalog.Find(objectCode);
        if (definition is null)
        {
            return WorkflowErrors.ObjectUnknown;
        }

        var effective = await permissions.GetAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<AvailableAction> actions =
        [
            .. definition.Transitions
                .Where(transition => transition.From.Contains(currentState, StringComparer.Ordinal) && effective.Has(transition.PermissionCode))
                .Select(transition => new AvailableAction(transition.Action, transition.To, transition.PermissionCode)),
        ];
        return Result.Ok(actions);
    }

    public Task<Result<TransitionOutcome>> FireAsync(
        string objectCode, Guid recordId, string currentState, string action, object? subject, CancellationToken cancellationToken) =>
        FireCoreAsync(objectCode, recordId, currentState, action, subject, checkPermission: true, cancellationToken);

    public Task<Result<TransitionOutcome>> FireAsSystemAsync(
        string objectCode, Guid recordId, string currentState, string action, object? subject, CancellationToken cancellationToken) =>
        FireCoreAsync(objectCode, recordId, currentState, action, subject, checkPermission: false, cancellationToken);

    private async Task<Result<TransitionOutcome>> FireCoreAsync(
        string objectCode, Guid recordId, string currentState, string action, object? subject, bool checkPermission, CancellationToken cancellationToken)
    {
        var definition = catalog.Find(objectCode);
        if (definition is null)
        {
            return WorkflowErrors.ObjectUnknown;
        }

        var transition = definition.Transitions.FirstOrDefault(item =>
            item.Action == action && item.From.Contains(currentState, StringComparer.Ordinal));
        var machine = Build(definition, currentState, out var state);
        if (transition is null || !machine.CanFire(action))
        {
            return new AppError(WorkflowErrors.ActionNotAllowed, new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["status"] = currentState,
                ["action"] = action,
            });
        }

        if (checkPermission)
        {
            var effective = await permissions.GetAsync(cancellationToken).ConfigureAwait(false);
            if (!effective.Has(transition.PermissionCode))
            {
                return PermErrors.FunctionDenied;
            }
        }

        var context = new TransitionContext(objectCode, recordId, action, currentState, transition.To, subject, services);
        foreach (var step in new[] { transition.Guard, transition.Before })
        {
            var result = await RunAsync(step, context, cancellationToken).ConfigureAwait(false);
            if (result.IsFailure)
            {
                return result.Error;
            }
        }

        await machine.FireAsync(action).ConfigureAwait(false);

        var after = await RunAsync(transition.After, context, cancellationToken).ConfigureAwait(false);
        if (after.IsFailure)
        {
            return after.Error;
        }

        return new TransitionOutcome(objectCode, recordId, action, currentState, state.Value);
    }

    private static Task<Result> RunAsync(TransitionStep? step, TransitionContext context, CancellationToken cancellationToken) =>
        step is null ? Task.FromResult(Result.Ok()) : step(context, cancellationToken);

    /// <summary>以 <paramref name="current"/> 为起点配置 Stateless；<paramref name="state"/> 在流转后保存新状态。</summary>
    private static StateMachine<string, string> Build(StateMachineDefinition definition, string current, out StateHolder state)
    {
        var holder = new StateHolder { Value = current };
        var machine = new StateMachine<string, string>(() => holder.Value, value => holder.Value = value);

        foreach (var group in definition.Transitions
                     .SelectMany(transition => transition.From.Select(from => (From: from, Transition: transition)))
                     .GroupBy(item => item.From, StringComparer.Ordinal))
        {
            var configuration = machine.Configure(group.Key);
            foreach (var (_, transition) in group)
            {
                configuration.Permit(transition.Action, transition.To);
            }
        }

        state = holder;
        return machine;
    }

    private sealed class StateHolder
    {
        public required string Value { get; set; }
    }
}

/// <summary>全部模块声明的状态机。</summary>
internal sealed class StateMachineCatalog(AppModuleCatalog modules)
{
    private readonly Dictionary<string, StateMachineDefinition> _items = modules.Modules
        .SelectMany(module => module.StateMachines)
        .ToDictionary(item => item.ObjectCode, StringComparer.Ordinal);

    public StateMachineDefinition? Find(string objectCode) => _items.GetValueOrDefault(objectCode);
}
