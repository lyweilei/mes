using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Platform.TenantManagement.Tenants;
using Platform.TenantManagement.Usage;

namespace Platform.TenantManagement.IntegrationTests;

/// <summary>用量统计（BE-405，PRD F-O03）：短信条数与附件存储按租户按日采集，运营按租户查看趋势。</summary>
public sealed class TenantUsageTests(TenantHostFixture fixture)
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    private static long _phoneSeed = 3_960_000_000;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private static string NextPhone() => $"1{Interlocked.Increment(ref _phoneSeed):D10}";

    private static DateTimeOffset Noon(DateOnly date) => new(date.ToDateTime(new TimeOnly(12, 0)), TimeUsageOffset);

    private static readonly TimeSpan TimeUsageOffset = TenantUsageService.DisplayOffset;

    private async Task<TenantDto> CreateTenantAsync()
    {
        using var client = fixture.CreateOperatorClient();
        var request = new CreateTenantRequest("用量测试工厂", "F" + Guid.CreateVersion7().ToString("N")[^12..], "用量测试工厂", null, null, null, null, null, NextPhone(), [], 10, null, "formal", null, TimeProvider.System.GetUtcNow().AddYears(1));
        var response = await client.PostAsJsonAsync("/ops-api/tenants", request, _json, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<TenantDto>(_json, CancellationToken))!;
    }

    private async Task InsertSmsAsync(Guid? tenantId, DateTimeOffset at, bool sent) =>
        await fixture.WithSystemAsync(async db => await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO platform.sms_verification (id, phone, tenant_id, code_hash, requested_at, failed_attempts)
            VALUES ({Guid.CreateVersion7()}, {NextPhone()}, {tenantId}, {(sent ? new byte[] { 1, 2, 3 } : null)}, {at.ToUniversalTime()}, 0)
            """,
            CancellationToken));

    private async Task InsertAttachmentAsync(Guid tenantId, long size, DateTimeOffset createdAt, string status = "ready") =>
        await fixture.WithSystemAsync(async db =>
        {
            var id = Guid.CreateVersion7();
            return await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO kernel.attachment (id, tenant_id, object_code, file_name, extension, content_type, size, storage_key, status, created_at, created_by, updated_at)
                VALUES ({id}, {tenantId}, 'basedata.material', 'a.pdf', '.pdf', 'application/pdf', {size}, {"usage/" + id}, {status}, {createdAt.ToUniversalTime()}, {Guid.CreateVersion7()}, {createdAt.ToUniversalTime()})
                """,
                CancellationToken);
        });

    private async Task CollectAsync(DateOnly date)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TenantUsageService>().CollectAsync(date, CancellationToken);
    }

    private async Task<TenantUsageDto> GetTrendAsync(Guid tenantId, DateOnly from, DateOnly to)
    {
        using var client = fixture.CreateOperatorClient();
        return (await client.GetFromJsonAsync<TenantUsageDto>($"/ops-api/tenants/{tenantId}/usage?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}", _json, CancellationToken))!;
    }

    [Fact]
    public async Task Collect_CountsOnlySentSmsOfThatTenantAndDay_InBeijingTime()
    {
        var tenant = await CreateTenantAsync();
        var other = await CreateTenantAsync();
        var day = new DateOnly(2026, 3, 10);
        var start = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TenantUsageService.DisplayOffset);

        await InsertSmsAsync(tenant.Id, start, sent: true); // 当日 0 点整，计入
        await InsertSmsAsync(tenant.Id, Noon(day), sent: true);
        await InsertSmsAsync(tenant.Id, Noon(day), sent: false); // 被拒绝，没有发出
        await InsertSmsAsync(null, Noon(day), sent: true); // 运营登录，不记租户
        await InsertSmsAsync(tenant.Id, start.AddMinutes(-1), sent: true); // 前一天 23:59
        await InsertSmsAsync(tenant.Id, start.AddDays(1), sent: true); // 次日 0 点，不计
        await InsertSmsAsync(other.Id, Noon(day), sent: true);

        await CollectAsync(day);

        var trend = await GetTrendAsync(tenant.Id, day, day);
        trend.Days.Single().SmsCount.ShouldBe(2);
        trend.SmsTotal.ShouldBe(2);
        (await GetTrendAsync(other.Id, day, day)).SmsTotal.ShouldBe(1);
    }

    [Fact]
    public async Task Collect_SumsReadyAttachmentsOfTenantUpToEndOfDay_AndIsIdempotent()
    {
        var tenant = await CreateTenantAsync();
        var day = new DateOnly(2026, 4, 20);
        await InsertAttachmentAsync(tenant.Id, 1000, Noon(day.AddDays(-3)));
        await InsertAttachmentAsync(tenant.Id, 500, Noon(day));
        await InsertAttachmentAsync(tenant.Id, 70_000, Noon(day), status: "pending"); // 未就绪不计
        await InsertAttachmentAsync(tenant.Id, 9_999, Noon(day.AddDays(1))); // 次日上传，不计入当日

        await CollectAsync(day);
        await CollectAsync(day);

        var usage = (await GetTrendAsync(tenant.Id, day, day)).Days.ShouldHaveSingleItem();
        usage.StorageBytes.ShouldBe(1500);
        usage.AttachmentCount.ShouldBe(2);

        await CollectAsync(day.AddDays(1));
        var next = (await GetTrendAsync(tenant.Id, day, day.AddDays(1))).Days;
        next.Select(item => item.StorageBytes).ShouldBe([1500L, 11_499L]);
    }

    [Fact]
    public async Task Collect_WritesZeroRowForTenantWithoutUsage()
    {
        var tenant = await CreateTenantAsync();
        var day = new DateOnly(2026, 5, 1);

        await CollectAsync(day);

        var usage = (await GetTrendAsync(tenant.Id, day, day)).Days.ShouldHaveSingleItem();
        (usage.SmsCount, usage.StorageBytes, usage.AttachmentCount).ShouldBe((0, 0L, 0));
    }

    [Fact]
    public async Task Overview_SumsSmsOfMonth_AndTakesLatestStorage()
    {
        var tenant = await CreateTenantAsync();
        var first = new DateOnly(2026, 6, 5);
        var second = new DateOnly(2026, 6, 6);
        await InsertSmsAsync(tenant.Id, Noon(first), sent: true);
        await InsertSmsAsync(tenant.Id, Noon(second), sent: true);
        await InsertSmsAsync(tenant.Id, Noon(second), sent: true);
        await InsertAttachmentAsync(tenant.Id, 300, Noon(first));
        await InsertAttachmentAsync(tenant.Id, 200, Noon(second));
        await CollectAsync(first);
        await CollectAsync(second);

        using var client = fixture.CreateOperatorClient();
        var overview = (await client.GetFromJsonAsync<List<TenantUsageOverviewItemDto>>("/ops-api/usage?year=2026&month=6", _json, CancellationToken))!;

        var item = overview.Single(row => row.TenantId == tenant.Id);
        (item.SmsCount, item.StorageBytes, item.AttachmentCount).ShouldBe((3, 500L, 2));
    }

    [Fact]
    public async Task Trend_RejectsReversedOrTooLongRange_AndUnknownTenant()
    {
        var tenant = await CreateTenantAsync();
        using var client = fixture.CreateOperatorClient();

        (await client.GetAsync($"/ops-api/tenants/{tenant.Id}/usage?from=2026-02-02&to=2026-02-01", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await client.GetAsync($"/ops-api/tenants/{tenant.Id}/usage?from=2024-01-01&to=2026-02-01", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await client.GetAsync($"/ops-api/tenants/{Guid.CreateVersion7()}/usage", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CollectEndpoint_RequiresOperator()
    {
        using var tenantClient = fixture.CreateTenantClient(Guid.CreateVersion7());
        using var anonymous = fixture.CreateAnonymousClient();

        (await tenantClient.PostAsync("/ops-api/usage/collect", null, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await anonymous.PostAsync("/ops-api/usage/collect", null, CancellationToken)).StatusCode.ShouldBeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);

        using var client = fixture.CreateOperatorClient();
        (await client.PostAsync("/ops-api/usage/collect?date=2026-07-01", null, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
