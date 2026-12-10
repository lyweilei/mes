using BuildingBlocks.Concurrency;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Platform.Kernel.Data;

/// <summary>
/// 乐观并发约定（docs/standards/06 §5，ADR 0018）：实现 <see cref="IVersioned"/> 的租户实体，其 <see cref="IVersioned.Version"/>
/// 映射为 PostgreSQL 系统列 <c>xmin</c> 并作为并发令牌。由 <see cref="TenantDbContext"/> 建模时调用，模块不手写。
/// </summary>
public static class RowVersion
{
    /// <summary>系统列名。每次 UPDATE 都会换新值，不占用表空间，也不需要迁移。</summary>
    public const string ColumnName = "xmin";

    /// <summary>
    /// 客户端带回的版本能否作为 <c>xmin</c> 原值：<c>xmin</c> 是 32 位无符号整数，超出范围的版本不可能与任何记录一致。
    /// </summary>
    public static bool TryConvert(long version, out uint value)
    {
        if (version is >= 0 and <= uint.MaxValue)
        {
            value = (uint)version;
            return true;
        }

        value = 0;
        return false;
    }

    internal static void Configure(EntityTypeBuilder entity) =>
        // Npgsql 把 uint 行版本映射为 xmin（xid）：插入与更新后自动回读，UPDATE / DELETE 带上 WHERE xmin = 原值
        entity.Property(nameof(IVersioned.Version))
            .HasColumnName(ColumnName)
            .IsRowVersion();
}
