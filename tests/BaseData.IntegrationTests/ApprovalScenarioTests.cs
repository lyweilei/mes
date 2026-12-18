using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>
/// 审批流场景测试（QA-201）：用真实的部门 / 负责人 / 用户 / 角色（基础资料）和 BOM 这一真实审批对象，
/// 端到端验证上级逐级查找、部门负责人、会签 / 或签、驳回 / 撤回 / 转交、异常挂起与打回重审。
/// 节点推进、并发与回调事务等不依赖组织架构的用例见 <c>TenantIsolation.Tests/ApprovalFlowTests</c>；
/// 解析规则的边界（环、跳过发起人等）见 <c>Platform.Kernel.Approval.UnitTests/ApproverResolverTests</c>。
/// </summary>
public class ApprovalScenarioTests(BaseDataHostFixture fixture)
{
    private const string Boms = "/api/basedata/boms";
    private const string Materials = "/api/basedata/materials";
    private const string Departments = "/api/basedata/departments";
    private const string Users = "/api/basedata/users";
    private const string Roles = "/api/kernel/roles";
    private const string Approval = "/api/kernel/approval";
    private const string BomObject = "basedata.bom";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    // —— 上级逐级查找 ——

    [Fact]
    public async Task Superior_Level1_GoesToTheLeaderOfTheInitiatorDepartment()
    {
        var org = await OrgAsync();
        await SaveFlowAsync(org, Superior(1));

        var submitted = await org.SubmitAsync(org.Initiator);

        submitted.Status.ShouldBe("pending");
        (await TodoAsync(org.WorkshopLeader)).ShouldContain(submitted.InstanceId);
        (await TodoAsync(org.FactoryLeader)).ShouldNotContain(submitted.InstanceId, "一级上级只找本部门负责人");
        await ActAsync(org.WorkshopLeader, submitted.InstanceId, "approve");
        (await BomStatusAsync(org, submitted)).ShouldBe("active");
    }

    [Fact]
    public async Task Superior_Level2_GoesOneDepartmentUp_AndLevel3TwoUp()
    {
        var org = await OrgAsync();
        await SaveFlowAsync(org, Superior(2));
        var second = await org.SubmitAsync(org.Initiator);
        (await TodoAsync(org.FactoryLeader)).ShouldContain(second.InstanceId);
        (await TodoAsync(org.WorkshopLeader)).ShouldNotContain(second.InstanceId, "二级上级是第 2 位，不含第 1 位");

        await SaveFlowAsync(org, Superior(3));
        var third = await org.SubmitAsync(org.Initiator);
        (await TodoAsync(org.CompanyLeader)).ShouldContain(third.InstanceId);
    }

    [Fact]
    public async Task SuperiorChain_TwoNodes_AreApprovedLevelByLevel()
    {
        var org = await OrgAsync();
        await SaveFlowAsync(org, Superior(1), Superior(2));
        var submitted = await org.SubmitAsync(org.Initiator);

        (await TodoAsync(org.FactoryLeader)).ShouldNotContain(submitted.InstanceId, "第二个节点要等第一个节点通过");
        await ActAsync(org.WorkshopLeader, submitted.InstanceId, "approve");
        (await BomStatusAsync(org, submitted)).ShouldBe("in_review");
        (await TodoAsync(org.FactoryLeader)).ShouldContain(submitted.InstanceId);

        await ActAsync(org.FactoryLeader, submitted.InstanceId, "approve");
        (await BomStatusAsync(org, submitted)).ShouldBe("active");
    }

    [Fact]
    public async Task Superior_WhenTheInitiatorIsTheLeader_SkipsToTheParentDepartment()
    {
        var org = await OrgAsync();
        await SaveFlowAsync(org, Superior(1));

        // 车间负责人自己发起：不能自己审自己，向上找到分厂负责人
        var submitted = await org.SubmitAsync(org.WorkshopLeader);

        submitted.Status.ShouldBe("pending");
        (await TodoAsync(org.WorkshopLeader)).ShouldNotContain(submitted.InstanceId);
        (await TodoAsync(org.FactoryLeader)).ShouldContain(submitted.InstanceId);
    }

    [Fact]
    public async Task Superior_BeyondTheTopDepartment_SuspendsWithReason()
    {
        var org = await OrgAsync();
        await SaveFlowAsync(org, Superior(4));

        var submitted = await org.SubmitAsync(org.Initiator);

        submitted.Status.ShouldBe("suspended");
        var instance = await GetInstanceAsync(org.Initiator, submitted.InstanceId);
        instance["suspendReason"]!["key"]!.GetValue<string>().ShouldBe("top_reached");
        (await BomStatusAsync(org, submitted)).ShouldBe("in_review", "挂起期间单据保持审核中");
    }

    [Fact]
    public async Task Superior_PassingDepartmentWithoutLeader_SuspendsAndNamesTheDepartment()
    {
        var org = await OrgAsync(workshopHasLeader: false);
        await SaveFlowAsync(org, Superior(1));

        var submitted = await org.SubmitAsync(org.Initiator);

        submitted.Status.ShouldBe("suspended");
        var reason = (await GetInstanceAsync(org.Initiator, submitted.InstanceId))["suspendReason"]!;
        reason["key"]!.GetValue<string>().ShouldBe("department_no_leader");
        reason["args"]!["department"]!.GetValue<string>().ShouldBe("车间");
    }

