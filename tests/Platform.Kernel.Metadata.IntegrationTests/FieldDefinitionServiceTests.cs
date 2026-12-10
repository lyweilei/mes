using System.Text.Json.Nodes;
using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.Metadata.IntegrationTests;

/// <summary>字段管理用例在真实数据库上的行为（F-K01、BE-008）。每个用例用新租户，互不影响。</summary>
public class FieldDefinitionServiceTests(MetadataFixture fixture)
{
    private const string Gadget = GadgetModule.ObjectCode;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_ThenList_ReturnsSystemFieldsFollowedByCustomField()
    {
        var tenant = Guid.CreateVersion7();
        var created = await CreateAsync(tenant, "customer_part_no", FieldType.Text, filterable: true);

        created.Key.ShouldBe("ext.customer_part_no");
        created.Version.ShouldNotBeNull().ShouldBeGreaterThan(0u);

        var list = await WithServiceAsync(tenant, service => service.ListAsync(Gadget, CancellationToken));
        list.Value.Select(field => (field.Key, field.Source)).ShouldBe(
        [
            ("code", FieldSource.System),
            ("name", FieldSource.System),
            ("ext.customer_part_no", FieldSource.Custom),
        ]);
        list.Value[0].LabelKey.ShouldBe("field.basedata.gadget.code");
        list.Value[2].Label.ShouldBe("客户料号");
        list.Value[2].Filterable.ShouldBeTrue();
    }

    [Fact]
    public async Task Create_OnUnknownObject_ReturnsNotFound()
    {
        var result = await WithServiceAsync(Guid.CreateVersion7(), service => service.CreateAsync(
            "basedata.nothing", new CreateCustomFieldRequest { Code = "a", Type = FieldType.Text, Name = "A" }, CancellationToken));

        result.Error.Code.ShouldBe(CommonErrors.NotFound);
    }

    [Fact]
    public async Task Create_DuplicateCode_ReturnsCodeDuplicated()
    {
        var tenant = Guid.CreateVersion7();
        await CreateAsync(tenant, "batch_no", FieldType.Text);

        var result = await TryCreateAsync(tenant, "batch_no", FieldType.Integer);

        result.Error.Code.ShouldBe(MetadataErrors.CodeDuplicated);
        result.Error.Args["code"].ShouldBe("batch_no");
    }

