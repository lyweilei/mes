using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Platform.Kernel.Idempotency.IntegrationTests;

/// <summary>
/// <see cref="IIdempotencyStore"/> 的 PostgreSQL 实现（ADR 0018）。每个用例用新租户；夹具的时钟只向前拨，
/// 因此用例放在同一个类里顺序执行。
/// </summary>
public class PostgresIdempotencyStoreTests(IdempotencyFixture fixture)
{
    private const string Fingerprint = "f1";

    private static readonly IdempotentResponse _created =
        new(201, "application/json; charset=utf-8", "/api/basedata/materials/1", Encoding.UTF8.GetBytes("""{"id":"1"}"""));

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Claim_NewKey_AcquiresAndDuplicateIsInProgress()
    {
        var tenantId = Guid.CreateVersion7();
        var key = NewKey();

        (await ClaimAsync(tenantId, key)).ShouldBe(IdempotencyClaim.Acquired);
        (await ClaimAsync(tenantId, key)).ShouldBe(IdempotencyClaim.InProgress);
    }

    [Fact]
    public async Task Complete_ThenSameRequest_ReplaysStoredResponse()
    {
        var tenantId = Guid.CreateVersion7();
        var key = NewKey();
        await ClaimAsync(tenantId, key);

        await UseStoreAsync(tenantId, store => store.CompleteAsync(key, Fingerprint, _created, CancellationToken));

        var replay = (await ClaimAsync(tenantId, key)).ShouldBeOfType<IdempotencyClaim.ReplayClaim>().Response;
        replay.StatusCode.ShouldBe(_created.StatusCode);
        replay.ContentType.ShouldBe(_created.ContentType);
        replay.Location.ShouldBe(_created.Location);
        replay.Body.ToArray().ShouldBe(_created.Body.ToArray());
    }

    [Fact]
    public async Task SameKey_WithDifferentFingerprint_IsMismatchWhetherPendingOrCompleted()
    {
        var tenantId = Guid.CreateVersion7();
        var key = NewKey();
        await ClaimAsync(tenantId, key);

        (await ClaimAsync(tenantId, key, "other")).ShouldBe(IdempotencyClaim.Mismatch);

        await UseStoreAsync(tenantId, store => store.CompleteAsync(key, Fingerprint, _created, CancellationToken));
        (await ClaimAsync(tenantId, key, "other")).ShouldBe(IdempotencyClaim.Mismatch);
    }

    [Fact]
    public async Task Release_LetsTheNextRequestExecuteAgain()
    {
        var tenantId = Guid.CreateVersion7();
        var key = NewKey();
        await ClaimAsync(tenantId, key);

        await UseStoreAsync(tenantId, store => store.ReleaseAsync(key, Fingerprint, CancellationToken));

        (await ClaimAsync(tenantId, key, "other")).ShouldBe(IdempotencyClaim.Acquired);
    }

    [Fact]
    public async Task Complete_AfterClaimWasTakenOver_IsIgnored()
    {
        var tenantId = Guid.CreateVersion7();
        var key = NewKey();
        await ClaimAsync(tenantId, key);
        fixture.Time.Advance(IdempotencyFixture.Lease + TimeSpan.FromSeconds(1));
        (await ClaimAsync(tenantId, key, "other")).ShouldBe(IdempotencyClaim.Acquired);

        // 原占用者迟到的保存不能覆盖接管者的记录
        await UseStoreAsync(tenantId, store => store.CompleteAsync(key, Fingerprint, _created, CancellationToken));

        (await ClaimAsync(tenantId, key, "other")).ShouldBe(IdempotencyClaim.InProgress);
    }

    [Fact]
    public async Task PendingClaim_AfterLeaseExpires_CanBeReclaimed()
    {
        var tenantId = Guid.CreateVersion7();
        var key = NewKey();
        await ClaimAsync(tenantId, key);

        fixture.Time.Advance(IdempotencyFixture.Lease - TimeSpan.FromSeconds(1));
        (await ClaimAsync(tenantId, key)).ShouldBe(IdempotencyClaim.InProgress);

        fixture.Time.Advance(TimeSpan.FromSeconds(2));
        (await ClaimAsync(tenantId, key)).ShouldBe(IdempotencyClaim.Acquired);
    }

