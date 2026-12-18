using System.Net;
using System.Text.Json;
using TenantIsolation.Tests.Framework;
using TenantIsolation.Tests.Probe;

namespace TenantIsolation.Tests.Specs.Kernel;

/// <summary>
/// 审批流接口（BE-206）的跨租户用例：流程配置、审批实例与待办只属于所在租户。
/// 用探针对象 <c>probe.item</c> 提交审批；审批人是本租户新建的一个启用用户（不是 owner 自己），
/// 所以 owner 办理该待办得到 403，其他租户得到 404。
/// </summary>
public sealed class ApprovalIsolationSpec : TenantIsolationSpec
{
    private const string Flows = "/api/kernel/approval/flows";
    private const string Flow = "/api/kernel/approval/flows/{objectCode}";
    private const string Instances = "/api/kernel/approval/instances";
    private const string Tasks = "/api/kernel/approval/tasks";
    private const string Object = ProbeModule.ItemObjectCode;

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.NotListed("GET", Flows, async (owner, cancellationToken) =>
        {
            var approver = await CreateUserAsync(owner, cancellationToken);
            await SaveFlowAsync(owner, approver, null, cancellationToken);
            return new CrossTenantRequest(Flows, Marker: approver.ToString());
        }),

        CrossTenantCase.Custom("GET", Flow, async (owner, other, cancellationToken) =>
        {
            var approver = await CreateUserAsync(owner, cancellationToken);
            await SaveFlowAsync(owner, approver, null, cancellationToken);

            var seen = await other.GetAsync<JsonElement>($"{Flows}/{Object}", cancellationToken);
            seen.GetProperty("isConfigured").GetBoolean().ShouldBeFalse("其他租户看到的仍是未配置");
            seen.GetRawText().ShouldNotContain(approver.ToString());
        }),

        CrossTenantCase.Custom("PUT", Flow, async (owner, other, cancellationToken) =>
        {
            var approver = await CreateUserAsync(owner, cancellationToken);
            await SaveFlowAsync(owner, approver, null, cancellationToken);

            // 其他租户首次保存同一对象的流程不受本租户影响（不带 version 也成功）
            var otherApprover = await CreateUserAsync(other, cancellationToken);
            var saved = await SaveFlowAsync(other, otherApprover, null, cancellationToken);
            saved.GetProperty("isConfigured").GetBoolean().ShouldBeTrue();
            (await owner.GetAsync<JsonElement>($"{Flows}/{Object}", cancellationToken)).GetRawText().ShouldContain(approver.ToString());
        }),

        CrossTenantCase.Custom("POST", "/api/probe/items/{id:guid}/submit-approval", async (owner, other, cancellationToken) =>
        {
            var started = await StartAsync(owner, cancellationToken);

            // 其他租户的同一单据 ID 不存在：没有开启审批 → 不能提交，也看不到本租户的实例
            using var foreign = await other.SendAsync(HttpMethod.Post, $"/api/probe/items/{started.RecordId}/submit-approval", null, cancellationToken);
            foreign.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            using var read = await other.SendAsync(HttpMethod.Get, $"{Instances}/{started.InstanceId}", null, cancellationToken);
            read.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }),

        CrossTenantCase.NotListed("GET", Instances + "/started", async (owner, cancellationToken) =>
        {
            var started = await StartAsync(owner, cancellationToken);
            return new CrossTenantRequest(Instances + "/started", Marker: started.InstanceId.ToString());
        }),

        CrossTenantCase.NotFound("GET", Instances + "/{id:guid}", async (owner, cancellationToken) =>
        {
            var started = await StartAsync(owner, cancellationToken);
            return new CrossTenantRequest($"{Instances}/{started.InstanceId}", Marker: started.InstanceId.ToString());
        }),

        CrossTenantCase.NotFound("POST", Instances + "/{id:guid}/withdraw", async (owner, cancellationToken) =>
        {
            var started = await StartAsync(owner, cancellationToken);
            return new CrossTenantRequest($"{Instances}/{started.InstanceId}/withdraw");
        }),

        CrossTenantCase.Custom("GET", Tasks + "/todo", async (owner, other, cancellationToken) =>
        {
            var started = await StartAsync(owner, cancellationToken);

            var list = await other.Http.GetStringAsync(new Uri(Tasks + "/todo", UriKind.Relative), cancellationToken);
            list.ShouldNotContain(started.InstanceId.ToString());
        }),

        CrossTenantCase.Custom("GET", Tasks + "/done", async (owner, other, cancellationToken) =>
        {
            var started = await StartAsync(owner, cancellationToken);

            var list = await other.Http.GetStringAsync(new Uri(Tasks + "/done", UriKind.Relative), cancellationToken);
            list.ShouldNotContain(started.InstanceId.ToString());
        }),

