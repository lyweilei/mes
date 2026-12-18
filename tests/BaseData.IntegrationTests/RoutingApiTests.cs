using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>工艺路线（F-B05，BE-210）：表头 + 适用物料 + 工序行的整单保存、标准工时公式、加工类型带出、版本与状态、同物料唯一生效路线、审批。</summary>
public class RoutingApiTests(BaseDataHostFixture fixture)
{
    private const string Routings = "/api/basedata/routings";
    private const string Materials = "/api/basedata/materials";
    private const string Processes = "/api/basedata/processes";
    private const string Approval = "/api/kernel/approval";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_ReturnsDraftWithRenumberedStepsAndComputedStandardTime()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);

        // 标准工时 = 准备工时 / 标准批量 + 单件工时：10 / 4 + 0.5 = 3；60 / 7 + 1 = 9.5714（4 位小数四舍五入）
        var created = await CreateRoutingAsync(client, [scene.Product], [Step(scene.Turning, setup: "10", unit: "0.5", batch: "4"), Step(scene.Welding, setup: "60", unit: "1", batch: "7")]);

        created["version"]!.GetValue<long>().ShouldBeGreaterThan(0);
        var values = created["values"]!;
        values["status"]!.GetValue<string>().ShouldBe("draft");
        values["versionNo"]!.GetValue<string>().ShouldBe("V1");
        values["name"]!.GetValue<string>().ShouldBe("主路线");
        var steps = values["steps"]!.AsArray();
        steps.Select(step => step!["seqNo"]!.GetValue<int>()).ShouldBe([1, 2]);
        steps[0]!["standardHours"]!.GetValue<string>().ShouldBe("3");
        steps[1]!["standardHours"]!.GetValue<string>().ShouldBe("9.5714");
        steps[0]!["standardBatch"]!.GetValue<string>().ShouldBe("4");
        steps[0]!["id"]!.GetValue<Guid>().ShouldNotBe(Guid.Empty);

        var materials = values["materials"]!.AsArray();
        materials.Count.ShouldBe(1);
        materials[0]!["materialId"]!.GetValue<Guid>().ShouldBe(scene.Product);

        var firstStep = steps[0]!["id"]!.GetValue<Guid>().ToString("D");
        created["detailDisplay"]!["steps"]![firstStep]!["processId"]!.GetValue<string>().ShouldBe("OP-10 车削");
        created["detailDisplay"]!["materials"]![materials[0]!["id"]!.GetValue<Guid>().ToString("D")]!["materialId"]!.GetValue<string>().ShouldBe("P-1 成品");

        var read = await client.GetFromJsonAsync<JsonObject>($"{Routings}/{created["id"]!.GetValue<Guid>()}", CancellationToken);
        read!["values"]!["steps"]!.AsArray().Count.ShouldBe(2);
    }

    [Fact]
    public async Task Create_ProcessingTypeDefaultsToTheProcess_AndCanBeOverridden()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);

        var created = await CreateRoutingAsync(
            client,
            [],
            [Step(scene.Turning), Step(scene.Outsourcing), Step(scene.Turning, processingType: "outsourced")]);

        var steps = created["values"]!["steps"]!.AsArray();
        steps[0]!["processingType"]!.GetValue<string>().ShouldBe("self_made"); // 工序「车削」是自制
        steps[1]!["processingType"]!.GetValue<string>().ShouldBe("outsourced"); // 工序「外协热处理」是委外
        steps[2]!["processingType"]!.GetValue<string>().ShouldBe("outsourced"); // 显式覆盖
    }

    [Fact]
    public async Task Create_WithoutMaterials_IsAGenericRouting_AndStandardBatchDefaultsToOne()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);

        var created = await CreateRoutingAsync(client, [], [Step(scene.Turning, setup: "10", unit: "2", batch: null)]);

        created["values"]!["materials"]!.AsArray().Count.ShouldBe(0);
        var step = created["values"]!["steps"]![0]!;
        step["standardBatch"]!.GetValue<string>().ShouldBe("1");
        step["standardHours"]!.GetValue<string>().ShouldBe("12"); // 10 / 1 + 2
    }

    [Fact]
    public async Task Create_ReportsEveryRowProblemTogether()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);

        using var response = await PostRoutingAsync(
            client,
            [scene.Product, scene.DisabledMaterial, scene.Product, Guid.CreateVersion7()],
            [Step(scene.Turning), Step(scene.DisabledProcess), Step(Guid.CreateVersion7())]);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        var errors = FieldErrors(problem);
        errors.ShouldContain("materials[1].materialId:common.record.disabled");
        errors.ShouldContain("materials[2].materialId:validation.duplicated");
        errors.ShouldContain("materials[3].materialId:validation.reference_invalid");
        errors.ShouldContain("steps[1].processId:common.record.disabled");
        errors.ShouldContain("steps[2].processId:validation.reference_invalid");
        errors.ShouldNotContain(error => error.StartsWith("materials[0]", StringComparison.Ordinal) || error.StartsWith("steps[0]", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Create_RequiresNameAndAtLeastOneStep()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);

        using var response = await client.PostAsJsonAsync(Routings, new { values = new JsonObject { ["code"] = NewCode(), ["materials"] = new JsonArray(), ["steps"] = new JsonArray() } }, CancellationToken);

        var errors = FieldErrors(await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed"));
        errors.ShouldContain("name:validation.required");
        errors.ShouldContain("steps:validation.min_rows");
        scene.Product.ShouldNotBe(Guid.Empty);
    }

    [Fact]
    public async Task Create_RejectsNegativeHoursAndNonPositiveBatch()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);

        using var response = await PostRoutingAsync(client, [], [Step(scene.Turning, setup: "-1", unit: "1", batch: "0")]);

        var errors = FieldErrors(await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed"));
        errors.Any(error => error.StartsWith("steps[0].setupHours:", StringComparison.Ordinal)).ShouldBeTrue(string.Join(", ", errors));
        errors.Any(error => error.StartsWith("steps[0].standardBatch:", StringComparison.Ordinal)).ShouldBeTrue(string.Join(", ", errors));
    }

    [Fact]
    public async Task Create_WhenStandardTimeWouldOverflow_ReportsTheStep()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);

        // 批量最小为 1，准备工时与单件工时都取上限时，和超出可表示范围
        using var response = await PostRoutingAsync(client, [], [Step(scene.Turning, setup: "999999999999", unit: "999999999999", batch: "1")]);

        FieldErrors(await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed")).ShouldContain("steps[0].standardHours:validation.range");
    }

    [Fact]
    public async Task Create_StandardTimeIsReadOnly_SubmittedValuesAreRejected()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var step = Step(scene.Turning, setup: "1", unit: "1", batch: "1");
        step["standardHours"] = "99";

        using var response = await PostRoutingAsync(client, [], [step]);

        response.StatusCode.ShouldNotBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    [Fact]
    public async Task Update_Draft_ChangesRowsByIdAndRecomputesStandardTime()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var created = await CreateRoutingAsync(client, [scene.Product], [Step(scene.Turning, unit: "1"), Step(scene.Welding, unit: "2")]);
        var id = created["id"]!.GetValue<Guid>();
        var steps = created["values"]!["steps"]!.AsArray();
        var firstId = steps[0]!["id"]!.GetValue<Guid>();

        // 改第一行的单件工时、删掉第二行、末尾追加一行；顺序号按提交顺序重排；适用物料未提交 → 保持不变
        var values = new JsonObject
        {
            ["name"] = "改名后",
            ["steps"] = new JsonArray(Step(scene.Turning, unit: "5", id: firstId), Step(scene.Outsourcing, unit: "3")),
        };
        using var response = await client.PutAsJsonAsync($"{Routings}/{id}", new { version = created["version"]!.GetValue<long>(), values }, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        var updated = (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        updated["values"]!["name"]!.GetValue<string>().ShouldBe("改名后");
        var after = updated["values"]!["steps"]!.AsArray();
        after.Count.ShouldBe(2);
        after[0]!["id"]!.GetValue<Guid>().ShouldBe(firstId);
        after[0]!["standardHours"]!.GetValue<string>().ShouldBe("5");
        after[1]!["seqNo"]!.GetValue<int>().ShouldBe(2);
        after[1]!["processingType"]!.GetValue<string>().ShouldBe("outsourced");
        updated["values"]!["materials"]!.AsArray().Single()!["materialId"]!.GetValue<Guid>().ShouldBe(scene.Product);
    }

    [Fact]
    public async Task Update_ChangingTheProcessOfARow_TakesTheNewProcessingType_WhileSameProcessKeepsTheOverride()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var created = await CreateRoutingAsync(client, [], [Step(scene.Turning, processingType: "outsourced"), Step(scene.Turning)]);
        var id = created["id"]!.GetValue<Guid>();
        var steps = created["values"]!["steps"]!.AsArray();
        var (overridden, plain) = (steps[0]!["id"]!.GetValue<Guid>(), steps[1]!["id"]!.GetValue<Guid>());

        // 第一行没带 processingType：工序没换，沿用「委外」；第二行换成委外工序：取新工序的缺省
        var values = new JsonObject { ["steps"] = new JsonArray(Step(scene.Turning, id: overridden), Step(scene.Outsourcing, id: plain)) };
        using var response = await client.PutAsJsonAsync($"{Routings}/{id}", new { version = created["version"]!.GetValue<long>(), values }, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        var after = (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["values"]!["steps"]!.AsArray();
        after[0]!["processingType"]!.GetValue<string>().ShouldBe("outsourced");
        after[1]!["processingType"]!.GetValue<string>().ShouldBe("outsourced");
    }

    [Fact]
    public async Task Update_WithStaleVersion_Conflicts()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var created = await CreateRoutingAsync(client, [], [Step(scene.Turning)]);
        var id = created["id"]!.GetValue<Guid>();
        var version = created["version"]!.GetValue<long>();
        using var first = await client.PutAsJsonAsync($"{Routings}/{id}", new { version, values = new JsonObject { ["remark"] = "一" } }, CancellationToken);
        first.StatusCode.ShouldBe(HttpStatusCode.OK, await first.Content.ReadAsStringAsync(CancellationToken));

        using var stale = await client.PutAsJsonAsync($"{Routings}/{id}", new { version, values = new JsonObject { ["remark"] = "二" } }, CancellationToken);

        await ReadProblemAsync(stale, HttpStatusCode.Conflict, "common.concurrency.conflict");
    }

    [Fact]
    public async Task Submit_WithoutApproval_ActivatesAndLocksTheRouting()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var created = await CreateRoutingAsync(client, [scene.Product], [Step(scene.Turning)]);
        var id = created["id"]!.GetValue<Guid>();

        var submitted = await SubmitAsync(client, id);

        submitted["status"]!.GetValue<string>().ShouldBe("active");
        (await GetAsync(client, id))["values"]!["status"]!.GetValue<string>().ShouldBe("active");

        using var update = await client.PutAsJsonAsync($"{Routings}/{id}", new { version = (await GetAsync(client, id))["version"]!.GetValue<long>(), values = new JsonObject { ["remark"] = "x" } }, CancellationToken);
        await ReadProblemAsync(update, HttpStatusCode.UnprocessableEntity, "basedata.routing.version_locked");
        using var delete = await client.DeleteAsync($"{Routings}/{id}", CancellationToken);
        await ReadProblemAsync(delete, HttpStatusCode.UnprocessableEntity, "basedata.routing.not_deletable");
    }

    [Fact]
    public async Task Submit_RequiresAtLeastOneStep_AndRevalidatesProcessesAndMaterials()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var material = await MaterialAsync(client, "M-LATE", "临停物料", "self_made", scene.Unit);
        var process = await ProcessAsync(client, "OP-LATE", "临停工序", "self_made");
        var created = await CreateRoutingAsync(client, [material], [Step(process)]);
        var id = created["id"]!.GetValue<Guid>();

        // 保存之后工序、物料被停用：提交前的再校验拦住
        await SetStatusAsync(client, Processes, process, "disabled");
        using var blockedByProcess = await client.PostAsJsonAsync($"{Routings}/{id}/submit", new { }, CancellationToken);
        FieldErrors(await ReadProblemAsync(blockedByProcess, HttpStatusCode.BadRequest, "common.validation.failed")).ShouldContain("steps[0].processId:common.record.disabled");

        await SetStatusAsync(client, Processes, process, "active");
        await SetStatusAsync(client, Materials, material, "disabled");
        using var blockedByMaterial = await client.PostAsJsonAsync($"{Routings}/{id}/submit", new { }, CancellationToken);
        FieldErrors(await ReadProblemAsync(blockedByMaterial, HttpStatusCode.BadRequest, "common.validation.failed")).ShouldContain("materials[0].materialId:common.record.disabled");
        (await GetAsync(client, id))["values"]!["status"]!.GetValue<string>().ShouldBe("draft");
    }

    [Fact]
    public async Task NewVersion_Activation_DeactivatesTheOldVersionOfTheSameRouting()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var v1 = await CreateRoutingAsync(client, [scene.Product], [Step(scene.Turning, unit: "1")]);
        var v1Id = v1["id"]!.GetValue<Guid>();
        await SubmitAsync(client, v1Id);

        using var response = await client.PostAsJsonAsync($"{Routings}/{v1Id}/versions", new { }, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        var v2 = (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        var v2Id = v2["id"]!.GetValue<Guid>();
        v2["values"]!["status"]!.GetValue<string>().ShouldBe("draft");
        v2["values"]!["versionNo"]!.GetValue<string>().ShouldBe("V2");
        v2["values"]!["code"]!.GetValue<string>().ShouldNotBe(v1["values"]!["code"]!.GetValue<string>());
        v2["values"]!["steps"]!.AsArray().Count.ShouldBe(1);
        v2["values"]!["steps"]![0]!["id"]!.GetValue<Guid>().ShouldNotBe(v1["values"]!["steps"]![0]!["id"]!.GetValue<Guid>());
        v2["values"]!["materials"]!.AsArray().Single()!["materialId"]!.GetValue<Guid>().ShouldBe(scene.Product);

        // 草稿期间旧版仍是生效版本；新版生效后，旧版自动失效、物料的生效路线换成新版
        (await GetAsync(client, v1Id))["values"]!["status"]!.GetValue<string>().ShouldBe("active");
        (await client.GetFromJsonAsync<JsonObject>($"{Routings}/active-by-material/{scene.Product}", CancellationToken))!["id"]!.GetValue<Guid>().ShouldBe(v1Id);
        await SubmitAsync(client, v2Id);
        (await GetAsync(client, v1Id))["values"]!["status"]!.GetValue<string>().ShouldBe("inactive");
        (await GetAsync(client, v2Id))["values"]!["status"]!.GetValue<string>().ShouldBe("active");
        (await client.GetFromJsonAsync<JsonObject>($"{Routings}/active-by-material/{scene.Product}", CancellationToken))!["id"]!.GetValue<Guid>().ShouldBe(v2Id);
    }

    [Fact]
    public async Task GetVersions_ReturnsTheWholeLineage_NewestFirst_AndNotOtherRoutings()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var v1 = await CreateRoutingAsync(client, [scene.Product], [Step(scene.Turning, unit: "1")]);
        var v1Id = v1["id"]!.GetValue<Guid>();
        await SubmitAsync(client, v1Id);
        using var created = await client.PostAsJsonAsync($"{Routings}/{v1Id}/versions", new { }, CancellationToken);
        var v2Id = (await created.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
        await CreateRoutingAsync(client, [], [Step(scene.Turning, unit: "1")]);

        foreach (var entry in new[] { v1Id, v2Id })
        {
            var versions = (await client.GetFromJsonAsync<JsonArray>($"{Routings}/{entry}/versions", CancellationToken))!;
            versions.Select(item => item!["values"]!["versionNo"]!.GetValue<string>()).ShouldBe(["V2", "V1"]);
        }

        using var missing = await client.GetAsync($"{Routings}/{Guid.CreateVersion7()}/versions", CancellationToken);
        missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CreateVersion_OnlyFromActiveOrInactive_AndVersionNoCannotRepeat()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var v1 = await CreateRoutingAsync(client, [scene.Product], [Step(scene.Turning)]);
        var v1Id = v1["id"]!.GetValue<Guid>();

        using var fromDraft = await client.PostAsJsonAsync($"{Routings}/{v1Id}/versions", new { }, CancellationToken);
        await ReadProblemAsync(fromDraft, HttpStatusCode.UnprocessableEntity, "basedata.routing.cannot_create_version");

        await SubmitAsync(client, v1Id);
        using var duplicated = await client.PostAsJsonAsync($"{Routings}/{v1Id}/versions", new { versionNo = "V1" }, CancellationToken);
        FieldErrors(await ReadProblemAsync(duplicated, HttpStatusCode.BadRequest, "common.validation.failed")).ShouldContain("versionNo:basedata.routing.version_duplicated");

        using var named = await client.PostAsJsonAsync($"{Routings}/{v1Id}/versions", new { versionNo = "B1" }, CancellationToken);
        named.StatusCode.ShouldBe(HttpStatusCode.Created, await named.Content.ReadAsStringAsync(CancellationToken));
        (await named.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["values"]!["versionNo"]!.GetValue<string>().ShouldBe("B1");
    }

    [Fact]
    public async Task CreateVersion_InManualMode_KeepsTheCodeWithinTheLimit_AndDoesNotAccumulateSuffixes()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var longCode = new string('R', 50);
        using var first = await client.PostAsJsonAsync(Routings, new { values = new JsonObject { ["code"] = longCode, ["name"] = "长编码", ["steps"] = new JsonArray(Step(scene.Turning)) } }, CancellationToken);
        first.StatusCode.ShouldBe(HttpStatusCode.Created, await first.Content.ReadAsStringAsync(CancellationToken));
        var firstId = (await first.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
        await SubmitAsync(client, firstId);

        using var second = await client.PostAsJsonAsync($"{Routings}/{firstId}/versions", new { }, CancellationToken);
        var v2 = (await second.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        var code = v2["values"]!["code"]!.GetValue<string>();
        code.Length.ShouldBeLessThanOrEqualTo(50);
        code.ShouldEndWith("-V2");

        await SubmitAsync(client, v2["id"]!.GetValue<Guid>());
        using var third = await client.PostAsJsonAsync($"{Routings}/{v2["id"]!.GetValue<Guid>()}/versions", new { }, CancellationToken);
        (await third.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["values"]!["code"]!.GetValue<string>().ShouldBe(code[..^3] + "-V3");
    }

    [Fact]
    public async Task Submit_WhenAMaterialAlreadyHasAnotherActiveRouting_IsRejectedUntilThatOneIsDeactivated()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var first = await CreateRoutingAsync(client, [scene.Product, scene.Semi], [Step(scene.Turning)], name: "甲路线");
        var firstId = first["id"]!.GetValue<Guid>();
        await SubmitAsync(client, firstId);

        // 另一条路线（另一个版本链）也要用 S-1：生效被拒，指出冲突的物料与路线
        var second = await CreateRoutingAsync(client, [scene.Other, scene.Semi], [Step(scene.Welding)], name: "乙路线");
        var secondId = second["id"]!.GetValue<Guid>();
        using var blocked = await client.PostAsJsonAsync($"{Routings}/{secondId}/submit", new { }, CancellationToken);
        var problem = await ReadProblemAsync(blocked, HttpStatusCode.BadRequest, "common.validation.failed");
        var conflicts = FieldErrors(problem);
        conflicts.Count.ShouldBe(1);
        conflicts[0].ShouldEndWith(".materialId:basedata.routing.material_conflict");
        var args = problem["errors"]![0]!["args"]!;
        args["material"]!.GetValue<string>().ShouldBe("S-1");
        args["routing"]!.GetValue<string>().ShouldBe(first["values"]!["code"]!.GetValue<string>());
        (await GetAsync(client, secondId))["values"]!["status"]!.GetValue<string>().ShouldBe("draft");

        // 让甲失效后即可生效；生效后物料的生效路线是乙
        using var deactivate = await client.PostAsJsonAsync($"{Routings}/{firstId}/deactivate", new { }, CancellationToken);
        deactivate.StatusCode.ShouldBe(HttpStatusCode.OK, await deactivate.Content.ReadAsStringAsync(CancellationToken));
        await SubmitAsync(client, secondId);
        (await client.GetFromJsonAsync<JsonObject>($"{Routings}/active-by-material/{scene.Semi}", CancellationToken))!["id"]!.GetValue<Guid>().ShouldBe(secondId);
        using var none = await client.GetAsync($"{Routings}/active-by-material/{scene.Product}", CancellationToken);
        none.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GenericRoutings_AreNotLimitedToOneActive()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var a = await CreateRoutingAsync(client, [], [Step(scene.Turning)], name: "通用甲");
        var b = await CreateRoutingAsync(client, [], [Step(scene.Welding)], name: "通用乙");

        await SubmitAsync(client, a["id"]!.GetValue<Guid>());
        await SubmitAsync(client, b["id"]!.GetValue<Guid>());

        (await GetAsync(client, a["id"]!.GetValue<Guid>()))["values"]!["status"]!.GetValue<string>().ShouldBe("active");
        (await GetAsync(client, b["id"]!.GetValue<Guid>()))["values"]!["status"]!.GetValue<string>().ShouldBe("active");
    }

    [Fact]
    public async Task Submit_ConcurrentActivationsForTheSameMaterial_LetExactlyOneWin()
    {
        // 两条互不相干的路线同时抢同一物料：数据库的部分唯一索引兜底，只有一条生效
        for (var round = 0; round < 3; round++)
        {
            using var client = NewClient();
            var scene = await SceneAsync(client);
            var a = await CreateRoutingAsync(client, [scene.Product], [Step(scene.Turning)], name: "并发甲");
            var b = await CreateRoutingAsync(client, [scene.Product], [Step(scene.Welding)], name: "并发乙");

            var responses = await Task.WhenAll(
                client.PostAsJsonAsync($"{Routings}/{a["id"]!.GetValue<Guid>()}/submit", new { }, CancellationToken),
                client.PostAsJsonAsync($"{Routings}/{b["id"]!.GetValue<Guid>()}/submit", new { }, CancellationToken));

            responses.Count(response => response.StatusCode == HttpStatusCode.OK).ShouldBe(1, string.Join(" | ", responses.Select(response => response.StatusCode.ToString())));
            foreach (var response in responses)
            {
                response.Dispose();
            }

            var statuses = new[] { a, b }.Select(async routing => (await GetAsync(client, routing["id"]!.GetValue<Guid>()))["values"]!["status"]!.GetValue<string>());
            (await Task.WhenAll(statuses)).Count(status => status == "active").ShouldBe(1);
        }
    }

    [Fact]
    public async Task Delete_OnlyDraft_AndCascadesTheRows()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var created = await CreateRoutingAsync(client, [scene.Product], [Step(scene.Turning)]);
        var id = created["id"]!.GetValue<Guid>();

        using var deleted = await client.DeleteAsync($"{Routings}/{id}", CancellationToken);
        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using var read = await client.GetAsync($"{Routings}/{id}", CancellationToken);
        read.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // 行随表头一起删掉，物料与工序不再被引用，可以删除
        using var processDeleted = await client.DeleteAsync($"{Processes}/{scene.Turning}", CancellationToken);
        processDeleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Process_UsedByARoutingStep_CannotBeDeleted_ButCanBeDisabled()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        await CreateRoutingAsync(client, [], [Step(scene.Turning)]);

        using var deleted = await client.DeleteAsync($"{Processes}/{scene.Turning}", CancellationToken);

        await ReadProblemAsync(deleted, HttpStatusCode.UnprocessableEntity, "common.record.referenced");
        await SetStatusAsync(client, Processes, scene.Turning, "disabled");
    }

    [Fact]
    public async Task Material_UsedByARouting_CannotChangeUnitOrBeDeleted()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        await CreateRoutingAsync(client, [scene.Product], [Step(scene.Turning)]);

        using var deleted = await client.DeleteAsync($"{Materials}/{scene.Product}", CancellationToken);
        await ReadProblemAsync(deleted, HttpStatusCode.UnprocessableEntity, "common.record.referenced");

        var other = await MaterialTestData.UnitAsync(client, CancellationToken, "BOX", "箱");
        var material = await client.GetFromJsonAsync<JsonObject>($"{Materials}/{scene.Product}", CancellationToken);
        using var changed = await client.PutAsJsonAsync($"{Materials}/{scene.Product}", new { version = material!["version"]!.GetValue<long>(), values = new JsonObject { ["uomId"] = other } }, CancellationToken);
        await ReadProblemAsync(changed, HttpStatusCode.UnprocessableEntity, "basedata.material.unit_locked");
    }

    [Fact]
    public async Task Actions_FollowTheStatus()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var created = await CreateRoutingAsync(client, [], [Step(scene.Turning)]);
        var id = created["id"]!.GetValue<Guid>();

        (await client.GetFromJsonAsync<JsonArray>($"{Routings}/{id}/actions", CancellationToken))!
            .Select(action => action!["action"]!.GetValue<string>()).ShouldBe(["submit"]);
        await SubmitAsync(client, id);
        (await client.GetFromJsonAsync<JsonArray>($"{Routings}/{id}/actions", CancellationToken))!
            .Select(action => action!["action"]!.GetValue<string>()).ShouldBe(["deactivate"]);
    }

    [Fact]
    public async Task ActionsByStatus_DoNotDependOnAnyRecord()
    {
        using var client = NewClient();

        (await client.GetFromJsonAsync<JsonArray>($"{Routings}/actions?status=draft", CancellationToken))!
            .Select(action => action!["action"]!.GetValue<string>()).ShouldBe(["submit"]);
        (await client.GetFromJsonAsync<JsonArray>($"{Routings}/actions?status=active", CancellationToken))!
            .Select(action => action!["action"]!.GetValue<string>()).ShouldBe(["deactivate"]);
        (await client.GetFromJsonAsync<JsonArray>($"{Routings}/actions?status=no_such_state", CancellationToken))!.ShouldBeEmpty();

        using var missing = await client.GetAsync($"{Routings}/actions", CancellationToken);
        missing.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task FormSchema_DescribesBothSubTables_AndTheComputedColumnIsReadOnly()
    {
        using var client = NewClient();

        var schema = await client.GetFromJsonAsync<JsonObject>("/api/kernel/form-schemas/basedata.routing?mode=create", CancellationToken);

        var details = schema!["details"]!.AsArray();
        details.Select(detail => detail!["key"]!.GetValue<string>()).ShouldBe(["materials", "steps"]);
        var stepColumns = details.Single(detail => detail!["key"]!.GetValue<string>() == "steps")!["fields"]!.AsArray();
        stepColumns.Single(field => field!["key"]!.GetValue<string>() == "standardHours")!["readonly"]!.GetValue<bool>().ShouldBeTrue();
        stepColumns.Single(field => field!["key"]!.GetValue<string>() == "seqNo")!["readonly"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    public async Task Approval_PassActivates_RejectReturnsToDraft_AndConflictingMaterialsBlockTheApproval()
    {
        using var admin = NewClient();
        var scene = await SceneAsync(admin);
        var approver = await EnableApprovalAsync(admin);

        // 通过 → 生效
        var first = await CreateRoutingAsync(admin, [scene.Product], [Step(scene.Turning)], name: "审批甲");
        var firstId = first["id"]!.GetValue<Guid>();
        var submitted = await SubmitAsync(admin, firstId);
        submitted["status"]!.GetValue<string>().ShouldBe("in_review");
        var instanceId = submitted["approvalInstanceId"]!.GetValue<Guid>();
        (await GetAsync(admin, firstId))["values"]!["status"]!.GetValue<string>().ShouldBe("in_review");
        await ActAsync(approver, instanceId, "approve");
        (await GetAsync(admin, firstId))["values"]!["status"]!.GetValue<string>().ShouldBe("active");

        // 驳回 → 回到草稿
        var second = await CreateRoutingAsync(admin, [scene.Other], [Step(scene.Welding)], name: "审批乙");
        var secondId = second["id"]!.GetValue<Guid>();
        var secondInstance = (await SubmitAsync(admin, secondId))["approvalInstanceId"]!.GetValue<Guid>();
        await ActAsync(approver, secondInstance, "reject");
        (await GetAsync(admin, secondId))["values"]!["status"]!.GetValue<string>().ShouldBe("draft");

        // 审核期间物料被另一条路线占用：同意时再校验，失败整体回滚，审批和单据都保持原状
        var third = await CreateRoutingAsync(admin, [scene.Semi], [Step(scene.Turning)], name: "审批丙");
        var thirdId = third["id"]!.GetValue<Guid>();
        var thirdInstance = (await SubmitAsync(admin, thirdId))["approvalInstanceId"]!.GetValue<Guid>();
        await SetApprovalEnabledAsync(admin, approver, enabled: false);
        var rival = await CreateRoutingAsync(admin, [scene.Semi], [Step(scene.Welding)], name: "抢占者");
        await SubmitAsync(admin, rival["id"]!.GetValue<Guid>());
        await ActAsync(approver, thirdInstance, "approve", HttpStatusCode.BadRequest);
        (await GetAsync(admin, thirdId))["values"]!["status"]!.GetValue<string>().ShouldBe("in_review");
    }

    private static JsonObject Step(Guid process, string? setup = null, string? unit = null, string? batch = "1", string? processingType = null, Guid? id = null)
    {
        var step = new JsonObject { ["processId"] = process, ["unitHours"] = unit ?? "1" };
        if (setup is not null)
        {
            step["setupHours"] = setup;
        }

        if (batch is not null)
        {
            step["standardBatch"] = batch;
        }

        if (processingType is not null)
        {
            step["processingType"] = processingType;
        }

        if (id is not null)
        {
            step["id"] = id;
        }

        return step;
    }

    private static string NewCode() => "RT-" + Guid.CreateVersion7().ToString("N")[^12..];

    private static Task<HttpResponseMessage> PostRoutingAsync(HttpClient client, IEnumerable<Guid> materials, IEnumerable<JsonObject> steps, string name = "主路线")
    {
        var values = new JsonObject
        {
            ["code"] = NewCode(),
            ["name"] = name,
            ["materials"] = new JsonArray([.. materials.Select(id => (JsonNode)new JsonObject { ["materialId"] = id })]),
            ["steps"] = new JsonArray([.. steps.Select(step => (JsonNode)step)]),
        };
        return client.PostAsJsonAsync(Routings, new { values }, CancellationToken);
    }

    private static async Task<JsonObject> CreateRoutingAsync(HttpClient client, IEnumerable<Guid> materials, IEnumerable<JsonObject> steps, string name = "主路线")
    {
        using var response = await PostRoutingAsync(client, materials, steps, name);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    private static async Task<JsonObject> GetAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<JsonObject>($"{Routings}/{id}", CancellationToken))!;

    private static async Task<JsonObject> SubmitAsync(HttpClient client, Guid id)
    {
        using var response = await client.PostAsJsonAsync($"{Routings}/{id}/submit", new { }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    /// <summary>通过修改接口切换物料 / 工序的启用状态（<c>status</c> 取 <c>active</c> / <c>disabled</c>）。</summary>
    private static async Task SetStatusAsync(HttpClient client, string resource, Guid id, string status)
    {
        var record = await client.GetFromJsonAsync<JsonObject>($"{resource}/{id}", CancellationToken);
        using var response = await client.PutAsJsonAsync($"{resource}/{id}", new { version = record!["version"]!.GetValue<long>(), values = new JsonObject { ["status"] = status } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    /// <summary>开启工艺路线的审批流（一个审批人的单节点），返回审批人的客户端。</summary>
    private async Task<HttpClient> EnableApprovalAsync(HttpClient admin)
    {
        var tenantId = _tenants[admin];
        var account = "U-" + Guid.CreateVersion7().ToString("N")[^20..];
        var phone = "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        using var created = await admin.PostAsJsonAsync("/api/basedata/users", new { values = new { account, name = "审批人", phone } }, CancellationToken);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(CancellationToken));
        var userId = (await created.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
        var approver = fixture.CreateClient(tenantId, userId);
        _approvers[approver] = userId;

        await SaveFlowAsync(admin, userId, enabled: true);
        return approver;
    }

    private Task SetApprovalEnabledAsync(HttpClient admin, HttpClient approver, bool enabled) =>
        SaveFlowAsync(admin, _approvers[approver], enabled);

    private static async Task SaveFlowAsync(HttpClient admin, Guid approverId, bool enabled)
    {
        var current = await admin.GetFromJsonAsync<JsonObject>($"{Approval}/flows/basedata.routing", CancellationToken);
        var version = current?["version"]?.GetValue<long>();
        var body = new JsonObject
        {
            ["isEnabled"] = enabled,
            ["nodes"] = new JsonArray(new JsonObject { ["kind"] = "user", ["signMode"] = "all", ["userIds"] = new JsonArray(JsonValue.Create(approverId)) }),
        };
        if (version is not null)
        {
            body["version"] = version;
        }

        using var save = await admin.PutAsJsonAsync($"{Approval}/flows/basedata.routing", body, CancellationToken);
        save.StatusCode.ShouldBe(HttpStatusCode.OK, await save.Content.ReadAsStringAsync(CancellationToken));
    }

    private static async Task ActAsync(HttpClient approver, Guid instanceId, string action, HttpStatusCode expected = HttpStatusCode.NoContent)
    {
        var todo = await approver.GetFromJsonAsync<JsonObject>($"{Approval}/tasks/todo", CancellationToken);
        var taskId = todo!["items"]!.AsArray().First(item => item!["instanceId"]!.GetValue<Guid>() == instanceId)!["id"]!.GetValue<Guid>();
        using var response = await approver.PostAsJsonAsync($"{Approval}/tasks/{taskId}/{action}", new { comment = "ok" }, CancellationToken);
        response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    private readonly Dictionary<HttpClient, Guid> _tenants = [];

    private readonly Dictionary<HttpClient, Guid> _approvers = [];

    /// <summary>新租户的管理客户端（放行一切权限），并登记其租户 ID 以便创建审批人。</summary>
    private HttpClient NewClient()
    {
        var tenantId = Guid.CreateVersion7();
        var client = fixture.CreateClient(tenantId);
        _tenants[client] = tenantId;
        return client;
    }

    /// <summary>该测试租户里的一组基础数据：物料 P-1 / S-1 / O-1（自制）、停用的物料；工序 OP-10 车削（自制）、OP-20 焊接（自制）、OP-30 外协热处理（委外）、停用的工序。</summary>
    private static async Task<Scene> SceneAsync(HttpClient client)
    {
        var pcs = await MaterialTestData.UnitAsync(client, CancellationToken);
        return new Scene(
            pcs,
            await MaterialAsync(client, "P-1", "成品", "self_made", pcs),
            await MaterialAsync(client, "S-1", "半成品", "self_made", pcs),
            await MaterialAsync(client, "O-1", "另一成品", "outsourced", pcs),
            await MaterialAsync(client, "X-1", "停用件", "self_made", pcs, "disabled"),
            await ProcessAsync(client, "OP-10", "车削", "self_made"),
            await ProcessAsync(client, "OP-20", "焊接", "self_made"),
            await ProcessAsync(client, "OP-30", "外协热处理", "outsourced"),
            await ProcessAsync(client, "OP-99", "停用工序", "self_made", "disabled"));
    }

    private static async Task<Guid> MaterialAsync(HttpClient client, string code, string name, string type, Guid uom, string status = "active")
    {
        using var response = await client.PostAsJsonAsync(Materials, new { values = new { code, name, materialType = type, uomId = uom, status } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
    }

    private static async Task<Guid> ProcessAsync(HttpClient client, string code, string name, string processingType, string? status = null)
    {
        using var response = await client.PostAsJsonAsync(Processes, new { values = new { code, name, processingType, status } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
    }

    private static async Task<JsonObject> ReadProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(status, body);
        var problem = JsonNode.Parse(body).ShouldBeOfType<JsonObject>();
        problem["code"]!.GetValue<string>().ShouldBe(code, body);
        return problem;
    }

    private static List<string> FieldErrors(JsonObject problem) =>
        [.. problem["errors"]!.AsArray().Select(error => $"{error!["field"]!.GetValue<string>()}:{error["code"]!.GetValue<string>()}")];

    private sealed record Scene(Guid Unit, Guid Product, Guid Semi, Guid Other, Guid DisabledMaterial, Guid Turning, Guid Welding, Guid Outsourcing, Guid DisabledProcess);
}
