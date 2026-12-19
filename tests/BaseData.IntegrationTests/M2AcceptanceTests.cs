using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>
/// M2 验收（QA-204）：把 PRD 第 8 节能力覆盖矩阵里属于 M2 的行（单据状态机、公式、消息通知、审批流，以及随 BOM / 工艺路线一起验证的子表、编码规则、功能权限），
/// 用 BOM 与工艺路线串成完整流程，在按真实开通流程建好的租户里走通；权限按真实角色计算，只经 HTTP 接口与 SignalR。
/// 各能力的细节用例仍在各自的测试类里（<c>BomApiTests</c>、<c>RoutingApiTests</c>、<c>ApprovalScenarioTests</c> 等）。
/// </summary>
public class M2AcceptanceTests(BaseDataHostFixture fixture)
{
    private const string Boms = "/api/basedata/boms";
    private const string Routings = "/api/basedata/routings";
    private const string Materials = "/api/basedata/materials";
    private const string Processes = "/api/basedata/processes";
    private const string Departments = "/api/basedata/departments";
    private const string Users = "/api/basedata/users";
    private const string Roles = "/api/kernel/roles";
    private const string Approval = "/api/kernel/approval";
    private const string Messages = "/api/kernel/messages";

    private static readonly string[] _clerkPermissions =
        ["basedata.bom.view", "basedata.bom.create", "basedata.bom.update", "basedata.routing.view", "basedata.routing.create", "basedata.routing.update"];

    private static readonly string[] _masterPermissions =
    [
        .. _clerkPermissions,
        "basedata.bom.submit", "basedata.bom.deactivate", "basedata.routing.submit", "basedata.routing.deactivate",
    ];

    private static readonly string[] _viewerPermissions = ["basedata.bom.view", "basedata.routing.view"];

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    // —— 单据状态机 + 功能权限（BOM、工艺路线版本生效 / 失效；生效按钮仅工艺主管可见） ——