        CrossTenantCase.NotListed("GET", Instances + "/suspended", async (owner, cancellationToken) =>
        {
            var suspended = await StartSuspendedAsync(owner, cancellationToken);
            return new CrossTenantRequest(Instances + "/suspended", Marker: suspended.ToString());
        }),

        CrossTenantCase.NotFound("POST", Instances + "/{id:guid}/return", async (owner, cancellationToken) =>
        {
            var suspended = await StartSuspendedAsync(owner, cancellationToken);
            return new CrossTenantRequest($"{Instances}/{suspended}/return");
        }),

        TaskCase("approve"),
        TaskCase("reject"),
        TaskCase("transfer"),
    ];

    private static CrossTenantCase TaskCase(string action) =>
        CrossTenantCase.Custom("POST", $"{Tasks}/{{id:guid}}/{action}", async (owner, other, cancellationToken) =>
        {
            var started = await StartAsync(owner, cancellationToken);
            var body = new { comment = "x", toUserId = Guid.CreateVersion7() };

            // 待办属于本租户的另一个用户：owner 不是审批人 → 403；其他租户根本看不到它 → 404
            using var own = await owner.SendAsync(HttpMethod.Post, $"{Tasks}/{started.TaskId}/{action}", body, cancellationToken);
            own.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            using var foreign = await other.SendAsync(HttpMethod.Post, $"{Tasks}/{started.TaskId}/{action}", body, cancellationToken);
            foreign.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        });

    /// <summary>本租户保存一条以本租户新建用户为唯一审批人的流程，并以 owner 身份对一个新单据提交审批。</summary>
    private static async Task<Started> StartAsync(TenantClient owner, CancellationToken cancellationToken)
    {
        var approver = await CreateUserAsync(owner, cancellationToken);
        await SaveFlowAsync(owner, approver, null, cancellationToken);

        var item = await owner.PostAsync<ProbeItemDto>("/api/probe/items", new ProbeItemRequest("A-" + Guid.CreateVersion7().ToString("N")[^10..]), cancellationToken);
        var submitted = await owner.PostAsync<JsonElement>($"/api/probe/items/{item.Id}/submit-approval", new { }, cancellationToken);
        var instanceId = submitted.GetProperty("instanceId").GetGuid();

        var instance = await owner.GetAsync<JsonElement>($"{Instances}/{instanceId}", cancellationToken);
        var taskId = instance.GetProperty("nodes")[0].GetProperty("tasks")[0].GetProperty("id").GetGuid();
        return new Started(item.Id, instanceId, taskId);
    }

    /// <summary>流程只有「上级」节点，而发起人没有所属部门 → 找不到审批人，实例异常挂起。</summary>
    private static async Task<Guid> StartSuspendedAsync(TenantClient owner, CancellationToken cancellationToken)
    {
        using var save = await owner.SendAsync(
            HttpMethod.Put, $"{Flows}/{Object}", new { isEnabled = true, nodes = new[] { new { kind = "superior", level = 1 } } }, cancellationToken);
        save.IsSuccessStatusCode.ShouldBeTrue(await save.Content.ReadAsStringAsync(cancellationToken));

        var item = await owner.PostAsync<ProbeItemDto>("/api/probe/items", new ProbeItemRequest("S-" + Guid.CreateVersion7().ToString("N")[^10..]), cancellationToken);
        var submitted = await owner.PostAsync<JsonElement>($"/api/probe/items/{item.Id}/submit-approval", new { }, cancellationToken);
        submitted.GetProperty("status").GetString().ShouldBe("suspended");
        return submitted.GetProperty("instanceId").GetGuid();
    }

    private static async Task<JsonElement> SaveFlowAsync(TenantClient client, Guid approver, long? version, CancellationToken cancellationToken)
    {
        using var response = await client.SendAsync(
            HttpMethod.Put,
            $"{Flows}/{Object}",
            new { isEnabled = true, nodes = new[] { new { kind = "user", userIds = new[] { approver } } }, version },
            cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        response.IsSuccessStatusCode.ShouldBeTrue($"保存审批流失败：{(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<Guid> CreateUserAsync(TenantClient client, CancellationToken cancellationToken)
    {
        var account = "U-" + Guid.CreateVersion7().ToString("N")[^20..];
        var phone = "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var created = await client.PostAsync<JsonElement>("/api/basedata/users", new { values = new { account, name = "审批人-" + account, phone } }, cancellationToken);
        return created.GetProperty("id").GetGuid();
    }

    private sealed record Started(Guid RecordId, Guid InstanceId, Guid TaskId);
}
