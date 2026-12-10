using System.Text.Json.Nodes;
using BuildingBlocks.Metadata;
using BuildingBlocks.MultiTenancy;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Data.UnitTests;

/// <summary>可扩展业务对象的 ext 列约定（BE-008，docs/standards/06 §4 §6）。</summary>
public class ExtensionColumnTests
{
    private static readonly NpgsqlDataSource _dataSource = NpgsqlDataSource.Create("Host=localhost;Database=unit;Username=unit;Password=unit");

    [Fact]
    public void Model_ExtensibleEntity_MapsExtAsRequiredJsonbWithDefault()
    {
        using var context = CreateContext();

        var property = context.Model.FindEntityType(typeof(Gizmo)).ShouldNotBeNull().FindProperty(nameof(IExtensible.Ext)).ShouldNotBeNull();

        property.GetColumnName().ShouldBe("ext");
        property.GetColumnType().ShouldBe("jsonb");
        property.IsNullable.ShouldBeFalse();
        property.GetDefaultValueSql().ShouldBe("'{}'::jsonb");
    }

    [Fact]
    public void CreateScript_ExtensibleEntity_HasGinIndexNamedByConvention()
    {
        using var context = CreateContext();

        var script = context.Database.GenerateCreateScript();

        script.ShouldContain("CREATE INDEX gx_gizmo_ext ON basedata.gizmo USING gin (ext);");
    }

    [Fact]
    public void Model_NonExtensibleEntity_HasNoExtColumn()
    {
        using var context = CreateContext();

        context.Model.FindEntityType(typeof(Widget)).ShouldNotBeNull().FindProperty("Ext").ShouldBeNull();
    }

    [Fact]
    public void ChangeTracking_InPlaceModificationOfExt_IsDetected()
    {
        var tenant = new TenantContext();
        tenant.Initialize(Guid.CreateVersion7(), userId: null);
        using var context = CreateContext(tenant);
        var gizmo = new Gizmo { Id = Guid.CreateVersion7() };
        context.Attach(gizmo);

        gizmo.Ext["customer_part_no"] = "CP-1";
        context.ChangeTracker.DetectChanges();

        context.Entry(gizmo).Property(item => item.Ext).IsModified.ShouldBeTrue();
    }

    [Fact]
    public void GinIndexName_FollowsNamingStandard()
    {
        ExtensionColumn.GinIndexName("material").ShouldBe("gx_material_ext");
    }

    private static GizmoDbContext CreateContext(ITenantContext? tenantContext = null)
    {
        var builder = new DbContextOptionsBuilder<GizmoDbContext>();
        KernelDataServiceCollectionExtensions.ConfigureTenantDbContext(builder, _dataSource, "basedata");
        return new GizmoDbContext(builder.Options, tenantContext ?? new TenantContext());
    }

    public sealed class Gizmo : ITenantOwned, IExtensible
    {
        public Guid Id { get; set; }

        public Guid TenantId { get; private set; }

        public JsonObject Ext { get; private set; } = new();
    }

    public sealed class GizmoDbContext(DbContextOptions<GizmoDbContext> options, ITenantContext tenantContext)
        : TenantDbContext(options, tenantContext)
    {
        public override string Schema => "basedata";

        protected override void ConfigureModel(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Gizmo>();
            modelBuilder.Entity<Widget>();
        }
    }
}
