using TenantIsolation.Tests.Framework;
using TenantIsolation.Tests.Probe;

namespace TenantIsolation.Tests.Specs.Kernel;

/// <summary>列表 Schema 接口（BE-010）的跨租户用例：本租户的自定义字段不出现在其他租户的列表 Schema 中。</summary>
public sealed class ListSchemaIsolationSpec : TenantIsolationSpec
{
    private const string ListSchema = "/api/kernel/list-schemas/{objectCode}";

    private static readonly string _fieldsPath = $"/api/kernel/business-objects/{ProbeModule.ItemObjectCode}/fields";
    private static readonly string _listSchemaPath = $"/api/kernel/list-schemas/{ProbeModule.ItemObjectCode}";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.NotListed("GET", ListSchema, async (owner, cancellationToken) =>
        {
            var created = await owner.PostAsync<CreatedField>(
                _fieldsPath,
                new { code = "f" + Guid.CreateVersion7().ToString("N")[^20..], type = "text", name = "field-" + Guid.CreateVersion7().ToString("N"), filterable = true },
                cancellationToken);
            return new CrossTenantRequest(_listSchemaPath, Marker: created.Label);
        }),
    ];

    private sealed record CreatedField(string Key, string Label);
}
