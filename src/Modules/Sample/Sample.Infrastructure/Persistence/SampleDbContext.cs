using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Data;
using Platform.Kernel.MultiTenancy;
using Sample.Domain.Vouchers;

namespace Sample.Infrastructure.Persistence;

/// <summary>样例模块（BE-408）的租户上下文，schema <c>sample</c>。<c>tenant_id</c>、全局过滤器、RLS、<c>ext</c> 列与 GIN 索引、<c>xmin</c> 并发令牌由内核数据层生成。</summary>
public sealed class SampleDbContext(DbContextOptions<SampleDbContext> options, ITenantContext tenantContext)
    : TenantDbContext(options, tenantContext)
{
    public const string SchemaName = "sample";

    /// <summary>样例单据编号唯一索引。</summary>
    internal const string VoucherCodeIndex = "ux_voucher_tenant_id_code";

    public override string Schema => SchemaName;

    public DbSet<Voucher> Vouchers => Set<Voucher>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Voucher>(entity =>
        {
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Code).IsRequired();
            entity.Property(item => item.Title).IsRequired();
            entity.Property(item => item.Status).IsRequired();
            entity.Ignore(item => item.IsEditable);
            entity.HasIndex(item => new { item.TenantId, item.Code }).IsUnique().HasDatabaseName(VoucherCodeIndex);
        });
    }
}
