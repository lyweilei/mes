using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Platform.Kernel.Messaging;
using Platform.Kernel.Modularity;
using Platform.Kernel.Workflow;

namespace Platform.Kernel.UnitTests.Modularity;

public class AppModuleCatalogTests
{
    [Fact]
    public void FromModules_WithValidModules_OrdersByCode()
    {
        var catalog = AppModuleCatalog.FromModules([new FakeModule("production"), new FakeModule("basedata")]);

        catalog.Modules.Select(module => module.Code).ShouldBe(["basedata", "production"]);
    }

    [Fact]
    public void FromModules_WithDuplicateCode_Throws()
    {
        var exception = Should.Throw<InvalidOperationException>(
            () => AppModuleCatalog.FromModules([new FakeModule("basedata"), new FakeModule("basedata")]));

        exception.Message.ShouldContain("'basedata' 重复");
    }

    [Theory]
    [InlineData("BaseData")]
    [InlineData("base-data")]
    [InlineData("base_data")]
    [InlineData("1data")]
    [InlineData("")]
    public void FromModules_WithInvalidCode_Throws(string code)
    {
        Should.Throw<InvalidOperationException>(() => AppModuleCatalog.FromModules([new FakeModule(code)]));
    }

    [Fact]
    public void FromModules_WithPermissionOutsideModulePrefix_Throws()
    {
        var module = new FakeModule("basedata") { Permissions = [new PermissionDefinition("production.order.create")] };

        var exception = Should.Throw<InvalidOperationException>(() => AppModuleCatalog.FromModules([module]));

        exception.Message.ShouldContain("production.order.create");
    }

    private static readonly SystemFieldDefinition _userRef = new("userId", Platform.Kernel.Schemas.FieldType.Reference)
    {
        Reference = new Platform.Kernel.Schemas.ReferenceOptions { ObjectCode = "basedata.user", LookupUrl = "/api/basedata/users/lookup" },
    };

    private static FakeModule PickerModule(bool customFields, params SystemFieldDefinition[] rowFields) => new("basedata")
    {
        BusinessObjects =
        [
            new BusinessObjectDefinition("basedata.process", "basedata.process")
            {
                Details = [new DetailDefinition("users", "basedata.process_user", "ui.process.users") { PickerColumn = "userId" }],
            },
            new BusinessObjectDefinition("basedata.process_user", "basedata.process_user")
            {
                SystemFields = rowFields,
                CustomFieldsEnabled = customFields,
            },
        ],
    };

    [Fact]
    public void FromModules_WithValidPickerDetail_Passes() =>
        Should.NotThrow(() => AppModuleCatalog.FromModules([PickerModule(false, _userRef)]));

    [Fact]
    public void FromModules_WithPickerRowObjectOpeningCustomFields_Throws() =>
        Should.Throw<InvalidOperationException>(
            () => AppModuleCatalog.FromModules([PickerModule(true, _userRef)]))
            .Message.ShouldContain("CustomFieldsEnabled");

    [Fact]
    public void FromModules_WithPickerColumnNotReference_Throws() =>
        Should.Throw<InvalidOperationException>(
            () => AppModuleCatalog.FromModules([PickerModule(false, new SystemFieldDefinition("userId", Platform.Kernel.Schemas.FieldType.Text))]))
            .Message.ShouldContain("选择列");

    [Fact]
    public void FromModules_WithPickerRowObjectHavingExtraSystemField_Throws() =>
        Should.Throw<InvalidOperationException>(
            () => AppModuleCatalog.FromModules([PickerModule(
                false,
                _userRef,
                new SystemFieldDefinition("note", Platform.Kernel.Schemas.FieldType.Text))]))
            .Message.ShouldContain("只能有选择列");

    [Fact]
    public void FromModules_WithDuplicatePermission_Throws()
    {
        var module = new FakeModule("basedata")
        {
            Permissions = [new PermissionDefinition("basedata.material.create"), new PermissionDefinition("basedata.material.create")],
        };

        Should.Throw<InvalidOperationException>(() => AppModuleCatalog.FromModules([module]));
    }

