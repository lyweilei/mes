using System.Net;
using System.Text.Json;
using TenantIsolation.Tests.Framework;
using TenantIsolation.Tests.Hosting;
using TenantIsolation.Tests.Probe;

namespace TenantIsolation.Tests;

/// <summary>审批流办理（BE-206）的端到端用例：节点推进、会签 / 或签、驳回、撤回、转交、找不到审批人时异常挂起。以探针对象 <c>probe.item</c> 提交。</summary>
public class ApprovalFlowTests(IsolationHostFixture fixture)
{
    private const string Approval = "/api/kernel/approval";

    [Fact]
    public async Task TwoNodes_AreProcessedInOrder_ThenApproved()
    {
        var scene = await SceneAsync([UserNode(1, "all"), UserNode(1, "all")]);
        var (first, second) = (scene.Users[0], scene.Users[1]);

        var started = await scene.SubmitAsync();
        started.Status.ShouldBe("pending");
        (await TodoAsync(first)).ShouldContain(started.InstanceId);
        (await TodoAsync(second)).ShouldNotContain(started.InstanceId);

        await ActAsync(first, started.InstanceId, "approve", HttpStatusCode.NoContent);
        (await TodoAsync(second)).ShouldContain(started.InstanceId);
        (await StatusAsync(scene.Initiator, started.InstanceId)).ShouldBe("pending");

        await ActAsync(second, started.InstanceId, "approve", HttpStatusCode.NoContent);
        (await StatusAsync(scene.Initiator, started.InstanceId)).ShouldBe("approved");
        (await DoneAsync(first)).ShouldContain(started.InstanceId);
    }

    [Fact]
    public async Task CountersignNode_NeedsEveryone()
    {
        var scene = await SceneAsync([UserNode(2, "all")]);
        var started = await scene.SubmitAsync();

        await ActAsync(scene.Users[0], started.InstanceId, "approve", HttpStatusCode.NoContent);
        (await StatusAsync(scene.Initiator, started.InstanceId)).ShouldBe("pending");

        await ActAsync(scene.Users[1], started.InstanceId, "approve", HttpStatusCode.NoContent);
        (await StatusAsync(scene.Initiator, started.InstanceId)).ShouldBe("approved");
    }

    [Fact]
    public async Task CountersignNode_ConcurrentLastApprovals_StillAdvanceTheFlow()
    {
        // 会签节点 + 后续节点：两人同时同意时必须恰有一方推进流程，不能两边都以为对方没处理
        for (var round = 0; round < 5; round++)
        {
            var scene = await SceneAsync([UserNode(2, "all"), UserNode(1, "all")]);
            var started = await scene.SubmitAsync();
            var (first, second, next) = (scene.Users[0], scene.Users[1], scene.Users[2]);
            var firstTask = await TaskIdAsync(first, started.InstanceId);
            var secondTask = await TaskIdAsync(second, started.InstanceId);

            var results = await Task.WhenAll(
                first.SendAsync(HttpMethod.Post, $"{Approval}/tasks/{firstTask}/approve", new { }, TestContext.Current.CancellationToken),
                second.SendAsync(HttpMethod.Post, $"{Approval}/tasks/{secondTask}/approve", new { }, TestContext.Current.CancellationToken));
            results.ShouldAllBe(response => response.StatusCode == HttpStatusCode.NoContent);

            (await TodoAsync(next)).ShouldContain(started.InstanceId, $"第 {round} 轮：并发会签后下一节点没有待办");
            (await StatusAsync(scene.Initiator, started.InstanceId)).ShouldBe("pending");
        }
    }