    [Fact]
    public async Task Superior_DisabledLeader_Suspends()
    {
        var org = await OrgAsync();
        await SaveFlowAsync(org, Superior(1));
        await DisableUserAsync(org.Admin, org.WorkshopLeaderId);

        var submitted = await org.SubmitAsync(org.Initiator);

        submitted.Status.ShouldBe("suspended");
        (await GetInstanceAsync(org.Initiator, submitted.InstanceId))["suspendReason"]!["key"]!.GetValue<string>().ShouldBe("leader_disabled");
    }

    // —— 部门负责人 ——

    [Fact]
    public async Task DepartmentLeader_WithoutSpecifiedDepartment_UsesTheInitiatorDepartment()
    {
        var org = await OrgAsync();
        await SaveFlowAsync(org, DepartmentLeader(null));

        var submitted = await org.SubmitAsync(org.Initiator);

        (await TodoAsync(org.WorkshopLeader)).ShouldContain(submitted.InstanceId);
        (await TodoAsync(org.CompanyLeader)).ShouldNotContain(submitted.InstanceId);
    }

    [Fact]
    public async Task DepartmentLeader_WithSpecifiedDepartment_IgnoresTheInitiatorDepartment()
    {
        var org = await OrgAsync();
        await SaveFlowAsync(org, DepartmentLeader(org.CompanyId));

        var submitted = await org.SubmitAsync(org.Initiator);

        (await TodoAsync(org.CompanyLeader)).ShouldContain(submitted.InstanceId);
        (await TodoAsync(org.WorkshopLeader)).ShouldNotContain(submitted.InstanceId);
    }

    [Fact]
    public async Task DepartmentLeader_OfASpecifiedDepartmentWithoutLeader_Suspends()
    {
        var org = await OrgAsync();
        var empty = await CreateDepartmentAsync(org.Admin, "EMPTY", "空部门", parentId: null, leaderUserId: null);
        await SaveFlowAsync(org, DepartmentLeader(empty));

        var submitted = await org.SubmitAsync(org.Initiator);

        submitted.Status.ShouldBe("suspended");
        (await GetInstanceAsync(org.Initiator, submitted.InstanceId))["suspendReason"]!["key"]!.GetValue<string>().ShouldBe("department_no_leader");
    }

    // —— 多部门发起 ——

    [Fact]
    public async Task InitiatorInTwoDepartments_MustChoose_AndTheChosenDepartmentDecidesTheApprover()
    {
        var org = await OrgAsync();
        var sales = await CreateLeaderDepartmentAsync(org, "SALES", "销售部");
        var multi = await CreateUserAsync(org, "multi", org.WorkshopId, sales.DepartmentId);
        await SaveFlowAsync(org, Superior(1));
        var bom = await org.NewBomAsync();

        using var missing = await multi.Client.PostAsJsonAsync($"{Boms}/{bom}/submit", new { }, CancellationToken);
        await ReadProblemAsync(missing, HttpStatusCode.UnprocessableEntity, "kernel.approval.department_required");

        using var foreign = await multi.Client.PostAsJsonAsync($"{Boms}/{bom}/submit", new { departmentId = org.CompanyId }, CancellationToken);
        await ReadProblemAsync(foreign, HttpStatusCode.UnprocessableEntity, "kernel.approval.department_invalid");
        (await BomStatusAsync(org, bom)).ShouldBe("draft", "选部门失败时单据不能进入审核中");

        using var chosen = await multi.Client.PostAsJsonAsync($"{Boms}/{bom}/submit", new { departmentId = sales.DepartmentId }, CancellationToken);
        var submitted = await ReadSubmittedAsync(chosen);
        (await TodoAsync(sales.Leader)).ShouldContain(submitted.InstanceId);
        (await TodoAsync(org.WorkshopLeader)).ShouldNotContain(submitted.InstanceId);
    }

    [Fact]
    public async Task InitiatorInTwoDepartments_ForAFlowWithoutDepartmentNodes_NeedsNoChoice()
    {
        var org = await OrgAsync();
        var sales = await CreateLeaderDepartmentAsync(org, "SALES", "销售部");
        var multi = await CreateUserAsync(org, "multi", org.WorkshopId, sales.DepartmentId);
        await SaveFlowAsync(org, UserNode("all", org.Approver.UserId));
        var bom = await org.NewBomAsync();

        using var response = await multi.Client.PostAsJsonAsync($"{Boms}/{bom}/submit", new { }, CancellationToken);

        (await ReadSubmittedAsync(response)).Status.ShouldBe("pending");
    }

    // —— 角色节点 ——

