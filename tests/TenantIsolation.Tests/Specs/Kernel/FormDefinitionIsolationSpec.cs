using System.Text.Json;
using TenantIsolation.Tests.Framework;
using TenantIsolation.Tests.Probe;

namespace TenantIsolation.Tests.Specs.Kernel;

/// <summary>表单设计接口（BE-111）的跨租户用例：其他租户看不到、改不了、删不掉本租户的表单设计，也不会因此改变自己的表单 Schema。</summary>
public sealed class FormDefinitionIsolationSpec : TenantIsolationSpec
{
    private const string Forms = "/api/kernel/business-objects/{objectCode}/forms";
    private const string Form = "/api/kernel/business-objects/{objectCode}/forms/{id:guid}";
    private static readonly string _item = $"/api/kernel/business-objects/{ProbeModule.ItemObjectCode}/forms";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.NotListed("GET", Forms, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueName(), cancellationToken);
            return new CrossTenantRequest(_item, Marker: created.Name);
        }),

        CrossTenantCase.NotFound("GET", Form, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueName(), cancellationToken);
            return new CrossTenantRequest($"{_item}/{created.Id}", Marker: created.Name);
        }),

        CrossTenantCase.Custom("POST", Forms, async (owner, other, cancellationToken) =>
        {
            var name = UniqueName();
            var created = await CreateAsync(owner, name, cancellationToken);

            // 其他租户的表单 Schema 不受影响；同名表单、同样设为默认在另一租户内互不冲突
            using var schema = await other.SendAsync(HttpMethod.Get, $"/api/kernel/form-schemas/{ProbeModule.ItemObjectCode}?mode=edit", null, cancellationToken);
            (await schema.Content.ReadAsStringAsync(cancellationToken)).ShouldNotContain(name);
            var same = await CreateAsync(other, name, cancellationToken);
            same.Id.ShouldNotBe(created.Id);
        }),

        CrossTenantCase.NotFound("PUT", Form, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueName(), cancellationToken);
            return new CrossTenantRequest($"{_item}/{created.Id}", Body(created.Name + "改", created.Version), Marker: created.Name);
        }),

        CrossTenantCase.NotFound("DELETE", Form, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueName(), cancellationToken);
            return new CrossTenantRequest($"{_item}/{created.Id}");
        }),
    ];

    private static string UniqueName() => "表单" + Guid.CreateVersion7().ToString("N")[^12..];

    private static object Body(string name, long? version = null) => new
    {
        version,
        name,
        isDefault = true,
        columns = 2,
        groups = new[] { new { code = "basic", title = name, fields = new[] { new { key = "name" } } } },
    };

    private static async Task<(Guid Id, string Name, long Version)> CreateAsync(TenantClient client, string name, CancellationToken cancellationToken)
    {
        var form = await client.PostAsync<JsonElement>(_item, Body(name), cancellationToken);
        return (form.GetProperty("id").GetGuid(), name, form.GetProperty("version").GetInt64());
    }
}