    [Fact]
    public async Task Create_SameCodeInAnotherTenant_Succeeds()
    {
        await CreateAsync(Guid.CreateVersion7(), "shared_code", FieldType.Text);

        (await TryCreateAsync(Guid.CreateVersion7(), "shared_code", FieldType.Date)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Create_WithoutUser_ReturnsSessionExpired()
    {
        await using var scope = fixture.CreateScope(Guid.CreateVersion7(), userId: null);
        var service = scope.ServiceProvider.GetRequiredService<FieldDefinitionService>();

        var result = await service.CreateAsync(Gadget, new CreateCustomFieldRequest { Code = "a", Type = FieldType.Text, Name = "A" }, CancellationToken);

        result.Error.Code.Code.ShouldBe("auth.session.expired");
    }

    [Fact]
    public async Task Delete_HidesFieldButKeepsExtValuesAndReservesCode()
    {
        var tenant = Guid.CreateVersion7();
        await CreateAsync(tenant, "old_no", FieldType.Text);
        var gadgetId = await InsertGadgetAsync(tenant, "G-1", ext => ext["old_no"] = "X-1");

        (await WithServiceAsync(tenant, service => service.DeleteAsync(Gadget, "ext.old_no", CancellationToken))).IsSuccess.ShouldBeTrue();

        var list = await WithServiceAsync(tenant, service => service.ListAsync(Gadget, CancellationToken));
        list.Value.ShouldNotContain(field => field.Key == "ext.old_no");
        (await WithServiceAsync(tenant, service => service.GetFieldAsync(Gadget, "ext.old_no", CancellationToken))).Error.Code.ShouldBe(CommonErrors.NotFound);
        (await WithServiceAsync(tenant, service => service.DeleteAsync(Gadget, "ext.old_no", CancellationToken))).Error.Code.ShouldBe(CommonErrors.NotFound);

        // 历史值保留在 ext 中（F-K01 规则 2）；编码不复用，旧值不会被按新类型解读（ADR 0009）
        (await ReadGadgetExtAsync(tenant, gadgetId))["old_no"]!.GetValue<string>().ShouldBe("X-1");
        (await TryCreateAsync(tenant, "old_no", FieldType.Integer)).Error.Code.ShouldBe(MetadataErrors.CodeDuplicated);
    }

    [Fact]
    public async Task DeleteOrUpdate_SystemField_ReturnsSystemFieldReadonly()
    {
        var tenant = Guid.CreateVersion7();

        (await WithServiceAsync(tenant, service => service.DeleteAsync(Gadget, "code", CancellationToken)))
            .Error.Code.ShouldBe(MetadataErrors.SystemFieldReadonly);
        (await WithServiceAsync(tenant, service => service.UpdateAsync(Gadget, "name", new UpdateCustomFieldRequest { Version = 1, Name = "x" }, CancellationToken)))
            .Error.Code.ShouldBe(MetadataErrors.SystemFieldReadonly);
    }

    [Fact]
    public async Task Update_WithDifferentType_ReturnsTypeImmutable()
    {
        var tenant = Guid.CreateVersion7();
        var created = await CreateAsync(tenant, "weight", FieldType.Decimal);

        var result = await WithServiceAsync(tenant, service => service.UpdateAsync(
            Gadget, created.Key, new UpdateCustomFieldRequest { Version = created.Version, Type = FieldType.Integer, Name = "重量" }, CancellationToken));

        result.Error.Code.ShouldBe(MetadataErrors.TypeImmutable);
    }

    [Fact]
    public async Task Update_WithCurrentVersion_SavesAndBumpsVersion_StaleVersionConflicts()
    {
        var tenant = Guid.CreateVersion7();
        var created = await CreateAsync(tenant, "remark_code", FieldType.Text);

        var updated = await WithServiceAsync(tenant, service => service.UpdateAsync(
            Gadget, created.Key, new UpdateCustomFieldRequest { Version = created.Version, Name = "备注码", Filterable = true }, CancellationToken));
        updated.Value.Label.ShouldBe("备注码");
        updated.Value.Filterable.ShouldBeTrue();
        updated.Value.Version.ShouldNotBe(created.Version);

        var stale = await WithServiceAsync(tenant, service => service.UpdateAsync(
            Gadget, created.Key, new UpdateCustomFieldRequest { Version = created.Version, Name = "又改" }, CancellationToken));
        stale.Error.Code.ShouldBe(CommonErrors.ConcurrencyConflict);
    }

    [Fact]
    public async Task OtherTenant_CannotSeeUpdateOrDeleteField()
    {
        var owner = Guid.CreateVersion7();
        var other = Guid.CreateVersion7();
        var created = await CreateAsync(owner, "secret_no", FieldType.Text);

        (await WithServiceAsync(other, service => service.ListAsync(Gadget, CancellationToken))).Value.ShouldNotContain(field => field.Key == created.Key);
        (await WithServiceAsync(other, service => service.GetFieldAsync(Gadget, created.Key, CancellationToken))).Error.Code.ShouldBe(CommonErrors.NotFound);
        (await WithServiceAsync(other, service => service.UpdateAsync(
            Gadget, created.Key, new UpdateCustomFieldRequest { Version = created.Version, Name = "x" }, CancellationToken))).Error.Code.ShouldBe(CommonErrors.NotFound);
        (await WithServiceAsync(other, service => service.DeleteAsync(Gadget, created.Key, CancellationToken))).Error.Code.ShouldBe(CommonErrors.NotFound);

        (await WithServiceAsync(owner, service => service.GetFieldAsync(Gadget, created.Key, CancellationToken))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Provider_RevisionChangesOnEveryFieldChange()
    {
        var tenant = Guid.CreateVersion7();
        var revisions = new List<string> { await RevisionAsync(tenant) };

        var created = await CreateAsync(tenant, "lot", FieldType.Text);
        revisions.Add(await RevisionAsync(tenant));

        await WithServiceAsync(tenant, service => service.UpdateAsync(
            Gadget, created.Key, new UpdateCustomFieldRequest { Version = created.Version, Name = "批号" }, CancellationToken));
        revisions.Add(await RevisionAsync(tenant));

        await WithServiceAsync(tenant, service => service.DeleteAsync(Gadget, created.Key, CancellationToken));
        revisions.Add(await RevisionAsync(tenant));

        revisions.Distinct().Count().ShouldBe(4);
    }

    [Fact]
    public async Task Provider_ReturnsCurrentFieldsAndNullForUnknownObject()
    {
        var tenant = Guid.CreateVersion7();
        await CreateAsync(tenant, "color", FieldType.Select, options: [new FieldOption { Value = "red", Label = "红" }]);

        await using var scope = fixture.CreateScope(tenant, Guid.CreateVersion7());
        var provider = scope.ServiceProvider.GetRequiredService<IObjectFieldProvider>();

        var set = (await provider.GetAsync(Gadget, CancellationToken)).ShouldNotBeNull();
        set.Fields.Select(field => field.Key).ShouldBe(["code", "name", "ext.color"]);
        set.Fields[2].Options.ShouldNotBeNull().ShouldHaveSingleItem().Label.ShouldBe("红");
        (await provider.GetAsync("basedata.nothing", CancellationToken)).ShouldBeNull();
    }

    [Fact]
    public async Task ExtColumn_IsJsonbWithGinIndexAndSupportsContainmentQuery()
    {
        var tenant = Guid.CreateVersion7();
        var id = await InsertGadgetAsync(tenant, "G-ext", ext => ext["customer_part_no"] = "CP-778");

        await using var connection = new NpgsqlConnection(fixture.OwnerConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using var index = new NpgsqlCommand("SELECT indexdef FROM pg_indexes WHERE schemaname = 'basedata' AND indexname = 'gx_gadget_ext'", connection);
        ((string?)await index.ExecuteScalarAsync(CancellationToken)).ShouldNotBeNull().ShouldContain("USING gin (ext)");

        await using var scope = fixture.CreateScope(tenant, Guid.CreateVersion7());
        var db = scope.ServiceProvider.GetRequiredService<GadgetDbContext>();
        var found = await db.ExecuteInTransactionAsync(
            token => db.Gadgets.FromSql($"SELECT * FROM basedata.gadget WHERE ext @> {"{\"customer_part_no\":\"CP-778\"}"}::jsonb").Select(gadget => gadget.Id).ToListAsync(token),
            CancellationToken);
        found.ShouldBe([id]);
    }

    private async Task<FieldDefinitionDto> CreateAsync(
        Guid tenant, string code, FieldType type, bool filterable = false, IReadOnlyList<FieldOption>? options = null)
    {
        var result = await TryCreateAsync(tenant, code, type, filterable, options);
        result.IsSuccess.ShouldBeTrue(result.IsFailure ? result.Error.ToString() : null);
        return result.Value;
    }

    private Task<Result<FieldDefinitionDto>> TryCreateAsync(
        Guid tenant, string code, FieldType type, bool filterable = false, IReadOnlyList<FieldOption>? options = null) =>
        WithServiceAsync(tenant, service => service.CreateAsync(
            Gadget,
            new CreateCustomFieldRequest { Code = code, Type = type, Name = "客户料号", Filterable = filterable, Options = options },
            CancellationToken));

    private async Task<T> WithServiceAsync<T>(Guid tenant, Func<FieldDefinitionService, Task<T>> action)
    {
        await using var scope = fixture.CreateScope(tenant, Guid.CreateVersion7());
        return await action(scope.ServiceProvider.GetRequiredService<FieldDefinitionService>());
    }

    private async Task<string> RevisionAsync(Guid tenant)
    {
        await using var scope = fixture.CreateScope(tenant, Guid.CreateVersion7());
        var set = await scope.ServiceProvider.GetRequiredService<IObjectFieldProvider>().GetAsync(Gadget, CancellationToken);
        return set.ShouldNotBeNull().Revision;
    }

    private async Task<Guid> InsertGadgetAsync(Guid tenant, string code, Action<JsonObject> fill)
    {
        await using var scope = fixture.CreateScope(tenant, Guid.CreateVersion7());
        var db = scope.ServiceProvider.GetRequiredService<GadgetDbContext>();
        var gadget = new Gadget { Code = code };
        fill(gadget.Ext);
        db.Gadgets.Add(gadget);
        await db.SaveChangesAsync(CancellationToken);
        return gadget.Id;
    }

    private async Task<JsonObject> ReadGadgetExtAsync(Guid tenant, Guid id)
    {
        await using var scope = fixture.CreateScope(tenant, Guid.CreateVersion7());
        var db = scope.ServiceProvider.GetRequiredService<GadgetDbContext>();
        var gadget = await db.ExecuteInTransactionAsync(token => db.Gadgets.AsNoTracking().SingleAsync(item => item.Id == id, token), CancellationToken);
        return gadget.Ext;
    }
}