    [Fact]
    public async Task RoleNode_EveryEnabledMemberGetsATask_AndAnySignLetsOneDecide()
    {
        var org = await OrgAsync();
        var roleId = await CreateRoleAsync(org.Admin, "qa-approvers");
        var first = await CreateUserAsync(org, "role-1", org.WorkshopId);
        var second = await CreateUserAsync(org, "role-2", org.WorkshopId);
        var off = await CreateUserAsync(org, "role-3", org.WorkshopId);
        await AssignRoleAsync(org.Admin, roleId, first.UserId, second.UserId, off.UserId);
        await DisableUserAsync(org.Admin, off.UserId);
        await SaveFlowAsync(org, new { kind = "role", signMode = "any", roleId });

        var submitted = await org.SubmitAsync(org.Initiator);

        (await TodoAsync(first.Client)).ShouldContain(submitted.InstanceId);
        (await TodoAsync(second.Client)).ShouldContain(submitted.InstanceId);
        (await TodoAsync(off.Client)).ShouldNotContain(submitted.InstanceId, "已停用的成员不产生待办");
        await ActAsync(second.Client, submitted.InstanceId, "approve");
        (await BomStatusAsync(org, submitted)).ShouldBe("active");
        (await TodoAsync(first.Client)).ShouldNotContain(submitted.InstanceId, "或签通过后其余待办作废");
    }

    [Fact]
    public async Task RoleNode_WithoutAnyEnabledMember_Suspends()
    {
        var org = await OrgAsync();
        var roleId = await CreateRoleAsync(org.Admin, "empty-role");
        await SaveFlowAsync(org, new { kind = "role", signMode = "all", roleId });

        var submitted = await org.SubmitAsync(org.Initiator);

        submitted.Status.ShouldBe("suspended");
        (await GetInstanceAsync(org.Initiator, submitted.InstanceId))["suspendReason"]!["key"]!.GetValue<string>().ShouldBe("role_empty");
    }

    // —— 会签 / 或签（真实用户） ——

    [Fact]
    public async Task Countersign_ThenAnySign_AcrossTwoNodes()
    {
        var org = await OrgAsync();
        var (a, b, c, d) = (org.Approver, await CreateUserAsync(org, "cs-b", org.WorkshopId), await CreateUserAsync(org, "any-c", org.WorkshopId), await CreateUserAsync(org, "any-d", org.WorkshopId));
        await SaveFlowAsync(org, UserNode("all", a.UserId, b.UserId), UserNode("any", c.UserId, d.UserId));
        var submitted = await org.SubmitAsync(org.Initiator);

        await ActAsync(a.Client, submitted.InstanceId, "approve");
        (await TodoAsync(c.Client)).ShouldNotContain(submitted.InstanceId, "会签未齐不进入下一节点");
        await ActAsync(b.Client, submitted.InstanceId, "approve");
        (await TodoAsync(c.Client)).ShouldContain(submitted.InstanceId);
        (await TodoAsync(d.Client)).ShouldContain(submitted.InstanceId);

        await ActAsync(d.Client, submitted.InstanceId, "approve");
        (await BomStatusAsync(org, submitted)).ShouldBe("active");
        (await TodoAsync(c.Client)).ShouldNotContain(submitted.InstanceId);
    }

    [Fact]
    public async Task Countersign_OneRejection_ReturnsTheBomToDraft_AndTheOtherApproversLoseTheirTasks()
    {
        var org = await OrgAsync();
        var other = await CreateUserAsync(org, "cs-other", org.WorkshopId);
        await SaveFlowAsync(org, UserNode("all", org.Approver.UserId, other.UserId));
        var submitted = await org.SubmitAsync(org.Initiator);

        await ActAsync(org.Approver.Client, submitted.InstanceId, "approve");
        await ActAsync(other.Client, submitted.InstanceId, "reject");

        (await BomStatusAsync(org, submitted)).ShouldBe("draft");
        (await InstanceStatusAsync(org.Initiator, submitted.InstanceId)).ShouldBe("rejected");
        (await TodoAsync(other.Client)).ShouldNotContain(submitted.InstanceId);
    }

    // —— 驳回、撤回、转交 ——

    [Fact]
    public async Task Reject_AtASecondNode_RestartsFromTheFirstNodeOnResubmission()
    {
        var org = await OrgAsync();
        var second = await CreateUserAsync(org, "second", org.WorkshopId);
        await SaveFlowAsync(org, UserNode("all", org.Approver.UserId), UserNode("all", second.UserId));
        var first = await org.SubmitAsync(org.Initiator);
        await ActAsync(org.Approver.Client, first.InstanceId, "approve");
        await ActAsync(second.Client, first.InstanceId, "reject");
        (await BomStatusAsync(org, first)).ShouldBe("draft");

        var again = await org.SubmitAsync(org.Initiator, first.BomId);

        again.InstanceId.ShouldNotBe(first.InstanceId);
        (await TodoAsync(org.Approver.Client)).ShouldContain(again.InstanceId, "重新提交要从第一个节点重新审");
        (await TodoAsync(second.Client)).ShouldNotContain(again.InstanceId);
    }

