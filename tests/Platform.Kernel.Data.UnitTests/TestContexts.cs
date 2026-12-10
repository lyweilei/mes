using BuildingBlocks.Concurrency;
using BuildingBlocks.MultiTenancy;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Data.UnitTests;

public sealed class Widget : ITenantOwned
{
    public Guid Id { get; set; }

    public Guid TenantId { get; private set; }

    public string Name { get; set; } = "";
}

/// <summary>走乐观并发的租户实体。</summary>
public sealed class Ledger : ITenantOwned, IVersioned
{
    public Guid Id { get; set; }

    public Guid TenantId { get; private set; }

    public uint Version { get; private set; }
}

/// <summary>未实现 <see cref="ITenantOwned"/> 的实体，用来验证建模时被拒绝。</summary>
public sealed class Gadget
{
    public Guid Id { get; set; }
}

public sealed class WidgetDbContext(DbContextOptions<WidgetDbContext> options, ITenantContext tenantContext)
    : TenantDbContext(options, tenantContext)
{
    public override string Schema => "basedata";

    public DbSet<Widget> Widgets => Set<Widget>();

    protected override void ConfigureModel(ModelBuilder modelBuilder) => modelBuilder.Entity<Widget>();
}

public sealed class GadgetDbContext(DbContextOptions<GadgetDbContext> options, ITenantContext tenantContext)
    : TenantDbContext(options, tenantContext)
{
    public override string Schema => "basedata";

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Widget>();
        modelBuilder.Entity<Gadget>();
    }
}

public sealed class LedgerDbContext(DbContextOptions<LedgerDbContext> options, ITenantContext tenantContext)
    : TenantDbContext(options, tenantContext)
{
    public override string Schema => "basedata";

    public DbSet<Ledger> Ledgers => Set<Ledger>();

    protected override void ConfigureModel(ModelBuilder modelBuilder) => modelBuilder.Entity<Ledger>();
}

internal static class TestContexts
{
    /// <summary>不会真正连接的数据源：建模、生成 SQL 都不需要数据库。</summary>
    private static readonly NpgsqlDataSource _dataSource = NpgsqlDataSource.Create("Host=localhost;Database=unit;Username=unit;Password=unit");

    public static WidgetDbContext CreateWidgets(ITenantContext? tenantContext = null) =>
        new(Options<WidgetDbContext>(), tenantContext ?? new TenantContext());

    public static LedgerDbContext CreateLedgers() => new(Options<LedgerDbContext>(), new TenantContext());

    public static GadgetDbContext CreateGadgets() => new(Options<GadgetDbContext>(), new TenantContext());

    private static DbContextOptions<TContext> Options<TContext>()
        where TContext : DbContext
    {
        var builder = new DbContextOptionsBuilder<TContext>();
        KernelDataServiceCollectionExtensions.ConfigureTenantDbContext(builder, _dataSource, "basedata");
        return builder.Options;
    }
}
