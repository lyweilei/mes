using System.Text.Json;
using TenantIsolation.Tests.Framework;

namespace TenantIsolation.Tests.Specs.Kernel;

/// <summary>操作日志查询接口（BE-108）的跨租户用例：其他租户的全局日志与单据变更记录里看不到本租户的日志。</summary>
public sealed class AuditLogIsolationSpec : TenantIsolationSpec
{
    private const string Logs = "/api/kernel/audit-logs";
    private const string RecordLogs = "/api/kernel/audit-logs/records/{objectCode}/{recordId:guid}";
    private const string Departments = "/api/basedata/departments";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.NotListed("GET", Logs + "/", async (owner, cancellationToken) =>
        {
            var created = await CreateDepartmentAsync(owner, cancellationToken);
            return new CrossTenantRequest(Logs + "?pageSize=200", Marker: created.Code);
        }),

        CrossTenantCase.NotListed("GET", RecordLogs, async (owner, cancellationToken) =>
        {
            var created = await CreateDepartmentAsync(owner, cancellationToken);
            return new CrossTenantRequest($"/api/kernel/audit-logs/records/basedata.department/{created.Id}", Marker: created.Code);
        }),
    ];

    private static async Task<(Guid Id, string Code)> CreateDepartmentAsync(TenantClient client, CancellationToken cancellationToken)
    {
        var code = "D-" + Guid.CreateVersion7().ToString("N")[^20..];
        var record = await client.PostAsync<JsonElement>(Departments, new { values = new { code, name = "部门-" + code } }, cancellationToken);
        return (record.GetProperty("id").GetGuid(), code);
    }
}
