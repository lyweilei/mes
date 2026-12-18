using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Web;

namespace Platform.TenantManagement.Usage;

/// <summary>运营后台的用量统计接口（BE-405，PRD F-O03）。继承 <see cref="TenantEndpoints"/> 的运营账号授权与跨租户豁免。</summary>
internal static class TenantUsageEndpoints
{
    public static void MapTenantUsage(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        group.MapGet("/usage", OverviewAsync)
            .WithName("GetTenantUsageOverview")
            .WithSummary("各租户某月（缺省当月）的用量概览：短信条数合计、附件存储量；按短信条数降序")
            .Produces<IReadOnlyList<TenantUsageOverviewItemDto>>();

        group.MapGet("/tenants/{id:guid}/usage", TrendAsync)
            .WithName("GetTenantUsage")
            .WithSummary("某租户按日的短信与存储趋势，缺省最近 30 天，最长 366 天")
            .Produces<TenantUsageDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/usage/collect", CollectAsync)
            .WithName("CollectTenantUsage")
            .WithSummary("按日补采用量（北京时间自然日，缺省今天）：幂等整日重算；存储量只能反映采集时刻，过去日期的存储以采集时刻为准")
            .Produces<TenantUsageCollectResult>();
    }

    private static async Task<IResult> OverviewAsync(int? year, int? month, TenantUsageService usage, CancellationToken cancellationToken) =>
        Results.Ok(await usage.GetOverviewAsync(year, month, cancellationToken).ConfigureAwait(false));

    private static async Task<IResult> TrendAsync(Guid id, DateOnly? from, DateOnly? to, TenantUsageService usage, CancellationToken cancellationToken) =>
        (await usage.GetTrendAsync(id, from, to, cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> CollectAsync(DateOnly? date, TenantUsageService usage, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var day = date ?? DateOnly.FromDateTime(timeProvider.GetUtcNow().ToOffset(TenantUsageService.DisplayOffset).DateTime);
        return Results.Ok(await usage.CollectAsync(day, cancellationToken).ConfigureAwait(false));
    }
}
