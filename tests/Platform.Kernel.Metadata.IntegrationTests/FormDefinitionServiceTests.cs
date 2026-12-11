using BuildingBlocks.Errors;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Forms;
using Platform.Kernel.Metadata.Forms;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.Metadata.IntegrationTests;

/// <summary>表单设计用例在真实数据库上的行为（F-K02、BE-111）。每个用例用新租户，互不影响。</summary>
public class FormDefinitionServiceTests(MetadataFixture fixture)
{
    private const string Gadget = GadgetModule.ObjectCode;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private static SaveFormDefinitionRequest Request(string name, bool isDefault = false, uint? version = null) => new()
    {
        Version = version,
        Name = name,
        IsDefault = isDefault,
        Columns = 2,
        Groups = [new FormLayoutGroup { Code = "basic", Title = "基本信息", Fields = [new FormLayoutField { Key = "name" }, new FormLayoutField { Key = "code", Hidden = true, DefaultValue = System.Text.Json.JsonSerializer.SerializeToElement("AUTO") }] }],
    };

    [Fact]
    public async Task Create_ThenList_ReturnsInCreationOrder()
    {
        var tenant = Guid.CreateVersion7();
        await WithAsync(tenant, service => service.CreateAsync(Gadget, Request("甲"), CancellationToken));
        await WithAsync(tenant, service => service.CreateAsync(Gadget, Request("乙"), CancellationToken));

        var list = await WithAsync(tenant, service => service.ListAsync(Gadget, CancellationToken));

        list.Value.Select(form => form.Name).ShouldBe(["甲", "乙"]);
    }

    [Fact]
    public async Task Create_DuplicateName_ReturnsNameDuplicated()
    {
        var tenant = Guid.CreateVersion7();
        await WithAsync(tenant, service => service.CreateAsync(Gadget, Request("同名"), CancellationToken));

        var result = await WithAsync(tenant, service => service.CreateAsync(Gadget, Request("同名"), CancellationToken));

        result.Error.Code.ShouldBe(MetadataErrors.FormNameDuplicated);
    }

    [Fact]
    public async Task Create_AsDefault_DemotesPreviousDefault()
    {
        var tenant = Guid.CreateVersion7();
        await WithAsync(tenant, service => service.CreateAsync(Gadget, Request("旧默认", isDefault: true), CancellationToken));
        await WithAsync(tenant, service => service.CreateAsync(Gadget, Request("新默认", isDefault: true), CancellationToken));

        var list = await WithAsync(tenant, service => service.ListAsync(Gadget, CancellationToken));

        list.Value.Where(form => form.IsDefault).Select(form => form.Name).ShouldBe(["新默认"]);
    }

    [Fact]
    public async Task Create_WithUnknownField_ReturnsValidationError()
    {
        var request = Request("坏") with { Groups = [new FormLayoutGroup { Code = "a", Title = "甲", Fields = [new FormLayoutField { Key = "ext.nope" }] }] };

        var result = await WithAsync(Guid.CreateVersion7(), service => service.CreateAsync(Gadget, request, CancellationToken));

        result.Error.Code.ShouldBe(CommonErrors.ValidationFailed);
        result.Error.FieldErrors.Single().Field.ShouldBe("groups[0].fields[0].key");
    }

    [Fact]
    public async Task Create_WithNonexistentRole_ReturnsValidationError()
    {
        var result = await WithAsync(Guid.CreateVersion7(), service => service.CreateAsync(Gadget, Request("角色") with { RoleIds = [Guid.CreateVersion7()] }, CancellationToken));

        result.IsFailure.ShouldBeTrue(); // 没有角色目录（或角色不存在）时，角色一律无效
        result.Error.FieldErrors.Single().Field.ShouldBe("roleIds[0]");
    }

    [Fact]
    public async Task Update_WithStaleVersion_ReturnsConcurrencyConflict()
    {
        var tenant = Guid.CreateVersion7();
        var created = await WithAsync(tenant, service => service.CreateAsync(Gadget, Request("版本"), CancellationToken));
        var version = created.Value.Version;
        (await WithAsync(tenant, service => service.UpdateAsync(Gadget, created.Value.Id, Request("版本改", version: version), CancellationToken))).IsSuccess.ShouldBeTrue();

        var stale = await WithAsync(tenant, service => service.UpdateAsync(Gadget, created.Value.Id, Request("版本再改", version: version), CancellationToken));

        stale.Error.Code.ShouldBe(CommonErrors.ConcurrencyConflict);
    }

    [Fact]
    public async Task Delete_RemovesForm_AndOtherTenantCannotSeeIt()
    {
        var tenant = Guid.CreateVersion7();
        var created = await WithAsync(tenant, service => service.CreateAsync(Gadget, Request("删我"), CancellationToken));

        (await WithAsync(Guid.CreateVersion7(), service => service.GetAsync(Gadget, created.Value.Id, CancellationToken))).Error.Code.ShouldBe(CommonErrors.NotFound);
        (await WithAsync(tenant, service => service.DeleteAsync(Gadget, created.Value.Id, CancellationToken))).IsSuccess.ShouldBeTrue();
        (await WithAsync(tenant, service => service.GetAsync(Gadget, created.Value.Id, CancellationToken))).Error.Code.ShouldBe(CommonErrors.NotFound);
    }

    [Fact]
    public async Task Resolve_UsesDefaultFormWhenNoRoleMatches_AndBuiltInWhenNone()
    {
        var tenant = Guid.CreateVersion7();
        await using (var scope = fixture.CreateScope(tenant, Guid.CreateVersion7()))
        {
            (await scope.ServiceProvider.GetRequiredService<IFormLayoutProvider>().ResolveAsync(Gadget, CancellationToken)).ShouldBeNull();
        }

        await WithAsync(tenant, service => service.CreateAsync(Gadget, Request("默认", isDefault: true), CancellationToken));
        await using var next = fixture.CreateScope(tenant, Guid.CreateVersion7());
        var layout = await next.ServiceProvider.GetRequiredService<IFormLayoutProvider>().ResolveAsync(Gadget, CancellationToken);

        layout.ShouldNotBeNull().Groups.Single().Title.ShouldBe("基本信息");
        var fields = await next.ServiceProvider.GetRequiredService<IObjectFieldProvider>().GetAsync(Gadget, CancellationToken);
        var schema = FormSchemaBuilder.Build(fields!, FormMode.Create, layout);
        schema.Fields.Single(field => field.Key == "code").Hidden.ShouldBe(true);
        SchemaChecker.CheckFormSchema(schema).ShouldBeEmpty();
    }

    private async Task<Result<T>> WithAsync<T>(Guid tenant, Func<FormDefinitionService, Task<Result<T>>> action)
    {
        await using var scope = fixture.CreateScope(tenant, Guid.CreateVersion7());
        return await action(scope.ServiceProvider.GetRequiredService<FormDefinitionService>());
    }

    private async Task<Result> WithAsync(Guid tenant, Func<FormDefinitionService, Task<Result>> action)
    {
        await using var scope = fixture.CreateScope(tenant, Guid.CreateVersion7());
        return await action(scope.ServiceProvider.GetRequiredService<FormDefinitionService>());
    }
}