    [Fact]
    public void FromModules_WithMenuReferencingUndeclaredPermission_Throws()
    {
        var module = new FakeModule("basedata")
        {
            Menus = [new MenuDefinition("basedata.material", null, "/basedata/materials", "basedata.material.view", 1)],
        };

        var exception = Should.Throw<InvalidOperationException>(() => AppModuleCatalog.FromModules([module]));

        exception.Message.ShouldContain("basedata.material.view");
    }

    [Fact]
    public void FromModules_WithMenuReferencingMissingParent_Throws()
    {
        var module = new FakeModule("basedata")
        {
            Menus = [new MenuDefinition("basedata.material", "basedata.root", "/basedata/materials", null, 1)],
        };

        Should.Throw<InvalidOperationException>(() => AppModuleCatalog.FromModules([module]));
    }

    [Fact]
    public void FromModules_WithConsistentDeclarations_Succeeds()
    {
        var module = new FakeModule("basedata")
        {
            Permissions = [new PermissionDefinition("basedata.material.view")],
            Menus =
            [
                new MenuDefinition("basedata.root", null, null, null, 1),
                new MenuDefinition("basedata.material", "basedata.root", "/basedata/materials", "basedata.material.view", 1),
            ],
            BusinessObjects = [new BusinessObjectDefinition("basedata.material", "basedata.material")],
        };

        var catalog = AppModuleCatalog.FromModules([module]);

        catalog.Modules.ShouldHaveSingleItem();
    }

    [Fact]
    public void FromModules_WithValidStateMachine_Succeeds()
    {
        var module = new FakeModule("basedata")
        {
            Permissions = [new PermissionDefinition("basedata.bom.submit")],
            StateMachines = [Machine("basedata.bom", "basedata.bom.submit")],
        };

        AppModuleCatalog.FromModules([module]).Modules.ShouldHaveSingleItem();
    }

    [Fact]
    public void FromModules_WithStateMachineUsingUndeclaredPermission_Throws()
    {
        var module = new FakeModule("basedata") { StateMachines = [Machine("basedata.bom", "basedata.bom.submit")] };

        Should.Throw<InvalidOperationException>(() => AppModuleCatalog.FromModules([module])).Message.ShouldContain("未声明的权限项");
    }

    [Fact]
    public void FromModules_WithStateMachineOfOtherModulePrefix_Throws()
    {
        var module = new FakeModule("basedata")
        {
            Permissions = [new PermissionDefinition("basedata.bom.submit")],
            StateMachines = [Machine("production.order", "basedata.bom.submit")],
        };

        Should.Throw<InvalidOperationException>(() => AppModuleCatalog.FromModules([module])).Message.ShouldContain("production.order");
    }

    [Fact]
    public void FromModules_WithStateMachineReferencingUnknownState_Throws()
    {
        var module = new FakeModule("basedata")
        {
            Permissions = [new PermissionDefinition("basedata.bom.submit")],
            StateMachines =
            [
                new StateMachineDefinition("basedata.bom", "draft", ["draft"], [new TransitionDefinition("submit", ["draft"], "ghost", "basedata.bom.submit")]),
            ],
        };

        Should.Throw<InvalidOperationException>(() => AppModuleCatalog.FromModules([module])).Message.ShouldContain("ghost");
    }

    [Fact]
    public void FromModules_WithDuplicateActionInSameState_Throws()
    {
        var module = new FakeModule("basedata")
        {
            Permissions = [new PermissionDefinition("basedata.bom.submit")],
            StateMachines =
            [
                new StateMachineDefinition(
                    "basedata.bom",
                    "draft",
                    ["draft", "a", "b"],
                    [
                        new TransitionDefinition("submit", ["draft"], "a", "basedata.bom.submit"),
                        new TransitionDefinition("submit", ["draft"], "b", "basedata.bom.submit"),
                    ]),
            ],
        };

        Should.Throw<InvalidOperationException>(() => AppModuleCatalog.FromModules([module])).Message.ShouldContain("重复声明");
    }