    [Fact]
    public async Task AnySignNode_FirstApprovalCompletesAndCancelsTheOthers()
    {
        var scene = await SceneAsync([UserNode(2, "any")]);
        var started = await scene.SubmitAsync();

        await ActAsync(scene.Users[0], started.InstanceId, "approve", HttpStatusCode.NoContent);

        (await StatusAsync(scene.Initiator, started.InstanceId)).ShouldBe("approved");
        (await TodoAsync(scene.Users[1])).ShouldNotContain(started.InstanceId);
        await ActAsync(scene.Users[1], started.InstanceId, "approve", HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Reject_EndsTheFlow_AndOthersCannotActAnymore()
    {
        var scene = await SceneAsync([UserNode(2, "all")]);
        var started = await scene.SubmitAsync();

        await ActAsync(scene.Users[0], started.InstanceId, "reject", HttpStatusCode.NoContent);

        (await StatusAsync(scene.Initiator, started.InstanceId)).ShouldBe("rejected");
        await ActAsync(scene.Users[1], started.InstanceId, "approve", HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Resubmit_WhileInProgress_IsConflict_ButAllowedAfterRejection()
    {
        var scene = await SceneAsync([UserNode(1, "all")]);
        var started = await scene.SubmitAsync();

        using var again = await scene.Initiator.SendAsync(HttpMethod.Post, $"/api/probe/items/{scene.RecordId}/submit-approval", new { }, TestContext.Current.CancellationToken);
        again.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        await ActAsync(scene.Users[0], started.InstanceId, "reject", HttpStatusCode.NoContent);
        var second = await scene.SubmitAsync();
        second.InstanceId.ShouldNotBe(started.InstanceId);
        second.Status.ShouldBe("pending");
    }

    [Fact]
    public async Task Withdraw_BeforeFirstNodeIsProcessed_Works_AfterwardsNot()
    {
        var scene = await SceneAsync([UserNode(1, "all"), UserNode(1, "all")]);
        var first = await scene.SubmitAsync();
        await WithdrawAsync(scene.Initiator, first.InstanceId, HttpStatusCode.NoContent);
        (await StatusAsync(scene.Initiator, first.InstanceId)).ShouldBe("withdrawn");
        (await TodoAsync(scene.Users[0])).ShouldNotContain(first.InstanceId);

        var second = await scene.SubmitAsync();
        await ActAsync(scene.Users[0], second.InstanceId, "approve", HttpStatusCode.NoContent);
        await WithdrawAsync(scene.Initiator, second.InstanceId, HttpStatusCode.UnprocessableEntity);
        (await StatusAsync(scene.Initiator, second.InstanceId)).ShouldBe("pending");
    }

    [Fact]
    public async Task Transfer_GivesTheTaskToAnotherUser()
    {
        var scene = await SceneAsync([UserNode(1, "all")], extraUsers: 1);
        var started = await scene.SubmitAsync();
        var target = scene.Extra[0];

        using var transfer = await scene.Users[0].SendAsync(
            HttpMethod.Post, $"{Approval}/tasks/{await TaskIdAsync(scene.Users[0], started.InstanceId)}/transfer", new { toUserId = target.UserId }, TestContext.Current.CancellationToken);
        transfer.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await TodoAsync(scene.Users[0])).ShouldNotContain(started.InstanceId);
        (await TodoAsync(target)).ShouldContain(started.InstanceId);
        await ActAsync(target, started.InstanceId, "approve", HttpStatusCode.NoContent);
        (await StatusAsync(scene.Initiator, started.InstanceId)).ShouldBe("approved");
    }

    [Fact]
    public async Task Callback_WritesBusinessRecordInTheSameTransaction_WhenApproved()
    {
        var scene = await SceneAsync([UserNode(1, "all")], itemName: "ok-item");
        var started = await scene.SubmitAsync();

        await ActAsync(scene.Users[0], started.InstanceId, "approve", HttpStatusCode.NoContent);

        (await StatusAsync(scene.Initiator, started.InstanceId)).ShouldBe("approved");
        (await ItemNameAsync(scene)).ShouldBe("ok-item|approved");
    }

    [Fact]
    public async Task Callback_Failure_RollsBackTheBusinessWriteAndTheApproval()
    {
        var scene = await SceneAsync([UserNode(1, "all")], itemName: "fail:item");
        var started = await scene.SubmitAsync();
        var taskId = await TaskIdAsync(scene.Users[0], started.InstanceId);

        using var response = await scene.Users[0].SendAsync(HttpMethod.Post, $"{Approval}/tasks/{taskId}/approve", new { }, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await ItemNameAsync(scene)).ShouldBe("fail:item", "回调已写入的单据必须随审批一起回滚");
        (await StatusAsync(scene.Initiator, started.InstanceId)).ShouldBe("pending");
        (await TodoAsync(scene.Users[0])).ShouldContain(started.InstanceId, "待办仍在，可重试");
    }

    [Fact]
    public async Task Callback_Exception_RollsBackTheBusinessWriteAndTheApproval()
    {
        var scene = await SceneAsync([UserNode(1, "all")], itemName: "throw:item");
        var started = await scene.SubmitAsync();
        var taskId = await TaskIdAsync(scene.Users[0], started.InstanceId);

        try
        {
            using var response = await scene.Users[0].SendAsync(HttpMethod.Post, $"{Approval}/tasks/{taskId}/approve", new { }, TestContext.Current.CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        }
        catch (InvalidOperationException)
        {
            // 测试宿主可能把未处理异常直接抛给调用方
        }

        (await ItemNameAsync(scene)).ShouldBe("throw:item", "回调已写入的单据必须随审批一起回滚");
        (await StatusAsync(scene.Initiator, started.InstanceId)).ShouldBe("pending");
        (await TodoAsync(scene.Users[0])).ShouldContain(started.InstanceId);
    }

    [Fact]
    public async Task Lists_PageThroughEverythingWithCursor_WithoutGapsOrDuplicates()
    {
        // 同一审批人积累 5 条待办，每页 2 条：翻完恰好 5 条且不重复；待办、我发起的、挂起列表同理
        var scene = await SceneAsync([UserNode(1, "all")]);
        var instanceIds = new List<Guid> { (await scene.SubmitAsync()).InstanceId };
        for (var i = 1; i < 5; i++)
        {
            var item = await scene.Initiator.PostAsync<ProbeItemDto>("/api/probe/items", new ProbeItemRequest("P-" + i), TestContext.Current.CancellationToken);
            var result = await scene.Initiator.PostAsync<JsonElement>($"/api/probe/items/{item.Id}/submit-approval", new { }, TestContext.Current.CancellationToken);
            instanceIds.Add(result.GetProperty("instanceId").GetGuid());
        }

        var todo = await PageAllAsync(scene.Users[0], $"{Approval}/tasks/todo", "instanceId");
        todo.Count.ShouldBe(5);
        todo.Distinct().Count().ShouldBe(5);
        todo.ShouldBe(instanceIds.AsEnumerable().Reverse(), "待办按创建时间新的在前");

        var started = await PageAllAsync(scene.Initiator, $"{Approval}/instances/started", "id");
        started.Order().ShouldBe(instanceIds.Order());

        using var bad = await scene.Users[0].SendAsync(HttpMethod.Get, $"{Approval}/tasks/todo?cursor=not-a-cursor", null, TestContext.Current.CancellationToken);
        bad.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task SuspendedList_PagesOldestFirst()
    {
        var scene = await SceneAsync([new { kind = "superior", level = 1 }], users: 0);
        var ids = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            var item = await scene.Initiator.PostAsync<ProbeItemDto>("/api/probe/items", new ProbeItemRequest("S-" + i), TestContext.Current.CancellationToken);
            var result = await scene.Initiator.PostAsync<JsonElement>($"/api/probe/items/{item.Id}/submit-approval", new { }, TestContext.Current.CancellationToken);
            result.GetProperty("status").GetString().ShouldBe("suspended");
            ids.Add(result.GetProperty("instanceId").GetGuid());
        }

        (await PageAllAsync(scene.Initiator, $"{Approval}/instances/suspended", "id")).ShouldBe(ids, "挂起列表最早的在前");
    }

    private static async Task<List<Guid>> PageAllAsync(TenantClient client, string path, string idProperty)
    {
        var all = new List<Guid>();
        string? cursor = null;
        for (var pages = 0; pages < 20; pages++)
        {
            var url = $"{path}?limit=2" + (cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}");
            var page = await client.GetAsync<JsonElement>(url, TestContext.Current.CancellationToken);
            var items = page.GetProperty("items").EnumerateArray().ToList();
            items.Count.ShouldBeLessThanOrEqualTo(2);
            all.AddRange(items.Select(item => item.GetProperty(idProperty).GetGuid()));
            cursor = page.TryGetProperty("nextCursor", out var next) && next.ValueKind == JsonValueKind.String ? next.GetString() : null;
            if (cursor is null)
            {
                return all;
            }
        }

        throw new InvalidOperationException("分页没有结束。");
    }

    [Theory]
    [InlineData("reuse")]
    [InlineData("join")]
    public async Task NestedFailure_CannotBeCommittedByTheOuterTransaction(string mode)
    {
        using var client = fixture.CreateClient(Guid.CreateVersion7());

        try
        {
            using var response = await client.SendAsync(HttpMethod.Post, $"/api/probe/nested-failure/{mode}", null, TestContext.Current.CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        }
        catch (InvalidOperationException)
        {
            // 测试宿主可能把未处理异常直接抛给调用方
        }

        var items = await client.GetAsync<JsonElement>("/api/probe/items", TestContext.Current.CancellationToken);
        items.EnumerateArray().Select(item => item.GetProperty("name").GetString()).ShouldNotContain("nested-" + mode, "内层失败后外层不能提交内层已保存的数据");
    }

    [Theory]
    [InlineData("reuse")]
    [InlineData("join")]
    public async Task NestedException_CaughtByTheOuter_CannotBeCommitted(string mode)
    {
        using var client = fixture.CreateClient(Guid.CreateVersion7());

        try
        {
            using var response = await client.SendAsync(HttpMethod.Post, $"/api/probe/nested-exception/{mode}", null, TestContext.Current.CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        }
        catch (InvalidOperationException)
        {
            // 测试宿主可能把未处理异常直接抛给调用方
        }

        var items = await client.GetAsync<JsonElement>("/api/probe/items", TestContext.Current.CancellationToken);
        items.EnumerateArray().Select(item => item.GetProperty("name").GetString()).ShouldNotContain("nested-exception-" + mode, "内层抛出异常后，外层捕获也不能提交内层已保存的数据");
    }

    [Fact]
    public async Task Transfer_SameTaskTwice_SecondIsRejected()
    {
        var scene = await SceneAsync([UserNode(1, "all")], extraUsers: 2);
        var started = await scene.SubmitAsync();
        var taskId = await TaskIdAsync(scene.Users[0], started.InstanceId);

        using var first = await scene.Users[0].SendAsync(HttpMethod.Post, $"{Approval}/tasks/{taskId}/transfer", new { toUserId = scene.Extra[0].UserId }, TestContext.Current.CancellationToken);
        using var second = await scene.Users[0].SendAsync(HttpMethod.Post, $"{Approval}/tasks/{taskId}/transfer", new { toUserId = scene.Extra[1].UserId }, TestContext.Current.CancellationToken);

        first.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        second.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await TodoAsync(scene.Extra[1])).ShouldNotContain(started.InstanceId);
    }

    [Fact]
    public async Task Transfer_Concurrently_ProducesOnlyOneValidTask()
    {
        for (var round = 0; round < 5; round++)
        {
            var scene = await SceneAsync([UserNode(1, "all")], extraUsers: 2);
            var started = await scene.SubmitAsync();
            var taskId = await TaskIdAsync(scene.Users[0], started.InstanceId);
            var cancellationToken = TestContext.Current.CancellationToken;

            var results = await Task.WhenAll(
                scene.Users[0].SendAsync(HttpMethod.Post, $"{Approval}/tasks/{taskId}/transfer", new { toUserId = scene.Extra[0].UserId }, cancellationToken),
                scene.Users[0].SendAsync(HttpMethod.Post, $"{Approval}/tasks/{taskId}/transfer", new { toUserId = scene.Extra[1].UserId }, cancellationToken));

            results.Count(response => response.StatusCode == HttpStatusCode.NoContent).ShouldBe(1, $"第 {round} 轮：恰有一次转交成功");
            var holders = (await TodoAsync(scene.Extra[0])).Count(id => id == started.InstanceId) + (await TodoAsync(scene.Extra[1])).Count(id => id == started.InstanceId);
            holders.ShouldBe(1, $"第 {round} 轮：同一待办只能转给一个人");
        }
    }

    [Fact]
    public async Task ApproveAndTransfer_Concurrently_ProducesOneOutcome()
    {
        for (var round = 0; round < 5; round++)
        {
            var scene = await SceneAsync([UserNode(1, "all")], extraUsers: 1);
            var started = await scene.SubmitAsync();
            var taskId = await TaskIdAsync(scene.Users[0], started.InstanceId);
            var cancellationToken = TestContext.Current.CancellationToken;

            var approve = scene.Users[0].SendAsync(HttpMethod.Post, $"{Approval}/tasks/{taskId}/approve", new { }, cancellationToken);
            var transfer = scene.Users[0].SendAsync(HttpMethod.Post, $"{Approval}/tasks/{taskId}/transfer", new { toUserId = scene.Extra[0].UserId }, cancellationToken);
            var results = await Task.WhenAll(approve, transfer);

            results.Count(response => response.StatusCode == HttpStatusCode.NoContent).ShouldBe(1, $"第 {round} 轮：同意与转交只能成功一个");
            var status = await StatusAsync(scene.Initiator, started.InstanceId);
            var transferredHolds = (await TodoAsync(scene.Extra[0])).Contains(started.InstanceId);
            (status == "approved" ? !transferredHolds : transferredHolds && status == "pending").ShouldBeTrue($"第 {round} 轮：状态 {status} 与转交待办不一致");
        }
    }

    [Fact]
    public async Task Transfer_ToUnknownUser_IsRejected()
    {
        var scene = await SceneAsync([UserNode(1, "all")]);
        var started = await scene.SubmitAsync();

        using var transfer = await scene.Users[0].SendAsync(
            HttpMethod.Post, $"{Approval}/tasks/{await TaskIdAsync(scene.Users[0], started.InstanceId)}/transfer", new { toUserId = Guid.CreateVersion7() }, TestContext.Current.CancellationToken);
        transfer.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task SuperiorNode_WhenInitiatorHasNoDepartment_SuspendsWithReason()
    {
        var scene = await SceneAsync([new { kind = "superior", level = 1 }], users: 0);

        var started = await scene.SubmitAsync();

        started.Status.ShouldBe("suspended");
        var instance = await scene.Initiator.GetAsync<JsonElement>($"{Approval}/instances/{started.InstanceId}", TestContext.Current.CancellationToken);
        instance.GetProperty("suspendReason").GetProperty("key").GetString().ShouldBe("initiator_no_department");
    }

    [Fact]
    public async Task SuspendedFlow_IsListedForAdmin_AndReturningItAllowsResubmission()
    {
        var scene = await SceneAsync([new { kind = "superior", level = 1 }], users: 0);
        var started = await scene.SubmitAsync();
        started.Status.ShouldBe("suspended");

        var suspended = await scene.Initiator.GetAsync<JsonElement>($"{Approval}/instances/suspended", TestContext.Current.CancellationToken);
        suspended.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid()).ShouldContain(started.InstanceId);

        using var returned = await scene.Initiator.SendAsync(HttpMethod.Post, $"{Approval}/instances/{started.InstanceId}/return", null, TestContext.Current.CancellationToken);
        returned.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await StatusAsync(scene.Initiator, started.InstanceId)).ShouldBe("returned");

        var again = await scene.Initiator.GetAsync<JsonElement>($"{Approval}/instances/suspended", TestContext.Current.CancellationToken);
        again.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid()).ShouldNotContain(started.InstanceId);

        // 已结束的流程不能再次打回；发起人可以重新提交（再次挂起是新的实例）
        using var twice = await scene.Initiator.SendAsync(HttpMethod.Post, $"{Approval}/instances/{started.InstanceId}/return", null, TestContext.Current.CancellationToken);
        twice.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await scene.SubmitAsync()).InstanceId.ShouldNotBe(started.InstanceId);
    }

    [Fact]
    public async Task Return_OnFlowThatIsNotSuspended_IsRejected()
    {
        var scene = await SceneAsync([UserNode(1, "all")]);
        var started = await scene.SubmitAsync();

        using var response = await scene.Initiator.SendAsync(HttpMethod.Post, $"{Approval}/instances/{started.InstanceId}/return", null, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task SuspensionAtALaterNode_KeepsEarlierApprovals_AndIsNotWithdrawable()
    {
        var scene = await SceneAsync([UserNode(1, "all"), new { kind = "superior", level = 1 }]);
        var started = await scene.SubmitAsync();
        started.Status.ShouldBe("pending");

        await ActAsync(scene.Users[0], started.InstanceId, "approve", HttpStatusCode.NoContent);

        (await StatusAsync(scene.Initiator, started.InstanceId)).ShouldBe("suspended");
        await WithdrawAsync(scene.Initiator, started.InstanceId, HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task UnrelatedUser_CannotSeeInstance()
    {
        var scene = await SceneAsync([UserNode(1, "all")], extraUsers: 1);
        var started = await scene.SubmitAsync();

        // 测试宿主默认放行一切功能权限；这里要真实计算：没有任何角色的用户没有 kernel.approval.view
        using var unrelated = fixture.CreateClient(scene.Initiator.TenantId, scene.Extra[0].UserId, enforcePermissions: true);
        using var response = await unrelated.SendAsync(HttpMethod.Get, $"{Approval}/instances/{started.InstanceId}", null, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private static async Task<string> ItemNameAsync(Scene scene) =>
        (await scene.Initiator.GetAsync<ProbeItemDto>($"/api/probe/items/{scene.RecordId}", TestContext.Current.CancellationToken)).Name;

    private static object UserNode(int users, string signMode) => new { kind = "user", signMode, userIds = new int[users] };

    private async Task<Scene> SceneAsync(object[] nodes, int users = -1, int extraUsers = 0, string? itemName = null)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var tenantId = Guid.CreateVersion7();
        var admin = fixture.CreateClient(tenantId);

        var needed = nodes.Select(node => node is { } n && n.GetType().GetProperty("userIds")?.GetValue(n) is int[] ids ? ids.Length : 0).Sum();
        var userCount = users >= 0 ? users : needed;
        var created = new List<TenantClient>();
        for (var i = 0; i < userCount + extraUsers; i++)
        {
            created.Add(await CreateUserClientAsync(admin, tenantId, cancellationToken));
        }

        var approvers = created.Take(userCount).ToList();
        var cursor = 0;
        var wired = nodes.Select(node =>
        {
            if (node.GetType().GetProperty("userIds")?.GetValue(node) is not int[] ids)
            {
                return node;
            }

            var members = approvers.Skip(cursor).Take(ids.Length).Select(client => client.UserId).ToArray();
            cursor += ids.Length;
            return new { kind = "user", signMode = node.GetType().GetProperty("signMode")!.GetValue(node), userIds = members };
        }).ToArray();

        using var save = await admin.SendAsync(HttpMethod.Put, $"{Approval}/flows/{ProbeModule.ItemObjectCode}", new { isEnabled = true, nodes = wired }, cancellationToken);
        save.StatusCode.ShouldBe(HttpStatusCode.OK, await save.Content.ReadAsStringAsync(cancellationToken));

        var initiator = fixture.CreateClient(tenantId);
        var item = await initiator.PostAsync<ProbeItemDto>("/api/probe/items", new ProbeItemRequest(itemName ?? "A-" + Guid.CreateVersion7().ToString("N")[^10..]), cancellationToken);
        return new Scene(initiator, item.Id, approvers, [.. created.Skip(userCount)]);
    }

    private async Task<TenantClient> CreateUserClientAsync(TenantClient admin, Guid tenantId, CancellationToken cancellationToken)
    {
        var account = "U-" + Guid.CreateVersion7().ToString("N")[^20..];
        var phone = "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var user = await admin.PostAsync<JsonElement>("/api/basedata/users", new { values = new { account, name = "审批人", phone } }, cancellationToken);
        return fixture.CreateClient(tenantId, user.GetProperty("id").GetGuid());
    }

    private static async Task<List<Guid>> InstanceIdsAsync(TenantClient client, string path)
    {
        var list = await client.GetAsync<JsonElement>(path, TestContext.Current.CancellationToken);
        return [.. list.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("instanceId").GetGuid())];
    }

    private static Task<List<Guid>> TodoAsync(TenantClient client) => InstanceIdsAsync(client, $"{Approval}/tasks/todo");

    private static Task<List<Guid>> DoneAsync(TenantClient client) => InstanceIdsAsync(client, $"{Approval}/tasks/done");

    private static async Task<string> StatusAsync(TenantClient initiator, Guid instanceId) =>
        (await initiator.GetAsync<JsonElement>($"{Approval}/instances/{instanceId}", TestContext.Current.CancellationToken)).GetProperty("status").GetString()!;

    private static async Task<Guid> TaskIdAsync(TenantClient approver, Guid instanceId)
    {
        var list = await approver.GetAsync<JsonElement>($"{Approval}/tasks/todo", TestContext.Current.CancellationToken);
        return list.GetProperty("items").EnumerateArray().First(item => item.GetProperty("instanceId").GetGuid() == instanceId).GetProperty("id").GetGuid();
    }

    private static async Task ActAsync(TenantClient approver, Guid instanceId, string action, HttpStatusCode expected)
    {
        // 待办不存在（已作废）时用随机 ID：服务端同样返回不是本人的待办
        var todo = await approver.GetAsync<JsonElement>($"{Approval}/tasks/todo", TestContext.Current.CancellationToken);
        var match = todo.GetProperty("items").EnumerateArray().FirstOrDefault(item => item.GetProperty("instanceId").GetGuid() == instanceId);
        var taskId = match.ValueKind == JsonValueKind.Undefined ? Guid.CreateVersion7() : match.GetProperty("id").GetGuid();

        using var response = await approver.SendAsync(HttpMethod.Post, $"{Approval}/tasks/{taskId}/{action}", new { comment = "ok" }, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        if (match.ValueKind == JsonValueKind.Undefined && expected == HttpStatusCode.Forbidden)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound, body);
            return;
        }

        response.StatusCode.ShouldBe(expected, body);
    }

    private static async Task WithdrawAsync(TenantClient initiator, Guid instanceId, HttpStatusCode expected)
    {
        using var response = await initiator.SendAsync(HttpMethod.Post, $"{Approval}/instances/{instanceId}/withdraw", null, TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    private sealed record Scene(TenantClient Initiator, Guid RecordId, IReadOnlyList<TenantClient> Users, IReadOnlyList<TenantClient> Extra)
    {
        public async Task<Submitted> SubmitAsync()
        {
            var result = await Initiator.PostAsync<JsonElement>($"/api/probe/items/{RecordId}/submit-approval", new { }, TestContext.Current.CancellationToken);
            return new Submitted(result.GetProperty("instanceId").GetGuid(), result.GetProperty("status").GetString()!);
        }
    }

    private sealed record Submitted(Guid InstanceId, string Status);
}
