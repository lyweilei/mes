using BuildingBlocks.Concurrency;
using BuildingBlocks.MultiTenancy;
using Microsoft.EntityFrameworkCore;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Data.IntegrationTests;

/// <summary>测试用租户实体，落在 basedata schema（<c>erp_app</c> 有该 schema 的默认 DML 授权）。</summary>
public sealed class Probe : ITenantOwned
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid TenantId { get; private set; }

    public required string Name { get; set; }
}

/// <summary>走乐观并发（xmin）的测试实体。</summary>
public sealed class VersionedProbe : ITenantOwned, IVersioned
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid TenantId { get; private set; }

    public required string Name { get; set; }

    public uint Version { get; private set; }
}

public sealed class ProbeDbContext(DbContextOptions<ProbeDbContext> options, ITenantContext tenantContext)
    : TenantDbContext(options, tenantContext)
{
    public const string SchemaName = "basedata";

    public override string Schema => SchemaName;

    public DbSet<Probe> Probes => Set<Probe>();

    public DbSet<VersionedProbe> VersionedProbes => Set<VersionedProbe>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Probe>(entity => entity.HasIndex(probe => new { probe.TenantId, probe.Name }).IsUnique());
        modelBuilder.Entity<VersionedProbe>();
    }
}
