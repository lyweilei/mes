using BuildingBlocks.Errors;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Platform.Kernel.Auditing;
using Platform.Kernel.Errors;
using Platform.Kernel.Modularity;
using Platform.Kernel.Permissions;

namespace Platform.Kernel.Workflow.UnitTests;

public sealed class StateMachineServiceTests
{
    private const string Object = "demo.bom";
    private const string Submit = "demo.bom.submit";
    private const string Approve = "demo.bom.approve";

    private static readonly Guid _recordId = Guid.CreateVersion7();

    [Fact]
    public async Task Fire_FromAllowedState_ReturnsNewStateAndRunsStepsInOrder()
    {
        var steps = new List<string>();
        var service = CreateService([Submit], steps);

        var result = await service.FireAsync(Object, _recordId, "draft", "submit", null, CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value.From.ShouldBe("draft");
        result.Value.To.ShouldBe("reviewing");
        steps.ShouldBe(["guard", "before", "after"]);
    }

    [Fact]
    public async Task Fire_InStateWithoutThatAction_IsNotAllowed()
    {
        var service = CreateService([Submit, Approve]);

        var result = await service.FireAsync(Object, _recordId, "draft", "approve", null, CancellationToken.None);

        result.Error.Code.ShouldBe(WorkflowErrors.ActionNotAllowed);
        result.Error.Args["status"].ShouldBe("draft");
        result.Error.Args["action"].ShouldBe("approve");
    }

    [Fact]
    public async Task Fire_WithoutPermission_IsDenied_AndSkipsHooks()
    {
        var steps = new List<string>();
        var service = CreateService([], steps);

        var result = await service.FireAsync(Object, _recordId, "draft", "submit", null, CancellationToken.None);

        result.Error.Code.ShouldBe(PermErrors.FunctionDenied);
        steps.ShouldBeEmpty();
    }

    [Fact]
    public async Task FireAsSystem_WithoutPermission_StillRunsStepsAndTransitions()
    {
        var steps = new List<string>();
        var service = CreateService([], steps);

        var result = await service.FireAsSystemAsync(Object, _recordId, "draft", "submit", null, CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value.To.ShouldBe("reviewing");
        steps.ShouldBe(["guard", "before", "after"]);
    }

    [Fact]
    public async Task FireAsSystem_FromStateWithoutThatAction_IsStillNotAllowed()
    {
        var service = CreateService([]);

        var result = await service.FireAsSystemAsync(Object, _recordId, "draft", "approve", null, CancellationToken.None);

        result.Error.Code.ShouldBe(WorkflowErrors.ActionNotAllowed);
    }

    [Fact]
    public async Task Fire_WhenGuardFails_ReturnsPreconditionError_AndSkipsLaterSteps()
    {
        var steps = new List<string>();
        var service = CreateService([Submit], steps, guard: WorkflowErrors.PreconditionFailedBecause("物料未启用"));

        var result = await service.FireAsync(Object, _recordId, "draft", "submit", null, CancellationToken.None);

        result.Error.Code.ShouldBe(WorkflowErrors.PreconditionFailed);
        result.Error.Args["reason"].ShouldBe("物料未启用");
        steps.ShouldBe(["guard"]);
    }

    [Fact]
    public async Task Fire_WhenAfterHookFails_ReturnsItsError()
    {
        var service = CreateService([Submit], afterFails: true);

        var result = await service.FireAsync(Object, _recordId, "draft", "submit", null, CancellationToken.None);

        result.Error.Code.ShouldBe(WorkflowErrors.PreconditionFailed);
    }

    [Fact]
    public async Task Fire_UnknownObject_IsNotFound()
    {
        var service = CreateService([Submit]);

        var result = await service.FireAsync("demo.other", _recordId, "draft", "submit", null, CancellationToken.None);

        result.Error.Code.ShouldBe(WorkflowErrors.ObjectUnknown);
    }

    [Fact]
    public async Task Fire_ActionWithSeveralSourceStates_WorksFromEach()
    {
        var service = CreateService([Approve]);

        (await service.FireAsync(Object, _recordId, "reviewing", "approve", null, CancellationToken.None)).Value.To.ShouldBe("effective");
        (await service.FireAsync(Object, _recordId, "effective", "approve", null, CancellationToken.None)).IsFailure.ShouldBeTrue();
    }

    [Fact]
    public async Task GetAvailableActions_OnlyIncludesActionsTheUserMayRun()
    {
        var service = CreateService([Submit]);

        var draft = await service.GetAvailableActionsAsync(Object, "draft", CancellationToken.None);
        var reviewing = await service.GetAvailableActionsAsync(Object, "reviewing", CancellationToken.None);

        draft.Value.Select(action => action.Action).ShouldBe(["submit"]);
        reviewing.Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task GetAvailableActions_AdminSeesAllForTheState()
    {
        var service = CreateService([], admin: true);

        var reviewing = await service.GetAvailableActionsAsync(Object, "reviewing", CancellationToken.None);

        reviewing.Value.Select(action => action.Action).ShouldBe(["approve"]);
    }

    [Fact]
    public async Task Outcome_ToAuditEntry_RecordsStatusChange()
    {
        var service = CreateService([Submit]);
        var outcome = (await service.FireAsync(Object, _recordId, "draft", "submit", null, CancellationToken.None)).Value;

        var entry = outcome.ToAuditEntry("BOM-001");

        entry.Category.ShouldBe(AuditCategories.Data);
        entry.ObjectCode.ShouldBe(Object);
        entry.RecordId.ShouldBe(_recordId);
        entry.RecordLabel.ShouldBe("BOM-001");
        entry.Detail.ShouldBe("transition:submit");
        var change = entry.Changes.ShouldHaveSingleItem();
        change.Field.ShouldBe("status");
        change.Old!.Value.GetString().ShouldBe("draft");
        change.New!.Value.GetString().ShouldBe("reviewing");
    }

    private static StateMachineService CreateService(
        string[] granted, List<string>? steps = null, AppError? guard = null, bool afterFails = false, bool admin = false)
    {
        steps ??= [];
        var machine = new StateMachineDefinition(
            Object,
            "draft",
            ["draft", "reviewing", "effective", "expired"],
            [
                new TransitionDefinition("submit", ["draft"], "reviewing", Submit)
                {
                    Guard = (_, _) => { steps.Add("guard"); return Task.FromResult(guard is null ? Result.Ok() : Result.Fail(guard)); },
                    Before = (_, _) => { steps.Add("before"); return Task.FromResult(Result.Ok()); },
                    After = (_, _) =>
                    {
                        steps.Add("after");
                        return Task.FromResult(afterFails ? Result.Fail(WorkflowErrors.PreconditionFailedBecause("x")) : Result.Ok());
                    },
                },
                new TransitionDefinition("approve", ["reviewing"], "effective", Approve),
            ]);

        var permissions = Substitute.For<IPermissionService>();
        permissions.GetAsync(Arg.Any<CancellationToken>())
            .Returns(new EffectivePermissions(admin, granted.ToHashSet(StringComparer.Ordinal)));

        return new StateMachineService(
            new StateMachineCatalog(AppModuleCatalog.FromModules([new DemoModule([machine])])),
            permissions,
            new ServiceCollection().BuildServiceProvider());
    }

    private sealed class DemoModule(List<StateMachineDefinition> machines) : IAppModule
    {
        public string Code => "demo";

        public IEnumerable<PermissionDefinition> Permissions => [new(Submit), new(Approve)];

        public IEnumerable<MenuDefinition> Menus => [];

        public IEnumerable<BusinessObjectDefinition> BusinessObjects => [];

        public IEnumerable<StateMachineDefinition> StateMachines => machines;

        public void RegisterServices(IServiceCollection services, IConfiguration configuration)
        {
        }

        public void RegisterEndpoints(IEndpointRouteBuilder endpoints)
        {
        }

        public Task OnTenantProvisionedAsync(TenantProvisionContext context, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
