using System.Net;
using System.Net.Http.Json;
using TenantIsolation.Tests.Framework;
using TenantIsolation.Tests.Probe;

namespace TenantIsolation.Tests.Specs.Kernel;

/// <summary>元数据内核字段管理接口（BE-008）的跨租户用例：自定义字段定义按租户隔离，其他租户看不到、改不了、删不掉。</summary>
public sealed class FieldDefinitionIsolationSpec : TenantIsolationSpec
{
    private const string Fields = "/api/kernel/business-objects/{objectCode}/fields";
    private const string Field = "/api/kernel/business-objects/{objectCode}/fields/{fieldKey}";

    private static readonly string _fieldsPath = $"/api/kernel/business-objects/{ProbeModule.ItemObjectCode}/fields";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.Custom("POST", Fields, async (owner, other, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);

            using var response = await other.SendAsync(HttpMethod.Get, $"{_fieldsPath}/{created.Key}", null, cancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound, "本租户新建的字段不应被其他租户读到");
            var list = await other.Http.GetStringAsync(new Uri(_fieldsPath, UriKind.Relative), cancellationToken);
            list.ShouldNotContain(created.Key);
        }),

        CrossTenantCase.NotListed("GET", Fields, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest(_fieldsPath, Marker: created.Key);
        }),

        CrossTenantCase.NotFound("GET", Field, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest($"{_fieldsPath}/{created.Key}", Marker: created.Label);
        }),

        CrossTenantCase.NotFound("PUT", Field, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest(
                $"{_fieldsPath}/{created.Key}",
                new { version = created.Version, name = UniqueName(), filterable = true },
                Marker: created.Label);
        }),

        CrossTenantCase.NotFound("DELETE", Field, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest($"{_fieldsPath}/{created.Key}");
        }),
    ];

    private static Task<CreatedField> CreateAsync(TenantClient owner, CancellationToken cancellationToken) =>
        owner.PostAsync<CreatedField>(
            _fieldsPath,
            new { code = "f" + Guid.CreateVersion7().ToString("N")[^20..], type = "text", name = UniqueName(), filterable = true },
            cancellationToken);

    private static string UniqueName() => "field-" + Guid.CreateVersion7().ToString("N");

    private sealed record CreatedField(string Key, string Label, uint Version);
}
