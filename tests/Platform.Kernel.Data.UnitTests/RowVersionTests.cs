using BuildingBlocks.Concurrency;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Platform.Kernel.Data.UnitTests;

/// <summary>乐观并发约定（docs/standards/06 §5，ADR 0018）：<see cref="IVersioned"/> 实体以 xmin 为并发令牌。</summary>
public class RowVersionTests
{
    [Fact]
    public void Model_VersionedEntity_MapsVersionToXminConcurrencyToken()
    {
        using var context = TestContexts.CreateLedgers();

        var property = context.Model.FindEntityType(typeof(Ledger)).ShouldNotBeNull()
            .FindProperty(nameof(IVersioned.Version)).ShouldNotBeNull();

        property.GetColumnName().ShouldBe(RowVersion.ColumnName);
        property.GetColumnType().ShouldBe("xid");
        property.IsConcurrencyToken.ShouldBeTrue();
        property.ValueGenerated.ShouldBe(ValueGenerated.OnAddOrUpdate);
    }

    [Fact]
    public void Model_UnversionedEntity_HasNoConcurrencyToken()
    {
        using var context = TestContexts.CreateWidgets();

        context.Model.FindEntityType(typeof(Widget)).ShouldNotBeNull()
            .GetProperties().ShouldNotContain(property => property.IsConcurrencyToken);
    }

    [Fact]
    public void CreateScript_DoesNotCreateXminColumn()
    {
        using var context = TestContexts.CreateLedgers();

        context.Database.GenerateCreateScript().ShouldNotContain("xmin");
    }

    [Fact]
    public void ExpectVersion_SetsOriginalValueForConcurrencyCheck()
    {
        using var context = TestContexts.CreateLedgers();
        var ledger = new Ledger { Id = Guid.CreateVersion7() };
        context.Attach(ledger);

        context.ExpectVersion(ledger, 42);

        context.Entry(ledger).Property(item => item.Version).OriginalValue.ShouldBe(42u);
    }

    [Theory]
    [InlineData(-1L)]
    [InlineData(4294967296L)]
    public void ExpectVersion_OutOfXminRange_ThrowsConflict(long version)
    {
        using var context = TestContexts.CreateLedgers();
        var ledger = new Ledger { Id = Guid.CreateVersion7() };
        context.Attach(ledger);

        Should.Throw<ConcurrencyConflictException>(() => context.ExpectVersion(ledger, version));
    }

    [Theory]
    [InlineData(0L, true)]
    [InlineData(4294967295L, true)]
    [InlineData(-1L, false)]
    [InlineData(4294967296L, false)]
    public void TryConvert_AcceptsOnlyXminRange(long version, bool expected)
    {
        RowVersion.TryConvert(version, out var value).ShouldBe(expected);
        if (expected)
        {
            value.ShouldBe((uint)version);
        }
    }
}