    [Fact]
    public async Task Withdraw_IsOnlyForTheInitiator_AndOnlyBeforeTheFirstNodeActs()
    {
        var org = await OrgAsync();
        await SaveFlowAsync(org, UserNode("all", org.Approver.UserId));
        var submitted = await org.SubmitAsync(org.Initiator);

        using var byApprover = await org.Approver.Client.PostAsync($"{Approval}/instances/{submitted.InstanceId}/withdraw", null, CancellationToken);
        byApprover.StatusCode.ShouldNotBe(HttpStatusCode.NoContent, "审批人不能撤回别人发起的流程");
        (await InstanceStatusAsync(org.Initiator, submitted.InstanceId)).ShouldBe("pending");

        using var byInitiator = await org.Initiator.PostAsync($"{Approval}/instances/{submitted.InstanceId}/withdraw", null, CancellationToken);
        byInitiator.StatusCode.ShouldBe(HttpStatusCode.NoContent, await byInitiator.Content.ReadAsStringAsync(CancellationToken));
        (await BomStatusAsync(org, submitted)).ShouldBe("draft");
        (await TodoAsync(org.Approver.Client)).ShouldNotContain(submitted.InstanceId);
    }

    [Fact]
    public async Task Withdraw_AfterTheFirstNodeApproved_IsRefused_AndTheBomStaysInReview()
    {
        var org = await OrgAsync();
        var second = await CreateUserAsync(org, "second", org.WorkshopId);
        await SaveFlowAsync(org, UserNode("all", org.Approver.UserId), UserNode("all", second.UserId));
        var submitted = await org.SubmitAsync(org.Initiator);
        await ActAsync(org.Approver.Client, submitted.InstanceId, "approve");

        using var response = await org.Initiator.PostAsync($"{Approval}/instances/{submitted.InstanceId}/withdraw", null, CancellationToken);

        await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity, "kernel.approval.cannot_withdraw");
        (await BomStatusAsync(org, submitted)).ShouldBe("in_review");
    }

    [Fact]
    public async Task Transfer_ToColleagueOnTheNode_DisabledUserOrSelf_IsRefused_ButToAnotherEnabledUserWorks()
    {
        var org = await OrgAsync();
        var countersigner = await CreateUserAsync(org, "cs", org.WorkshopId);
        var outsider = await CreateUserAsync(org, "outsider", org.WorkshopId);
        var disabled = await CreateUserAsync(org, "disabled", org.WorkshopId);
        await DisableUserAsync(org.Admin, disabled.UserId);
        await SaveFlowAsync(org, UserNode("all", org.Approver.UserId, countersigner.UserId));
        var submitted = await org.SubmitAsync(org.Initiator);
        var taskId = await TaskIdAsync(org.Approver.Client, submitted.InstanceId);

        using var toColleague = await org.Approver.Client.PostAsJsonAsync($"{Approval}/tasks/{taskId}/transfer", new { toUserId = countersigner.UserId }, CancellationToken);
        await ReadProblemAsync(toColleague, HttpStatusCode.UnprocessableEntity, "kernel.approval.transfer_target_invalid");
        using var toDisabled = await org.Approver.Client.PostAsJsonAsync($"{Approval}/tasks/{taskId}/transfer", new { toUserId = disabled.UserId }, CancellationToken);
        await ReadProblemAsync(toDisabled, HttpStatusCode.UnprocessableEntity, "kernel.approval.transfer_target_invalid");
        using var toSelf = await org.Approver.Client.PostAsJsonAsync($"{Approval}/tasks/{taskId}/transfer", new { toUserId = org.Approver.UserId }, CancellationToken);
        await ReadProblemAsync(toSelf, HttpStatusCode.UnprocessableEntity, "kernel.approval.transfer_target_invalid");

        using var ok = await org.Approver.Client.PostAsJsonAsync($"{Approval}/tasks/{taskId}/transfer", new { toUserId = outsider.UserId }, CancellationToken);
        ok.StatusCode.ShouldBe(HttpStatusCode.NoContent, await ok.Content.ReadAsStringAsync(CancellationToken));
        (await TodoAsync(outsider.Client)).ShouldContain(submitted.InstanceId);

        // 转交后会签仍要凑齐：转入的人 + 另一位会签人
        await ActAsync(outsider.Client, submitted.InstanceId, "approve");
        (await BomStatusAsync(org, submitted)).ShouldBe("in_review");
        await ActAsync(countersigner.Client, submitted.InstanceId, "approve");
        (await BomStatusAsync(org, submitted)).ShouldBe("active");
    }

    [Fact]
    public async Task OnlyTheCurrentApprover_CanActOnATask()
    {
        var org = await OrgAsync();
        await SaveFlowAsync(org, UserNode("all", org.Approver.UserId));
        var submitted = await org.SubmitAsync(org.Initiator);
        var taskId = await TaskIdAsync(org.Approver.Client, submitted.InstanceId);

        foreach (var action in new[] { "approve", "reject" })
        {
            using var response = await org.Initiator.PostAsJsonAsync($"{Approval}/tasks/{taskId}/{action}", new { }, CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"发起人不能{action}自己的单据");
        }

        await ActAsync(org.Approver.Client, submitted.InstanceId, "approve");
        using var again = await org.Approver.Client.PostAsJsonAsync($"{Approval}/tasks/{taskId}/approve", new { }, CancellationToken);
        again.StatusCode.ShouldNotBe(HttpStatusCode.NoContent, "已办理的待办不能重复办理");
    }

    // —— 异常挂起与打回重审 ——

    [Fact]
    public async Task SuspendedAtALaterNode_AdminReturns_TheBomGoesBackToDraft_AndResubmissionStartsFromTheFirstNode()
    {
        var org = await OrgAsync();
        await SaveFlowAsync(org, UserNode("all", org.Approver.UserId), Superior(1));
        var submitted = await org.SubmitAsync(org.Initiator);
        // 第一个节点办理之前车间负责人被停用：第二个节点解析不到审批人 → 挂起，已有的同意保留在记录里
        await DisableUserAsync(org.Admin, org.WorkshopLeaderId);
        await ActAsync(org.Approver.Client, submitted.InstanceId, "approve");

        (await InstanceStatusAsync(org.Initiator, submitted.InstanceId)).ShouldBe("suspended");
        (await BomStatusAsync(org, submitted)).ShouldBe("in_review");
        (await SuspendedIdsAsync(org.Admin)).ShouldContain(submitted.InstanceId);

        using var returned = await org.Admin.PostAsync($"{Approval}/instances/{submitted.InstanceId}/return", null, CancellationToken);
        returned.StatusCode.ShouldBe(HttpStatusCode.NoContent, await returned.Content.ReadAsStringAsync(CancellationToken));
        (await InstanceStatusAsync(org.Initiator, submitted.InstanceId)).ShouldBe("returned");
        (await BomStatusAsync(org, submitted)).ShouldBe("draft", "打回发起人后单据回到草稿");
        (await SuspendedIdsAsync(org.Admin)).ShouldNotContain(submitted.InstanceId);

        // 管理员修好问题（启用负责人）后发起人重新提交：产生新实例，且从头审核
        await EnableUserAsync(org.Admin, org.WorkshopLeaderId);
        var again = await org.SubmitAsync(org.Initiator, submitted.BomId);
        again.InstanceId.ShouldNotBe(submitted.InstanceId);
        again.Status.ShouldBe("pending");
        (await TodoAsync(org.Approver.Client)).ShouldContain(again.InstanceId, "重审从第一个节点开始，之前的同意不沿用");
        (await TodoAsync(org.WorkshopLeader)).ShouldNotContain(again.InstanceId);
    }

    [Fact]
    public async Task SuspendedAtSubmission_ReturnedByAdmin_RestoresDraft_AndFixingTheOrgAllowsResubmission()
    {
        var org = await OrgAsync(workshopHasLeader: false);
        await SaveFlowAsync(org, Superior(1));
        var submitted = await org.SubmitAsync(org.Initiator);
        submitted.Status.ShouldBe("suspended");

        using var returned = await org.Admin.PostAsync($"{Approval}/instances/{submitted.InstanceId}/return", null, CancellationToken);
        returned.StatusCode.ShouldBe(HttpStatusCode.NoContent, await returned.Content.ReadAsStringAsync(CancellationToken));
        (await BomStatusAsync(org, submitted)).ShouldBe("draft");

        await SetLeaderAsync(org.Admin, org.WorkshopId, org.WorkshopLeaderId);
        var again = await org.SubmitAsync(org.Initiator, submitted.BomId);

        again.Status.ShouldBe("pending");
        (await TodoAsync(org.WorkshopLeader)).ShouldContain(again.InstanceId);
    }

    [Fact]
    public async Task Suspended_BlocksResubmission_UntilTheAdminReturnsIt()
    {
        var org = await OrgAsync(workshopHasLeader: false);
        await SaveFlowAsync(org, Superior(1));
        var submitted = await org.SubmitAsync(org.Initiator);
        submitted.Status.ShouldBe("suspended");

        // 单据已在审核中，不能再次提交
        using var again = await org.Initiator.PostAsJsonAsync($"{Boms}/{submitted.BomId}/submit", new { }, CancellationToken);

        again.IsSuccessStatusCode.ShouldBeFalse();
        (await BomStatusAsync(org, submitted)).ShouldBe("in_review");
    }

    [Fact]
    public async Task Withdraw_OfASuspendedFirstNode_IsAllowedForTheInitiator()
    {
        var org = await OrgAsync(workshopHasLeader: false);
        await SaveFlowAsync(org, Superior(1));
        var submitted = await org.SubmitAsync(org.Initiator);
        submitted.Status.ShouldBe("suspended");

        using var response = await org.Initiator.PostAsync($"{Approval}/instances/{submitted.InstanceId}/withdraw", null, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync(CancellationToken));
        (await BomStatusAsync(org, submitted)).ShouldBe("draft");
    }

    [Fact]
    public async Task ReturnAndSuspendedList_NeedTheManagePermission()
    {
        var org = await OrgAsync(workshopHasLeader: false);
        await SaveFlowAsync(org, Superior(1));
        var submitted = await org.SubmitAsync(org.Initiator);
        using var plain = fixture.CreateClient(org.TenantId, org.InitiatorId, enforcePermissions: true);

        using var list = await plain.GetAsync($"{Approval}/instances/suspended", CancellationToken);
        using var returned = await plain.PostAsync($"{Approval}/instances/{submitted.InstanceId}/return", null, CancellationToken);

        list.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        returned.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await InstanceStatusAsync(org.Initiator, submitted.InstanceId)).ShouldBe("suspended");
    }

    [Fact]
    public async Task EditingTheFlow_DoesNotChangeInstancesAlreadyInProgress()
    {
        var org = await OrgAsync();
        var other = await CreateUserAsync(org, "other-approver", org.WorkshopId);
        await SaveFlowAsync(org, UserNode("all", org.Approver.UserId));
        var submitted = await org.SubmitAsync(org.Initiator);

        await SaveFlowAsync(org, UserNode("all", other.UserId), UserNode("all", other.UserId));

        // 在途流程仍按提交时的快照：只有 1 个节点、由原审批人办理
        await ActAsync(org.Approver.Client, submitted.InstanceId, "approve");
        (await BomStatusAsync(org, submitted)).ShouldBe("active");
        (await TodoAsync(other.Client)).ShouldNotContain(submitted.InstanceId);
    }

    [Fact]
    public async Task DisabledFlow_SubmitsDirectly_AndDoesNotCreateAnInstance()
    {
        var org = await OrgAsync();
        await SaveFlowAsync(org, [UserNode("all", org.Approver.UserId)], enabled: false);
        var bom = await org.NewBomAsync();

        using var response = await org.Initiator.PostAsJsonAsync($"{Boms}/{bom}/submit", new { }, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        (await BomStatusAsync(org, bom)).ShouldBe("active");
        (await TodoAsync(org.Approver.Client)).ShouldBeEmpty();
    }

    [Fact]
    public async Task SaveFlow_EnabledWithoutNodes_AndWithUnknownRole_AreRejected()
    {
        var org = await OrgAsync();

        using var empty = await org.Admin.PutAsJsonAsync($"{Approval}/flows/{BomObject}", new { isEnabled = true, nodes = Array.Empty<object>() }, CancellationToken);
        await ReadProblemAsync(empty, HttpStatusCode.UnprocessableEntity, "kernel.approval.flow_invalid");

        using var unknownRole = await org.Admin.PutAsJsonAsync($"{Approval}/flows/{BomObject}", new { isEnabled = true, nodes = new[] { new { kind = "role", signMode = "all", roleId = Guid.CreateVersion7() } } }, CancellationToken);
        var problem = await ReadProblemAsync(unknownRole, HttpStatusCode.BadRequest, "common.validation.failed");
        problem["errors"]!.AsArray().Select(error => $"{error!["field"]}:{error["code"]}").ShouldBe(["nodes[0].roleId:validation.reference_invalid"]);
    }

    // —— 场景搭建 ——

    private Task<Org> OrgAsync(bool workshopHasLeader = true) => BuildOrgAsync(workshopHasLeader);

    /// <summary>公司 ← 分厂 ← 车间三级部门，各有一位负责人；发起人在车间；另有一位用于「指定用户」节点的审批人。</summary>
    private async Task<Org> BuildOrgAsync(bool workshopHasLeader)
    {
        var tenantId = Guid.CreateVersion7();
        var admin = fixture.CreateClient(tenantId);
        var companyLeader = await UserIdAsync(admin, "company-leader");
        var factoryLeader = await UserIdAsync(admin, "factory-leader");
        var workshopLeader = await UserIdAsync(admin, "workshop-leader");

        var company = await CreateDepartmentAsync(admin, "COMPANY", "公司", parentId: null, leaderUserId: companyLeader);
        var factory = await CreateDepartmentAsync(admin, "FACTORY", "分厂", parentId: company, leaderUserId: factoryLeader);
        var workshop = await CreateDepartmentAsync(admin, "WORKSHOP", "车间", parentId: factory, leaderUserId: workshopHasLeader ? workshopLeader : null);

        var org = new Org(this, tenantId, admin, company, factory, workshop)
        {
            CompanyLeaderId = companyLeader,
            FactoryLeaderId = factoryLeader,
            WorkshopLeaderId = workshopLeader,
            CompanyLeader = fixture.CreateClient(tenantId, companyLeader),
            FactoryLeader = fixture.CreateClient(tenantId, factoryLeader),
            WorkshopLeader = fixture.CreateClient(tenantId, workshopLeader),
        };
        // 负责人用户本身也属于各自部门，使「负责人自己发起」的场景能取到发起部门
        await PutUserDepartmentsAsync(admin, workshopLeader, workshop);
        await PutUserDepartmentsAsync(admin, factoryLeader, factory);
        await PutUserDepartmentsAsync(admin, companyLeader, company);

        var initiator = await CreateUserAsync(org, "initiator", workshop);
        var approver = await CreateUserAsync(org, "approver", workshop);
        return org with { Initiator = initiator.Client, InitiatorId = initiator.UserId, Approver = approver };
    }

    private static async Task<Guid> UserIdAsync(HttpClient admin, string account)
    {
        var created = await UserTestApi.CreateAsync(admin, account + "-" + Guid.CreateVersion7().ToString("N")[^6..], account, UniquePhone(), CancellationToken);
        return created["id"]!.GetValue<Guid>();
    }

    private async Task<UserHandle> CreateUserAsync(Org org, string account, params Guid[] departmentIds)
    {
        var created = await UserTestApi.CreateAsync(org.Admin, account + "-" + Guid.CreateVersion7().ToString("N")[^6..], account, UniquePhone(), CancellationToken, departmentIds);
        var id = created["id"]!.GetValue<Guid>();
        return new UserHandle(id, fixture.CreateClient(org.TenantId, id));
    }

    private async Task<DepartmentHandle> CreateLeaderDepartmentAsync(Org org, string code, string name)
    {
        var leaderId = await UserIdAsync(org.Admin, code + "-leader");
        var department = await CreateDepartmentAsync(org.Admin, code, name, parentId: null, leaderUserId: leaderId);
        return new DepartmentHandle(department, fixture.CreateClient(org.TenantId, leaderId));
    }

    private static async Task<Guid> CreateDepartmentAsync(HttpClient admin, string code, string name, Guid? parentId, Guid? leaderUserId)
    {
        using var response = await admin.PostAsJsonAsync(Departments, new { values = new { code, name, parentId, leaderUserId } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
    }

    private static async Task SetLeaderAsync(HttpClient admin, Guid departmentId, Guid leaderUserId)
    {
        var record = (await admin.GetFromJsonAsync<JsonObject>($"{Departments}/{departmentId}", CancellationToken))!;
        var values = record["values"]!.AsObject();
        using var response = await admin.PutAsJsonAsync(
            $"{Departments}/{departmentId}",
            new { version = record["version"]!.GetValue<long>(), values = new { code = values["code"]!.GetValue<string>(), name = values["name"]!.GetValue<string>(), parentId = values["parentId"]?.GetValue<Guid?>(), leaderUserId, status = "active" } },
            CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    private static async Task PutUserDepartmentsAsync(HttpClient admin, Guid userId, params Guid[] departmentIds)
    {
        var user = await UserTestApi.GetAsync(admin, userId, CancellationToken);
        using var response = await UserTestApi.PutAsync(admin, user, CancellationToken, values => values["departmentIds"] = new JsonArray([.. departmentIds.Select(id => (JsonNode)JsonValue.Create(id))]));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    private static Task DisableUserAsync(HttpClient admin, Guid userId) => SetUserStatusAsync(admin, userId, "disabled");

    private static Task EnableUserAsync(HttpClient admin, Guid userId) => SetUserStatusAsync(admin, userId, "active");

    private static async Task SetUserStatusAsync(HttpClient admin, Guid userId, string status)
    {
        var user = await UserTestApi.GetAsync(admin, userId, CancellationToken);
        using var response = await UserTestApi.PutAsync(admin, user, CancellationToken, values => values["status"] = status);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    private static async Task<Guid> CreateRoleAsync(HttpClient admin, string name)
    {
        using var response = await admin.PostAsJsonAsync(Roles, new { name }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
    }

    private static async Task AssignRoleAsync(HttpClient admin, Guid roleId, params Guid[] userIds)
    {
        var role = (await admin.GetFromJsonAsync<JsonObject>($"{Roles}/{roleId}", CancellationToken))!;
        using var response = await admin.PutAsJsonAsync($"{Roles}/{roleId}/users", new { userIds, version = role["version"] }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    private static async Task SaveFlowAsync(Org org, params object[] nodes) => await SaveFlowAsync(org, nodes, enabled: true);

    private static async Task SaveFlowAsync(Org org, object[] nodes, bool enabled)
    {
        var current = await org.Admin.GetFromJsonAsync<JsonObject>($"{Approval}/flows/{BomObject}", CancellationToken);
        var body = new JsonObject
        {
            ["isEnabled"] = enabled,
            ["nodes"] = JsonSerializer.SerializeToNode(nodes),
        };
        if (current?["version"]?.GetValue<long?>() is { } version)
        {
            body["version"] = version;
        }

        using var save = await org.Admin.PutAsJsonAsync($"{Approval}/flows/{BomObject}", body, CancellationToken);
        save.StatusCode.ShouldBe(HttpStatusCode.OK, await save.Content.ReadAsStringAsync(CancellationToken));
    }

    private static object Superior(int level) => new { kind = "superior", signMode = "all", level };

    private static object DepartmentLeader(Guid? departmentId) => new { kind = "department_leader", signMode = "all", departmentId };

    private static object UserNode(string signMode, params Guid[] userIds) => new { kind = "user", signMode, userIds };

    // —— 查询与办理 ——

    private static async Task<List<Guid>> TodoAsync(HttpClient client)
    {
        var list = await client.GetFromJsonAsync<JsonObject>($"{Approval}/tasks/todo?limit=100", CancellationToken);
        return [.. list!["items"]!.AsArray().Select(item => item!["instanceId"]!.GetValue<Guid>())];
    }

    private static Task<List<Guid>> TodoAsync(UserHandle user) => TodoAsync(user.Client);

    private static async Task<List<Guid>> SuspendedIdsAsync(HttpClient admin)
    {
        var list = await admin.GetFromJsonAsync<JsonObject>($"{Approval}/instances/suspended?limit=100", CancellationToken);
        return [.. list!["items"]!.AsArray().Select(item => item!["id"]!.GetValue<Guid>())];
    }

    private static async Task<JsonObject> GetInstanceAsync(HttpClient client, Guid instanceId) =>
        (await client.GetFromJsonAsync<JsonObject>($"{Approval}/instances/{instanceId}", CancellationToken))!;

    private static async Task<string> InstanceStatusAsync(HttpClient client, Guid instanceId) =>
        (await GetInstanceAsync(client, instanceId))["status"]!.GetValue<string>();

    private static async Task<string> BomStatusAsync(Org org, Submitted submitted) => await BomStatusAsync(org, submitted.BomId);

    private static async Task<string> BomStatusAsync(Org org, Guid bomId) =>
        (await org.Admin.GetFromJsonAsync<JsonObject>($"{Boms}/{bomId}", CancellationToken))!["values"]!["status"]!.GetValue<string>();

    private static async Task<Guid> TaskIdAsync(HttpClient approver, Guid instanceId)
    {
        var list = await approver.GetFromJsonAsync<JsonObject>($"{Approval}/tasks/todo?limit=100", CancellationToken);
        return list!["items"]!.AsArray().First(item => item!["instanceId"]!.GetValue<Guid>() == instanceId)!["id"]!.GetValue<Guid>();
    }

    private static async Task ActAsync(HttpClient approver, Guid instanceId, string action)
    {
        var taskId = await TaskIdAsync(approver, instanceId);
        using var response = await approver.PostAsJsonAsync($"{Approval}/tasks/{taskId}/{action}", new { comment = "ok" }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    private static async Task<Submitted> ReadSubmittedAsync(HttpResponseMessage response, Guid? bomId = null)
    {
        var body = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, body);
        var json = JsonNode.Parse(body)!.AsObject();
        return new Submitted(bomId ?? Guid.Empty, json["approvalInstanceId"]!.GetValue<Guid>(), json["approvalStatus"]!.GetValue<string>());
    }

    private static async Task<JsonObject> ReadProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(status, body);
        var problem = JsonNode.Parse(body).ShouldBeOfType<JsonObject>();
        problem["code"]!.GetValue<string>().ShouldBe(code, body);
        return problem;
    }

    private static string UniquePhone() => "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(CultureInfo.InvariantCulture);

    private sealed record UserHandle(Guid UserId, HttpClient Client);

    private sealed record DepartmentHandle(Guid DepartmentId, HttpClient Leader);

    private sealed record Submitted(Guid BomId, Guid InstanceId, string Status);

    /// <summary>一个租户的组织架构与常用客户端。<see cref="Initiator"/> 在车间，<see cref="Approver"/> 是「指定用户」节点用的审批人。</summary>
    private sealed record Org : IDisposable
    {
        private readonly ApprovalScenarioTests _owner;
        private Guid? _childMaterial;
        private Guid? _unit;

        public Org(ApprovalScenarioTests owner, Guid tenantId, HttpClient admin, Guid companyId, Guid factoryId, Guid workshopId)
        {
            _owner = owner;
            TenantId = tenantId;
            Admin = admin;
            CompanyId = companyId;
            FactoryId = factoryId;
            WorkshopId = workshopId;
        }

        public Guid TenantId { get; }

        public HttpClient Admin { get; }

        public Guid CompanyId { get; }

        public Guid FactoryId { get; }

        public Guid WorkshopId { get; }

        public Guid CompanyLeaderId { get; init; }

        public Guid FactoryLeaderId { get; init; }

        public Guid WorkshopLeaderId { get; init; }

        public HttpClient CompanyLeader { get; init; } = null!;

        public HttpClient FactoryLeader { get; init; } = null!;

        public HttpClient WorkshopLeader { get; init; } = null!;

        public HttpClient Initiator { get; init; } = null!;

        public Guid InitiatorId { get; init; }

        public UserHandle Approver { get; init; } = null!;

        /// <summary>新建一份草稿 BOM（每次一个新的父项物料），返回 BOM ID。</summary>
        public async Task<Guid> NewBomAsync()
        {
            _unit ??= await MaterialTestData.UnitAsync(Admin, CancellationToken);
            _childMaterial ??= await MaterialAsync("CHILD-" + Guid.CreateVersion7().ToString("N")[^8..], "purchased");
            var parent = await MaterialAsync("PARENT-" + Guid.CreateVersion7().ToString("N")[^8..], "self_made");
            var values = new JsonObject
            {
                ["code"] = "BOM-" + Guid.CreateVersion7().ToString("N")[^12..],
                ["parentMaterialId"] = parent,
                ["lines"] = new JsonArray(new JsonObject { ["childMaterialId"] = _childMaterial, ["qty"] = "1" }),
            };
            using var response = await Admin.PostAsJsonAsync(Boms, new { values }, CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
            return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
        }

        /// <summary>由 <paramref name="client"/> 提交 BOM（缺省新建一份）。</summary>
        public async Task<Submitted> SubmitAsync(HttpClient client, Guid? bomId = null)
        {
            var id = bomId ?? await NewBomAsync();
            using var response = await client.PostAsJsonAsync($"{Boms}/{id}/submit", new { }, CancellationToken);
            return await ReadSubmittedAsync(response, id);
        }

        public void Dispose()
        {
            Admin.Dispose();
            Initiator.Dispose();
            Approver.Client.Dispose();
            CompanyLeader.Dispose();
            FactoryLeader.Dispose();
            WorkshopLeader.Dispose();
        }

        private async Task<Guid> MaterialAsync(string code, string type)
        {
            using var response = await Admin.PostAsJsonAsync(Materials, new { values = new { code, name = code, materialType = type, uomId = _unit, status = "active" } }, CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
            return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
        }
    }
}
