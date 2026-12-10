using TenantIsolation.Tests.Framework;
using TenantIsolation.Tests.Probe;

namespace TenantIsolation.Tests.Specs.Kernel;

/// <summary>表单 Schema 接口（BE-009）的跨租户用例：本租户的自定义字段不出现在其他租户的表单 Schema 中。</summary>
public sealed class FormSchemaIsolationSpec : TenantIsolationSpec
{
    private const string FormSchema = "/api/kernel/form-schemas/{objectCode}";

    private static readonly string _fieldsPath = $"/api/kernel/business-objects/{ProbeModule.ItemObjectCode}/fields";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.NotListed("GET", FormSchema, async (owner, cancellationToken) =>
        {
            var code = "f" + Guid.CreateVersion7().ToString("N")[^20..];
            var name = "field-" + Guid.CreateVersion7().ToString("N");
            await owner.PostAsync<object>(_fieldsPath, new { code, type = "text", name }, cancellationToken);
            return new CrossTenantRequest($"/api/kernel/form-schemas/{ProbeModule.ItemObjectCode}?mode=edit", Marker: name);
        }),
    ];
}