    [Fact]
    public async Task CompletedRecord_AfterRetention_IsTreatedAsNewRequest()
    {
        var tenantId = Guid.CreateVersion7();
        var key = NewKey();
        await ClaimAsync(tenantId, key);
        await UseStoreAsync(tenantId, store => store.CompleteAsync(key, Fingerprint, _created, CancellationToken));

        fixture.Time.Advance(IdempotencyFixture.Retention + TimeSpan.FromSeconds(1));

        (await ClaimAsync(tenantId, key, "other")).ShouldBe(IdempotencyClaim.Acquired);
    }

    [Fact]
    public async Task ConcurrentClaims_OnlyOneAcquires()
    {
        var tenantId = Guid.CreateVersion7();
        var key = NewKey();

        var claims = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => ClaimAsync(tenantId, key), CancellationToken)));

        claims.Count(claim => claim == IdempotencyClaim.Acquired).ShouldBe(1);
        claims.Count(claim => claim == IdempotencyClaim.InProgress).ShouldBe(7);
    }

    [Fact]
    public async Task SameUserAndRequestId_InAnotherTenant_IsIndependent()
    {
        var owner = Guid.CreateVersion7();
        var other = Guid.CreateVersion7();
        var key = NewKey();
        await ClaimAsync(owner, key);
        await UseStoreAsync(owner, store => store.CompleteAsync(key, Fingerprint, _created, CancellationToken));

        // 另一个租户用完全相同的用户 ID 与请求标识：既不重放本租户的响应，也不算内容不一致
        (await ClaimAsync(other, key, "other")).ShouldBe(IdempotencyClaim.Acquired);
        (await ClaimAsync(owner, key)).ShouldBeOfType<IdempotencyClaim.ReplayClaim>();

        (await CountAsync($"SELECT count(DISTINCT tenant_id) FROM kernel.idempotent_request WHERE request_id = '{key.RequestId}'")).ShouldBe(2);
    }

    [Fact]
    public async Task SameRequestId_ForAnotherUser_IsIndependent()
    {
        var tenantId = Guid.CreateVersion7();
        var key = NewKey();
        await ClaimAsync(tenantId, key);

        (await ClaimAsync(tenantId, key with { UserId = Guid.CreateVersion7() }, "other")).ShouldBe(IdempotencyClaim.Acquired);
    }

    [Fact]
    public async Task NewClaim_PurgesOnlyExpiredRecordsOfCurrentTenant()
    {
        var tenantId = Guid.CreateVersion7();
        var otherTenant = Guid.CreateVersion7();
        var expired = NewKey();
        var otherExpired = NewKey();
        await ClaimAsync(tenantId, expired);
        await ClaimAsync(otherTenant, otherExpired);
        fixture.Time.Advance(IdempotencyFixture.Lease + TimeSpan.FromSeconds(1));

        await ClaimAsync(tenantId, NewKey());

        (await CountAsync($"SELECT count(*) FROM kernel.idempotent_request WHERE request_id = '{expired.RequestId}'")).ShouldBe(0);
        (await CountAsync($"SELECT count(*) FROM kernel.idempotent_request WHERE request_id = '{otherExpired.RequestId}'")).ShouldBe(1, "RLS 之内只清理本租户的记录");
    }

    [Fact]
    public async Task WithoutTenant_Throws()
    {
        await Should.ThrowAsync<InvalidOperationException>(() => ClaimAsync(tenantId: null, NewKey()));
    }

    private static IdempotencyKey NewKey() => new(Guid.CreateVersion7(), Guid.CreateVersion7().ToString());

    private Task<IdempotencyClaim> ClaimAsync(Guid? tenantId, IdempotencyKey key, string fingerprint = Fingerprint) =>
        UseStoreAsync(tenantId, store => store.TryClaimAsync(key, fingerprint, CancellationToken));

    private async Task<T> UseStoreAsync<T>(Guid? tenantId, Func<IIdempotencyStore, Task<T>> action)
    {
        await using var scope = fixture.CreateScope(tenantId);
        return await action(scope.ServiceProvider.GetRequiredService<IIdempotencyStore>());
    }

    private async Task UseStoreAsync(Guid? tenantId, Func<IIdempotencyStore, Task> action)
    {
        await using var scope = fixture.CreateScope(tenantId);
        await action(scope.ServiceProvider.GetRequiredService<IIdempotencyStore>());
    }

    /// <summary>以 BYPASSRLS 的平台角色计数，看得到所有租户。</summary>
    private async Task<long> CountAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(fixture.Database.PlatformConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return (long)(await command.ExecuteScalarAsync(CancellationToken))!;
    }
}
