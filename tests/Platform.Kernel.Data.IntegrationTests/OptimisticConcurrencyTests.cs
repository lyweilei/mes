using BuildingBlocks.Concurrency;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.Kernel.Data.IntegrationTests;

/// <summary>乐观并发（docs/standards/06 §5，ADR 0018）：xmin 为版本，带回旧版本保存时抛出 <see cref="ConcurrencyConflictException"/>。</summary>
public class OptimisticConcurrencyTests(PostgresFixture fixture)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Save_AssignsXminVersionAndChangesItOnUpdate()
    {
        var tenantId = Guid.CreateVersion7();
        var created = await InsertAsync(tenantId, "a");
        created.Version.ShouldNotBe(0u);

        var updated = await UpdateAsync(tenantId, created.Id, created.Version, "b");

        updated.ShouldNotBe(created.Version);
    }

    [Fact]
    public async Task Save_WithStaleVersion_ThrowsConflictAndKeepsRow()
    {
        var tenantId = Guid.CreateVersion7();
        var created = await InsertAsync(tenantId, "a");
        await UpdateAsync(tenantId, created.Id, created.Version, "b");

        await Should.ThrowAsync<ConcurrencyConflictException>(() => UpdateAsync(tenantId, created.Id, created.Version, "c"));

        (await ReadNameAsync(tenantId, created.Id)).ShouldBe("b");
    }

    [Fact]
    public async Task Save_WhenRowDeletedConcurrently_ThrowsConflict()
    {
        var tenantId = Guid.CreateVersion7();
        var created = await InsertAsync(tenantId, "a");

        await using var scope = fixture.CreateScope(tenantId);
        var context = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();
        var loaded = await context.ExecuteInTransactionAsync(token => context.VersionedProbes.SingleAsync(probe => probe.Id == created.Id, token), CancellationToken);

        await using (var other = fixture.CreateScope(tenantId))
        {
            var otherContext = other.ServiceProvider.GetRequiredService<ProbeDbContext>();
            await otherContext.ExecuteInTransactionAsync(
                token => otherContext.VersionedProbes.Where(probe => probe.Id == created.Id).ExecuteDeleteAsync(token),
                CancellationToken);
        }

        loaded.Name = "b";
        await Should.ThrowAsync<ConcurrencyConflictException>(() => context.ExecuteInTransactionAsync(token => context.SaveChangesAsync(token), CancellationToken));
    }

    private async Task<VersionedProbe> InsertAsync(Guid tenantId, string name)
    {
        var probe = new VersionedProbe { Name = name };
        await using var scope = fixture.CreateScope(tenantId);
        var context = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();
        context.VersionedProbes.Add(probe);
        await context.ExecuteInTransactionAsync(token => context.SaveChangesAsync(token), CancellationToken);
        return probe;
    }

    /// <summary>按「客户端带回的版本」修改，返回新版本。</summary>
    private async Task<uint> UpdateAsync(Guid tenantId, Guid id, long version, string name)
    {
        await using var scope = fixture.CreateScope(tenantId);
        var context = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();
        return await context.ExecuteInTransactionAsync(
            async token =>
            {
                var probe = await context.VersionedProbes.SingleAsync(item => item.Id == id, token);
                probe.Name = name;
                context.ExpectVersion(probe, version);
                await context.SaveChangesAsync(token);
                return probe.Version;
            },
            CancellationToken);
    }

    private async Task<string> ReadNameAsync(Guid tenantId, Guid id)
    {
        await using var scope = fixture.CreateScope(tenantId);
        var context = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();
        return await context.ExecuteInTransactionAsync(
            token => context.VersionedProbes.Where(probe => probe.Id == id).Select(probe => probe.Name).SingleAsync(token),
            CancellationToken);
    }
}
