using BuildingBlocks.MultiTenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Data.UnitTests;

public class TenantDbContextTests
{
    [Fact]
    public void Model_WhenEntityIsNotTenantOwned_Throws()
    {
        using var context = TestContexts.CreateGadgets();

        var exception = Should.Throw<InvalidOperationException>(() => context.Model);

        exception.Message.ShouldContain(nameof(ITenantOwned));
        exception.Message.ShouldContain(typeof(Gadget).FullName!);
    }

    [Fact]
    public void Model_TenantEntity_HasNamedTenantFilterAndImmutableTenantColumn()
    {
        using var context = TestContexts.CreateWidgets();

        var entityType = context.Model.FindEntityType(typeof(Widget)).ShouldNotBeNull();
        var tenantProperty = entityType.FindProperty(nameof(ITenantOwned.TenantId)).ShouldNotBeNull();

        entityType.FindDeclaredQueryFilter(TenantDbContext.TenantFilterName).ShouldNotBeNull();
        entityType.GetSchema().ShouldBe("basedata");
        entityType.GetTableName().ShouldBe("widget");
        tenantProperty.GetColumnName().ShouldBe(TenantDbContext.TenantColumnName);
        tenantProperty.IsNullable.ShouldBeFalse();
        tenantProperty.GetAfterSaveBehavior().ShouldBe(PropertySaveBehavior.Throw);
    }

    [Fact]
    public void Query_AlwaysFiltersByCurrentTenant()
    {
        var tenant = new TenantContext();
        tenant.Initialize(Guid.CreateVersion7(), userId: null);
        using var context = TestContexts.CreateWidgets(tenant);

        var sql = context.Widgets.Where(widget => widget.Name == "x").ToQueryString();

        sql.ShouldContain("w.tenant_id = @");
    }

    [Fact]
    public void Constructor_ForcesTransactionForEverySave()
    {
        using var context = TestContexts.CreateWidgets();

        context.Database.AutoTransactionBehavior.ShouldBe(AutoTransactionBehavior.Always);
    }

    [Fact]
    public void CreateScript_ForTenantTable_EnablesAndForcesRowLevelSecurity()
    {
        using var context = TestContexts.CreateWidgets();

        var script = context.Database.GenerateCreateScript();

        script.ShouldContain("""CREATE TABLE basedata.widget""");
        script.ShouldContain("""ALTER TABLE basedata.widget ENABLE ROW LEVEL SECURITY;""");
        script.ShouldContain("""ALTER TABLE basedata.widget FORCE ROW LEVEL SECURITY;""");
        script.ShouldContain("""DROP POLICY IF EXISTS tenant_isolation ON basedata.widget;""");
        script.ShouldContain(
            "CREATE POLICY tenant_isolation ON basedata.widget "
            + "USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid) "
            + "WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);");
        script.IndexOf("CREATE TABLE basedata.widget", StringComparison.Ordinal)
            .ShouldBeLessThan(script.IndexOf("ENABLE ROW LEVEL SECURITY", StringComparison.Ordinal));
    }

    [Fact]
    public void MigrationsSqlGenerator_ForTableWithoutTenantColumn_DoesNotAddPolicy()
    {
        using var context = TestContexts.CreateWidgets();
        var generator = context.GetService<IMigrationsSqlGenerator>();
        var createTable = new CreateTableOperation { Schema = "basedata", Name = "lookup" };
        createTable.Columns.Add(new AddColumnOperation { Schema = "basedata", Table = "lookup", Name = "id", ClrType = typeof(Guid) });

        var commands = generator.Generate([createTable]);

        commands.ShouldHaveSingleItem().CommandText.ShouldNotContain("ROW LEVEL SECURITY");
    }

    [Fact]
    public void MigrationsSqlGenerator_ForTenantTable_EmitsPolicyAsSeparateCommands()
    {
        using var context = TestContexts.CreateWidgets();
        var generator = context.GetService<IMigrationsSqlGenerator>();
        var createTable = new CreateTableOperation { Schema = "basedata", Name = "material" };
        createTable.Columns.Add(new AddColumnOperation { Schema = "basedata", Table = "material", Name = "id", ClrType = typeof(Guid) });
        createTable.Columns.Add(new AddColumnOperation { Schema = "basedata", Table = "material", Name = "tenant_id", ClrType = typeof(Guid) });

        var commands = generator.Generate([createTable]);

        commands.Count.ShouldBe(5);
        commands[4].CommandText.ShouldStartWith("CREATE POLICY tenant_isolation ON basedata.material");
    }

    [Fact]
    public void RowLevelSecurity_EnableStatements_AreRepeatable()
    {
        var statements = RowLevelSecurity.EnableStatements("\"basedata\".\"material\"");

        // ENABLE / FORCE 本身幂等；策略先删后建，重复执行不报错（docs/standards/06 §8）
        statements.ShouldContain("DROP POLICY IF EXISTS tenant_isolation ON \"basedata\".\"material\"");
        statements.Count(statement => statement.StartsWith("CREATE POLICY", StringComparison.Ordinal)).ShouldBe(1);
    }
}
