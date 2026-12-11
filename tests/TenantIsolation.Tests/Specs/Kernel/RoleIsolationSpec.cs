using System.Net;
using System.Net.Http.Json;
using TenantIsolation.Tests.Framework;

namespace TenantIsolation.Tests.Specs.Kernel;

/// <summary>权限内核角色接口（BE-106）的跨租户用例：角色及其成员、权限只属于所在租户，其他租户读不到、改不了、删不掉。</summary>
public sealed class RoleIsolationSpec : TenantIsolationSpec
{
    private const string Roles = "/api/kernel/roles";
    private const string Role = "/api/kernel/roles/{id:guid}";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.Custom("POST", Roles, async (owner, other, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);

            using var response = await other.SendAsync(HttpMethod.Get, $"{Roles}/{created.Id}", null, cancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound, "本租户新建的角色不应被其他租户读到");
            var list = await other.Http.GetStringAsync(new Uri(Roles, UriKind.Relative), cancellationToken);
            list.ShouldNotContain(created.Name);
        }),

        CrossTenantCase.NotListed("GET", Roles, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest(Roles, Marker: created.Name);
        }),

        CrossTenantCase.NotFound("GET", Role, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest($"{Roles}/{created.Id}", Marker: created.Name);
        }),

        CrossTenantCase.NotFound("PUT", Role, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest($"{Roles}/{created.Id}", new { name = UniqueName(), version = created.Version }, Marker: created.Name);
        }),

        CrossTenantCase.NotFound("DELETE", Role, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest($"{Roles}/{created.Id}");
        }),

        CrossTenantCase.NotFound("POST", "/api/kernel/roles/{id:guid}/copy", async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest($"{Roles}/{created.Id}/copy", new { name = UniqueName() }, Marker: created.Name);
        }),

        CrossTenantCase.NotFound("PUT", "/api/kernel/roles/{id:guid}/users", async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest($"{Roles}/{created.Id}/users", new { userIds = Array.Empty<Guid>(), version = created.Version });
        }),
    ];

    private static Task<CreatedRole> CreateAsync(TenantClient owner, CancellationToken cancellationToken) =>
        owner.PostAsync<CreatedRole>(Roles, new { name = UniqueName(), defaultScope = "self" }, cancellationToken);

    private static string UniqueName() => "role-" + Guid.CreateVersion7().ToString("N");

    private sealed record CreatedRole(Guid Id, string Name, uint Version);
}
