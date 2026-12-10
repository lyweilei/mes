using System.Net;
using System.Net.Http.Json;
using TenantIsolation.Tests.Framework;
using TenantIsolation.Tests.Probe;

namespace TenantIsolation.Tests.Specs.Probe;

/// <summary>
/// 探针模块的跨租户用例，也是业务模块编写用例的范本：每个接口一个用例，
/// 本租户经由公开接口准备数据，返回其他租户要发起的同一个请求。
/// </summary>
public sealed class ProbeItemIsolationSpec : TenantIsolationSpec
{
    private const string Items = "/api/probe/items";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.Custom("POST", Items, async (owner, other, cancellationToken) =>
        {
            var created = await owner.PostAsync<ProbeItemDto>(Items, new ProbeItemRequest(UniqueName()), cancellationToken);

            using var response = await other.SendAsync(HttpMethod.Get, $"{Items}/{created.Id}", null, cancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound, "本租户新建的资源不应被其他租户读到");
            var list = await other.Http.GetFromJsonAsync<List<ProbeItemDto>>(Items, cancellationToken);
            list.ShouldNotBeNull().ShouldNotContain(item => item.Id == created.Id);
        }),

        CrossTenantCase.NotListed("GET", Items, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest(Items, Marker: created.Id.ToString());
        }),

        CrossTenantCase.NotFound("GET", $"{Items}/{{id:guid}}", async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest($"{Items}/{created.Id}", Marker: created.Name);
        }),

        CrossTenantCase.NotFound("PUT", $"{Items}/{{id:guid}}", async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest($"{Items}/{created.Id}", new ProbeItemRequest(UniqueName()), Marker: created.Name);
        }),

        CrossTenantCase.NotFound("DELETE", $"{Items}/{{id:guid}}", async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest($"{Items}/{created.Id}");
        }),
    ];

    private static Task<ProbeItemDto> CreateAsync(TenantClient owner, CancellationToken cancellationToken) =>
        owner.PostAsync<ProbeItemDto>(Items, new ProbeItemRequest(UniqueName()), cancellationToken);

    private static string UniqueName() => "probe-" + Guid.CreateVersion7().ToString("N");
}