    [Fact]
    public void FromModules_WithOwnerRecipientOnEventWithoutOwner_Throws()
    {
        var module = new FakeModule("basedata")
        {
            NotificationEvents = [new NotificationEventDefinition("basedata.created") { DefaultRecipients = [new NotificationRecipient { Kind = NotificationRecipientKind.Owner }] }],
        };

        Should.Throw<InvalidOperationException>(() => AppModuleCatalog.FromModules([module])).Message.ShouldContain("没有单据负责人");
    }

    [Fact]
    public void FromModules_WithEventCodeOfAnotherModule_Throws()
    {
        var module = new FakeModule("basedata") { NotificationEvents = [new NotificationEventDefinition("other.created")] };

        Should.Throw<InvalidOperationException>(() => AppModuleCatalog.FromModules([module]));
    }

    [Fact]
    public void NotificationEventDefinition_DerivesResourceKeysFromCode()
    {
        var definition = new NotificationEventDefinition("basedata.created");

        definition.NameKey.ShouldBe("notification.basedata.created");
        definition.TitleKey.ShouldBe("notification.basedata.created.title");
        definition.BodyKey.ShouldBe("notification.basedata.created.body");
    }

    private static StateMachineDefinition Machine(string objectCode, string permission) =>
        new(objectCode, "draft", ["draft", "reviewing"], [new TransitionDefinition("submit", ["draft"], "reviewing", permission)]);

    [Fact]
    public void FromAssemblies_FindsPublicModulesWithParameterlessConstructor()
    {
        var catalog = AppModuleCatalog.FromAssemblies([typeof(DiscoverableModule).Assembly]);

        catalog.Modules.ShouldHaveSingleItem().ShouldBeOfType<DiscoverableModule>();
    }

    [Fact]
    public void Definitions_DeriveResourceKeysFromCode()
    {
        new PermissionDefinition("basedata.material.create").NameKey.ShouldBe("perm.basedata.material.create");
        new MenuDefinition("basedata.material", null, null, null, 0).TitleKey.ShouldBe("menu.basedata.material");
    }

    [Fact]
    public void AddAppModules_CallsRegisterServicesOfEachModule()
    {
        var module = Substitute.For<IAppModule>();
        module.Code.Returns("basedata");
        module.Permissions.Returns([]);
        module.Menus.Returns([]);
        module.BusinessObjects.Returns([]);
        var catalog = AppModuleCatalog.FromModules([module]);
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();

        services.AddAppModules(configuration, catalog);

        module.Received(1).RegisterServices(services, configuration);
        services.ShouldContain(descriptor => descriptor.ServiceType == typeof(AppModuleCatalog));
    }

    internal sealed class FakeModule(string code) : IAppModule
    {
        public string Code { get; } = code;

        public IEnumerable<PermissionDefinition> Permissions { get; init; } = [];

        public IEnumerable<MenuDefinition> Menus { get; init; } = [];

        public IEnumerable<BusinessObjectDefinition> BusinessObjects { get; init; } = [];

        public IEnumerable<StateMachineDefinition> StateMachines { get; init; } = [];

        public IEnumerable<NotificationEventDefinition> NotificationEvents { get; init; } = [];

        public void RegisterServices(IServiceCollection services, IConfiguration configuration)
        {
        }

        public void RegisterEndpoints(IEndpointRouteBuilder endpoints)
        {
        }

        public Task OnTenantProvisionedAsync(TenantProvisionContext context, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}

/// <summary>供程序集扫描测试发现的模块。</summary>
public sealed class DiscoverableModule : IAppModule
{
    public string Code => "discoverable";

    public IEnumerable<PermissionDefinition> Permissions => [];

    public IEnumerable<MenuDefinition> Menus => [];

    public IEnumerable<BusinessObjectDefinition> BusinessObjects => [];

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
    }

    public void RegisterEndpoints(IEndpointRouteBuilder endpoints)
    {
    }

    public Task OnTenantProvisionedAsync(TenantProvisionContext context, CancellationToken cancellationToken) => Task.CompletedTask;
}