    [Fact]
    public async Task StateMachine_BomAndRouting_FollowTheLifecycle_AndActionsAreGatedByFunctionPermission()
    {
        var tenant = await TenantAsync();
        var data = await MasterDataAsync(tenant.Admin);

        // 没开审批：有「提交」权限的人提交即生效；工艺员只能建单，看不到也调不了生效 / 失效
        foreach (var kind in new[] { "bom", "routing" })
        {
            var (path, create) = kind == "bom" ? (Boms, (Func<HttpClient, Task<JsonObject>>)(client => CreateBomAsync(client, data.Product, data.ChildA))) : (Routings, client => CreateRoutingAsync(client, data.Product, data.Turning));
            var draft = await create(tenant.Clerk.Client);
            var id = draft["id"]!.GetValue<Guid>();
            draft["values"]!["status"]!.GetValue<string>().ShouldBe("draft");

            (await ActionsAsync(tenant.Clerk.Client, $"{path}/{id}")).ShouldBeEmpty("工艺员没有生效权限，不显示按钮");
            (await ActionsAsync(tenant.Viewer.Client, $"{path}/{id}")).ShouldBeEmpty();
            (await ActionsAsync(tenant.Master.Client, $"{path}/{id}")).ShouldBe(["submit"]);
            using var denied = await tenant.Clerk.Client.PostAsJsonAsync($"{path}/{id}/submit", new { }, CancellationToken);
            denied.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

            await SubmitOkAsync(tenant.Master.Client, path, id);
            (await StatusAsync(tenant.Admin, path, id)).ShouldBe("active");
            (await ActionsAsync(tenant.Master.Client, $"{path}/{id}")).ShouldBe(["deactivate"]);
            (await ActionsAsync(tenant.Clerk.Client, $"{path}/{id}")).ShouldBeEmpty();
            using var noDeactivate = await tenant.Clerk.Client.PostAsJsonAsync($"{path}/{id}/deactivate", new { }, CancellationToken);
            noDeactivate.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

            // 新版本生效，旧版自动失效；已生效的不能再改
            using var versionResponse = await tenant.Master.Client.PostAsJsonAsync($"{path}/{id}/versions", new { }, CancellationToken);
            versionResponse.StatusCode.ShouldBe(HttpStatusCode.Created, await versionResponse.Content.ReadAsStringAsync(CancellationToken));
            var next = (await versionResponse.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
            await SubmitOkAsync(tenant.Master.Client, path, next);
            (await StatusAsync(tenant.Admin, path, id)).ShouldBe("inactive");
            (await StatusAsync(tenant.Admin, path, next)).ShouldBe("active");

            using var deactivate = await tenant.Master.Client.PostAsJsonAsync($"{path}/{next}/deactivate", new { }, CancellationToken);
            deactivate.StatusCode.ShouldBe(HttpStatusCode.OK, await deactivate.Content.ReadAsStringAsync(CancellationToken));
            (await StatusAsync(tenant.Admin, path, next)).ShouldBe("inactive");
        }
    }

    // —— 公式（工艺路线工序标准工时，服务端求值） ——

    [Fact]
    public async Task Formula_StandardHoursAreComputedByTheServer_AndCannotBeSubmitted()
    {
        var tenant = await TenantAsync();
        var data = await MasterDataAsync(tenant.Admin);

        // 标准工时 = 准备工时 / 标准批量 + 单件工时：10 / 4 + 0.5 = 3；60 / 7 + 1 = 9.5714（4 位小数四舍五入）
        var created = await CreateRoutingAsync(tenant.Clerk.Client, data.Product, [Step(data.Turning, "10", "0.5", "4"), Step(data.Welding, "60", "1", "7")]);
        var steps = created["values"]!["steps"]!.AsArray();
        steps.Select(step => step!["standardHours"]!.GetValue<string>()).ShouldBe(["3", "9.5714"]);

        // 改了输入重新求值
        var routingId = created["id"]!.GetValue<Guid>();
        var firstStep = steps[0]!["id"]!.GetValue<Guid>();
        var secondStep = steps[1]!["id"]!.GetValue<Guid>();
        using var update = await tenant.Clerk.Client.PutAsJsonAsync($"{Routings}/{routingId}", new
        {
            version = created["version"]!.GetValue<long>(),
            values = new JsonObject { ["steps"] = new JsonArray(Step(data.Turning, "20", "0.5", "4", firstStep), Step(data.Welding, "60", "1", "7", secondStep)) },
        }, CancellationToken);
        update.StatusCode.ShouldBe(HttpStatusCode.OK, await update.Content.ReadAsStringAsync(CancellationToken));
        (await update.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["values"]!["steps"]!.AsArray()[0]!["standardHours"]!.GetValue<string>().ShouldBe("5.5");

        // 客户端不能直接给结果值
        var tampered = Step(data.Turning, "1", "1", "1");
        tampered["standardHours"] = "0.0001";
        using var rejected = await tenant.Clerk.Client.PostAsJsonAsync(Routings, new { values = new JsonObject { ["code"] = "RT-" + Guid.CreateVersion7().ToString("N")[^8..], ["name"] = "篡改", ["steps"] = new JsonArray(tampered) } }, CancellationToken);
        var body = await rejected.Content.ReadAsStringAsync(CancellationToken);
        rejected.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity, body);
        JsonNode.Parse(body)!["code"]!.GetValue<string>().ShouldBe("perm.field.readonly", body);
    }

    // —— 审批流（上级、部门负责人、驳回、版本生效）+ 消息通知（待办进消息中心并实时推送） ——

    [Fact]
    public async Task Approval_SuperiorThenDepartmentLeader_ActivatesTheBom_AndEachApproverIsNotified()
    {
        var tenant = await TenantAsync();
        var data = await MasterDataAsync(tenant.Admin);
        await SaveFlowAsync(tenant.Admin, "basedata.bom", new object[]
        {
            new { kind = "superior", signMode = "all", level = 1 },
            new { kind = "department_leader", signMode = "all", departmentId = tenant.Factory },
        });
        var bom = await CreateBomAsync(tenant.Clerk.Client, data.Product, data.ChildA);
        var bomId = bom["id"]!.GetValue<Guid>();
        var submitted = await SubmitOkAsync(tenant.Master.Client, Boms, bomId);
        submitted["status"]!.GetValue<string>().ShouldBe("in_review");
        submitted["approvalStatus"]!.GetValue<string>().ShouldBe("pending");
        var instanceId = submitted["approvalInstanceId"]!.GetValue<Guid>();

        // 第一节点：发起人所在车间的负责人；消息中心有待办通知（实时推送由 NotificationTests、QA-203 覆盖）
        (await TodoAsync(tenant.WorkshopLeader.Client)).ShouldContain(instanceId);
        (await TodoAsync(tenant.FactoryLeader.Client)).ShouldNotContain(instanceId, "第二节点要等第一节点通过");
        var todo = (await MessagesAsync(tenant.WorkshopLeader.Client)).Single();
        todo["titleKey"]!.GetValue<string>().ShouldBe("ui.kernel.notification.approval_todo.title");
        todo["objectCode"]!.GetValue<string>().ShouldBe("basedata.bom");

        await ActAsync(tenant.WorkshopLeader.Client, instanceId, "approve");
        (await StatusAsync(tenant.Admin, Boms, bomId)).ShouldBe("in_review");

        // 第二节点：指定部门（分厂）的负责人
        (await TodoAsync(tenant.FactoryLeader.Client)).ShouldContain(instanceId);
        (await MessagesAsync(tenant.FactoryLeader.Client)).Count.ShouldBe(1);
        await ActAsync(tenant.FactoryLeader.Client, instanceId, "approve");
        (await StatusAsync(tenant.Admin, Boms, bomId)).ShouldBe("active");
        (await UnreadAsync(tenant.WorkshopLeader.Client)).ShouldBe(1, "未读数随消息中心读取");

        // 新版本再走一遍审批，通过后旧版失效
        using var versionResponse = await tenant.Master.Client.PostAsJsonAsync($"{Boms}/{bomId}/versions", new { }, CancellationToken);
        var nextId = (await versionResponse.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
        var second = (await SubmitOkAsync(tenant.Master.Client, Boms, nextId))["approvalInstanceId"]!.GetValue<Guid>();
        await ActAsync(tenant.WorkshopLeader.Client, second, "approve");
        await ActAsync(tenant.FactoryLeader.Client, second, "approve");
        (await StatusAsync(tenant.Admin, Boms, nextId)).ShouldBe("active");
        (await StatusAsync(tenant.Admin, Boms, bomId)).ShouldBe("inactive");
    }

    [Fact]
    public async Task Approval_Routing_RejectReturnsToDraft_AndResubmissionRestartsTheFlow()
    {
        var tenant = await TenantAsync();
        var data = await MasterDataAsync(tenant.Admin);
        await SaveFlowAsync(tenant.Admin, "basedata.routing", new object[] { new { kind = "department_leader", signMode = "all" } });
        var routing = await CreateRoutingAsync(tenant.Clerk.Client, data.Product, data.Turning);
        var routingId = routing["id"]!.GetValue<Guid>();

        var first = (await SubmitOkAsync(tenant.Master.Client, Routings, routingId))["approvalInstanceId"]!.GetValue<Guid>();
        await ActAsync(tenant.WorkshopLeader.Client, first, "reject");
        (await StatusAsync(tenant.Admin, Routings, routingId)).ShouldBe("draft", "驳回后回到发起人");

        var again = (await SubmitOkAsync(tenant.Master.Client, Routings, routingId))["approvalInstanceId"]!.GetValue<Guid>();
        again.ShouldNotBe(first);
        await ActAsync(tenant.WorkshopLeader.Client, again, "approve");
        (await StatusAsync(tenant.Admin, Routings, routingId)).ShouldBe("active");
    }

    [Fact]
    public async Task Approval_NoApproverFound_SuspendsTheFlow_NotifiesTheAdmin_AndReturnedFlowIsReviewedAgainFromTheStart()
    {
        var tenant = await TenantAsync();
        var data = await MasterDataAsync(tenant.Admin);
        await SaveFlowAsync(tenant.Admin, "basedata.bom", new object[] { new { kind = "superior", signMode = "all", level = 1 } });

        // 孤儿部门没有负责人
        var orphan = await CreateDepartmentAsync(tenant.Admin, "ORPHAN", "无负责人部门", parentId: null, leaderUserId: null);
        var stray = await CreateUserAsync(tenant.Admin, "stray", orphan);
        await SetUsersAsync(tenant.Admin, tenant.MasterRole, tenant.Master.UserId, stray);
        using var strayClient = fixture.CreateClient(tenant.TenantId, stray, enforcePermissions: true);
        var bom = await CreateBomAsync(tenant.Admin, data.Product, data.ChildA);
        var bomId = bom["id"]!.GetValue<Guid>();

        var submitted = await SubmitOkAsync(strayClient, Boms, bomId);

        submitted["approvalStatus"]!.GetValue<string>().ShouldBe("suspended");
        (await StatusAsync(tenant.Admin, Boms, bomId)).ShouldBe("in_review", "挂起期间单据保持审核中");
        var instanceId = submitted["approvalInstanceId"]!.GetValue<Guid>();
        var instance = (await tenant.Admin.GetFromJsonAsync<JsonObject>($"{Approval}/instances/{instanceId}", CancellationToken))!;
        instance["suspendReason"]!["key"]!.GetValue<string>().ShouldBe("department_no_leader");
        instance["suspendReason"]!["args"]!["department"]!.GetValue<string>().ShouldBe("无负责人部门");
        (await MessagesAsync(tenant.Admin)).Select(message => message["titleKey"]!.GetValue<string>())
            .ShouldContain("ui.kernel.notification.approval_suspended.title", "找不到审批人要通知管理员");
        var suspended = await tenant.Admin.GetFromJsonAsync<JsonObject>($"{Approval}/instances/suspended", CancellationToken);
        suspended!["items"]!.AsArray().Select(item => item!["id"]!.GetValue<Guid>()).ShouldContain(instanceId);

        // 管理员打回发起人：单据回到草稿；补上负责人后重新提交，从头审核
        using var returned = await tenant.Admin.PostAsync($"{Approval}/instances/{instanceId}/return", null, CancellationToken);
        returned.StatusCode.ShouldBe(HttpStatusCode.NoContent, await returned.Content.ReadAsStringAsync(CancellationToken));
        (await StatusAsync(tenant.Admin, Boms, bomId)).ShouldBe("draft");
        await SetLeaderAsync(tenant.Admin, orphan, tenant.WorkshopLeader.UserId);

        var resubmitted = await SubmitOkAsync(strayClient, Boms, bomId);
        resubmitted["approvalStatus"]!.GetValue<string>().ShouldBe("pending");
        var newInstance = resubmitted["approvalInstanceId"]!.GetValue<Guid>();
        newInstance.ShouldNotBe(instanceId);
        (await TodoAsync(tenant.WorkshopLeader.Client)).ShouldContain(newInstance);
        await ActAsync(tenant.WorkshopLeader.Client, newInstance, "approve");
        (await StatusAsync(tenant.Admin, Boms, bomId)).ShouldBe("active");
    }

    // —— 动态表单（子表）+ 编码规则（BOM、工艺路线编码） ——

    [Fact]
    public async Task FormSchemaSubTables_AndNumbering_ForBomAndRouting()
    {
        var tenant = await TenantAsync();
        var data = await MasterDataAsync(tenant.Admin);

        var bomSchema = (await tenant.Clerk.Client.GetFromJsonAsync<JsonObject>("/api/kernel/form-schemas/basedata.bom?mode=create", CancellationToken))!;
        bomSchema["details"]!.AsArray().Select(detail => detail!["key"]!.GetValue<string>()).ShouldBe(["lines"], "BOM：表头 + 明细");
        var routingSchema = (await tenant.Clerk.Client.GetFromJsonAsync<JsonObject>("/api/kernel/form-schemas/basedata.routing?mode=create", CancellationToken))!;
        routingSchema["details"]!.AsArray().Select(detail => detail!["key"]!.GetValue<string>()).ShouldBe(["materials", "steps"], "工艺路线：适用物料 + 工序行");

        await SetNumberingAsync(tenant.Admin, "basedata.bom", "BOM-");
        await SetNumberingAsync(tenant.Admin, "basedata.routing", "RT-");
        var codes = new List<string>();
        for (var i = 0; i < 2; i++)
        {
            var parent = await MaterialAsync(tenant.Admin, data.Unit, "NUM-" + i, "self_made");
            codes.Add((await PostAsync(tenant.Clerk.Client, Boms, new { values = new JsonObject { ["parentMaterialId"] = parent, ["lines"] = new JsonArray(Line(data.ChildA)) } }))["values"]!["code"]!.GetValue<string>());
        }

        codes.ShouldBe(["BOM-0001", "BOM-0002"]);
        var routing = await PostAsync(tenant.Clerk.Client, Routings, new { values = new JsonObject { ["name"] = "自动编码", ["steps"] = new JsonArray(Step(data.Turning, "0", "1", "1")) } });
        routing["values"]!["code"]!.GetValue<string>().ShouldBe("RT-0001");
    }

    // —— 租户隔离 ——

    [Fact]
    public async Task OtherTenants_NeverSeeTheM2FlowData()
    {
        var tenant = await TenantAsync();
        var data = await MasterDataAsync(tenant.Admin);
        await SaveFlowAsync(tenant.Admin, "basedata.bom", new object[] { new { kind = "superior", signMode = "all", level = 1 } });
        var bomId = (await CreateBomAsync(tenant.Clerk.Client, data.Product, data.ChildA))["id"]!.GetValue<Guid>();
        var instanceId = (await SubmitOkAsync(tenant.Master.Client, Boms, bomId))["approvalInstanceId"]!.GetValue<Guid>();
        var routingId = (await CreateRoutingAsync(tenant.Clerk.Client, data.Product, data.Turning))["id"]!.GetValue<Guid>();

        using var other = fixture.CreateClient(Guid.CreateVersion7());

        (await other.GetAsync($"{Boms}/{bomId}", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await other.GetAsync($"{Boms}/{bomId}/expand", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await other.GetAsync($"{Routings}/{routingId}", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await other.GetAsync($"{Approval}/instances/{instanceId}", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await TodoAsync(other)).ShouldBeEmpty();
        (await other.GetFromJsonAsync<JsonObject>($"{Approval}/flows/basedata.bom", CancellationToken))!["isConfigured"]!.GetValue<bool>().ShouldBeFalse();
    }

    // —— 场景搭建 ——

    /// <summary>
    /// 按真实开通流程建好的租户：公司 ← 分厂 ← 车间三级部门（分厂、车间各有负责人）；工艺员（只能建单）、工艺主管（能提交 / 失效）、只读用户，
    /// 工艺主管与工艺员都在车间。权限按真实角色计算。
    /// </summary>
    private async Task<Tenant> TenantAsync()
    {
        var tenantId = Guid.CreateVersion7();
        await fixture.ProvisionTenantAsync(tenantId, Phone(), CancellationToken);
        using var setup = fixture.CreateClient(tenantId);
        var adminId = (await UserTestApi.ListAsync(setup, CancellationToken))["items"]!.AsArray().Single(user => user!["isTenantAdmin"]!.GetValue<bool>())!["id"]!.GetValue<Guid>();
        var admin = fixture.CreateClient(tenantId, adminId, enforcePermissions: true);

        var factoryLeader = await CreateUserAsync(admin, "factory-leader");
        var workshopLeader = await CreateUserAsync(admin, "workshop-leader");
        var company = await CreateDepartmentAsync(admin, "COMPANY", "公司", parentId: null, leaderUserId: null);
        var factory = await CreateDepartmentAsync(admin, "FACTORY", "分厂", parentId: company, leaderUserId: factoryLeader);
        var workshop = await CreateDepartmentAsync(admin, "WORKSHOP", "车间", parentId: factory, leaderUserId: workshopLeader);

        var clerk = await CreateUserAsync(admin, "clerk", workshop);
        var master = await CreateUserAsync(admin, "master", workshop);
        var viewer = await CreateUserAsync(admin, "viewer", workshop);
        var clerkRole = await PostAsync(admin, Roles, new { name = "工艺员", defaultScope = "all", permissions = _clerkPermissions });
        var masterRole = await PostAsync(admin, Roles, new { name = "工艺主管", defaultScope = "all", permissions = _masterPermissions });
        var viewerRole = await PostAsync(admin, Roles, new { name = "只读", defaultScope = "all", permissions = _viewerPermissions });
        await SetUsersAsync(admin, clerkRole, clerk);
        await SetUsersAsync(admin, masterRole, master);
        await SetUsersAsync(admin, viewerRole, viewer);

        return new Tenant(
            tenantId,
            admin,
            new Person(clerk, fixture.CreateClient(tenantId, clerk, enforcePermissions: true)),
            new Person(master, fixture.CreateClient(tenantId, master, enforcePermissions: true)),
            new Person(viewer, fixture.CreateClient(tenantId, viewer, enforcePermissions: true)),
            new Person(workshopLeader, fixture.CreateClient(tenantId, workshopLeader)),
            new Person(factoryLeader, fixture.CreateClient(tenantId, factoryLeader)),
            factory,
            masterRole);
    }

    private static async Task<Data> MasterDataAsync(HttpClient admin)
    {
        var unit = await MaterialTestData.UnitAsync(admin, CancellationToken);
        return new Data(
            unit,
            await MaterialAsync(admin, unit, "P-1", "self_made"),
            await MaterialAsync(admin, unit, "A-1", "purchased"),
            await ProcessAsync(admin, "OP-10", "车削"),
            await ProcessAsync(admin, "OP-20", "焊接"));
    }

    private static Task<JsonObject> CreateBomAsync(HttpClient client, Guid parent, Guid child) =>
        PostAsync(client, Boms, new { values = new JsonObject { ["code"] = "BOM-" + Guid.CreateVersion7().ToString("N")[^12..], ["parentMaterialId"] = parent, ["lines"] = new JsonArray(Line(child)) } });

    private static Task<JsonObject> CreateRoutingAsync(HttpClient client, Guid product, Guid process) => CreateRoutingAsync(client, product, [Step(process, "0", "1", "1")]);

    private static Task<JsonObject> CreateRoutingAsync(HttpClient client, Guid product, IEnumerable<JsonObject> steps) =>
        PostAsync(client, Routings, new
        {
            values = new JsonObject
            {
                ["code"] = "RT-" + Guid.CreateVersion7().ToString("N")[^12..],
                ["name"] = "主路线",
                ["materials"] = new JsonArray(new JsonObject { ["materialId"] = product }),
                ["steps"] = new JsonArray([.. steps.Select(step => (JsonNode)step)]),
            },
        });

    private static JsonObject Line(Guid child) => new() { ["childMaterialId"] = child, ["qty"] = "1" };

    private static JsonObject Step(Guid process, string setup, string unit, string batch, Guid? id = null)
    {
        var step = new JsonObject { ["processId"] = process, ["setupHours"] = setup, ["unitHours"] = unit, ["standardBatch"] = batch };
        if (id is not null)
        {
            step["id"] = id;
        }

        return step;
    }

    private static async Task<Guid> MaterialAsync(HttpClient client, Guid unit, string code, string type) =>
        (await PostAsync(client, Materials, new { values = new { code, name = code, materialType = type, uomId = unit, status = "active" } }))["id"]!.GetValue<Guid>();

    private static async Task<Guid> ProcessAsync(HttpClient client, string code, string name) =>
        (await PostAsync(client, Processes, new { values = new { code, name, processingType = "self_made" } }))["id"]!.GetValue<Guid>();

    private static async Task<Guid> CreateDepartmentAsync(HttpClient client, string code, string name, Guid? parentId, Guid? leaderUserId) =>
        (await PostAsync(client, Departments, new { values = new { code, name, parentId, leaderUserId } }))["id"]!.GetValue<Guid>();

    private static async Task<Guid> CreateUserAsync(HttpClient client, string account, params Guid[] departmentIds) =>
        (await PostAsync(client, Users, new { values = new { account, name = account, phone = Phone(), departmentIds } }))["id"]!.GetValue<Guid>();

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

    private static async Task SetUsersAsync(HttpClient client, JsonObject role, params Guid[] userIds)
    {
        var current = (await client.GetFromJsonAsync<JsonObject>($"{Roles}/{role["id"]}", CancellationToken))!;
        using var response = await client.PutAsJsonAsync($"{Roles}/{role["id"]}/users", new { userIds, version = current["version"] }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    private static async Task SetNumberingAsync(HttpClient admin, string objectCode, string prefix)
    {
        using var response = await admin.PutAsJsonAsync(
            $"/api/kernel/numbering/objects/{objectCode}/rule",
            new { mode = "auto", segments = new object[] { new { kind = "prefix", text = prefix }, new { kind = "serial", length = 4, reset = "never" } } },
            CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    private static async Task SaveFlowAsync(HttpClient admin, string objectCode, object[] nodes)
    {
        var current = await admin.GetFromJsonAsync<JsonObject>($"{Approval}/flows/{objectCode}", CancellationToken);
        var body = new JsonObject { ["isEnabled"] = true, ["nodes"] = JsonSerializer.SerializeToNode(nodes) };
        if (current?["version"]?.GetValue<long?>() is { } version)
        {
            body["version"] = version;
        }

        using var save = await admin.PutAsJsonAsync($"{Approval}/flows/{objectCode}", body, CancellationToken);
        save.StatusCode.ShouldBe(HttpStatusCode.OK, await save.Content.ReadAsStringAsync(CancellationToken));
    }

    // —— 查询与办理 ——

    private static async Task<JsonObject> SubmitOkAsync(HttpClient client, string path, Guid id)
    {
        using var response = await client.PostAsJsonAsync($"{path}/{id}/submit", new { }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    private static async Task<string> StatusAsync(HttpClient client, string path, Guid id) =>
        (await client.GetFromJsonAsync<JsonObject>($"{path}/{id}", CancellationToken))!["values"]!["status"]!.GetValue<string>();

    private static async Task<List<string>> ActionsAsync(HttpClient client, string itemPath) =>
        [.. (await client.GetFromJsonAsync<JsonArray>($"{itemPath}/actions", CancellationToken))!.Select(action => action!["action"]!.GetValue<string>())];

    private static async Task<List<Guid>> TodoAsync(HttpClient client)
    {
        var list = await client.GetFromJsonAsync<JsonObject>($"{Approval}/tasks/todo?limit=100", CancellationToken);
        return [.. list!["items"]!.AsArray().Select(item => item!["instanceId"]!.GetValue<Guid>())];
    }

    private static async Task ActAsync(HttpClient approver, Guid instanceId, string action)
    {
        var todo = await approver.GetFromJsonAsync<JsonObject>($"{Approval}/tasks/todo?limit=100", CancellationToken);
        var taskId = todo!["items"]!.AsArray().First(item => item!["instanceId"]!.GetValue<Guid>() == instanceId)!["id"]!.GetValue<Guid>();
        using var response = await approver.PostAsJsonAsync($"{Approval}/tasks/{taskId}/{action}", new { comment = "ok" }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    private static async Task<List<JsonObject>> MessagesAsync(HttpClient client) =>
        [.. (await client.GetFromJsonAsync<JsonArray>($"{Messages}/", CancellationToken))!.Select(message => message!.AsObject())];

    private static async Task<int> UnreadAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonObject>($"{Messages}/unread-count", CancellationToken))!["count"]!.GetValue<int>();

    private static async Task<JsonObject> PostAsync(HttpClient client, string url, object body)
    {
        using var response = await client.PostAsJsonAsync(url, body, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, $"POST {url}: {await response.Content.ReadAsStringAsync(CancellationToken)}");
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    private static string Phone() => "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(CultureInfo.InvariantCulture);

    private sealed record Person(Guid UserId, HttpClient Client);

    private sealed record Data(Guid Unit, Guid Product, Guid ChildA, Guid Turning, Guid Welding);

    private sealed record Tenant(Guid TenantId, HttpClient Admin, Person Clerk, Person Master, Person Viewer, Person WorkshopLeader, Person FactoryLeader, Guid Factory, JsonObject MasterRole);
}
