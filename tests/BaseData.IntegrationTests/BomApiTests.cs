using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>BOM（F-B06，BE-211）：表头 + 明细的整单保存、业务校验、版本与状态、审批、多级展开与反查。</summary>
public class BomApiTests(BaseDataHostFixture fixture)
{
    private const string Boms = "/api/basedata/boms";
    private const string Materials = "/api/basedata/materials";
    private const string Approval = "/api/kernel/approval";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_EchoingTheFormDefaultStatus_Succeeds_ButAnyOtherStatusIsRejected()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var form = await client.GetFromJsonAsync<JsonObject>("/api/kernel/form-schemas/basedata.bom?mode=create", CancellationToken);
        form!["fields"]!.AsArray().Single(field => field!["key"]!.GetValue<string>() == "status")!["defaultValue"]!.GetValue<string>().ShouldBe("draft");

        JsonObject Body(string status) => new()
        {
            ["values"] = new JsonObject
            {
                ["code"] = "BOM-" + Guid.CreateVersion7().ToString("N")[^12..],
                ["parentMaterialId"] = scene.Parent,
                ["status"] = status,
                ["lines"] = new JsonArray(Line(scene.ChildA, "1")),
            },
        };

        using var echoed = await client.PostAsJsonAsync(Boms, Body("draft"), CancellationToken);
        echoed.StatusCode.ShouldBe(HttpStatusCode.Created, await echoed.Content.ReadAsStringAsync(CancellationToken));
        (await echoed.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["values"]!["status"]!.GetValue<string>().ShouldBe("draft");

        using var forged = await client.PostAsJsonAsync(Boms, Body("active"), CancellationToken);
        forged.IsSuccessStatusCode.ShouldBeFalse();
    }

    [Fact]
    public async Task Create_WithLines_ReturnsDraftWithRenumberedLinesAndDisplays()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);

        var created = await CreateBomAsync(client, scene.Parent, [Line(scene.ChildA, "2"), Line(scene.ChildB, "1.5", lossRate: "10", isKeyPart: true, remark: "关键")]);

        created["version"]!.GetValue<long>().ShouldBeGreaterThan(0);
        var values = created["values"]!;
        values["status"]!.GetValue<string>().ShouldBe("draft");
        values["versionNo"]!.GetValue<string>().ShouldBe("V1");
        values["code"]!.GetValue<string>().ShouldNotBeNullOrEmpty();
        var lines = values["lines"]!.AsArray();
        lines.Select(line => line!["lineNo"]!.GetValue<int>()).ShouldBe([1, 2]);
        lines[1]!["qty"]!.GetValue<string>().ShouldBe("1.5");
        lines[1]!["lossRate"]!.GetValue<string>().ShouldBe("10");
        lines[1]!["isKeyPart"]!.GetValue<bool>().ShouldBeTrue();
        lines[0]!["id"]!.GetValue<Guid>().ShouldNotBe(Guid.Empty);

        created["display"]!["parentMaterialId"]!.GetValue<string>().ShouldBe("P-1 成品");
        var firstId = lines[0]!["id"]!.GetValue<Guid>().ToString("D");
        created["detailDisplay"]!["lines"]![firstId]!["childMaterialId"]!.GetValue<string>().ShouldBe("A-1 子件A");
        var attrs = created["detailAttrs"]!["lines"]![firstId]!["childMaterialId"]!;
        attrs["scale"]!.GetValue<int>().ShouldBe(2);
        attrs["roundingRule"]!.GetValue<string>().ShouldBe("half_up");

        var read = await client.GetFromJsonAsync<JsonObject>($"{Boms}/{created["id"]!.GetValue<Guid>()}", CancellationToken);
        read!["values"]!["lines"]!.AsArray().Count.ShouldBe(2);
    }

    [Fact]
    public async Task Create_QuantityIsRoundedByTheChildUnit_AndZeroAfterRoundingIsRejected()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);

        var created = await CreateBomAsync(client, scene.Parent, [Line(scene.ChildA, "1.005")]); // 子件A 精度 2 位、四舍五入
        created["values"]!["lines"]![0]!["qty"]!.GetValue<string>().ShouldBe("1.01");

        using var tooSmall = await PostBomAsync(client, scene.Parent, [Line(scene.ChildA, "0.001")], versionNo: "V2");
        var problem = await ReadProblemAsync(tooSmall, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(problem).ShouldContain("lines[0].qty:basedata.bom.quantity_too_small");
    }

    [Fact]
    public async Task Create_ParentMustBeSelfMadeOrOutsourced_ChildMustBeEnabled_AndRowsAreReportedTogether()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);

        using var response = await PostBomAsync(client, scene.PurchasedMaterial, [Line(scene.ChildA, "1"), Line(scene.DisabledMaterial, "1"), Line(Guid.CreateVersion7(), "1")]);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        var errors = FieldErrors(problem);
        errors.ShouldContain("parentMaterialId:basedata.bom.invalid_parent");
        errors.ShouldContain("lines[1].childMaterialId:common.record.disabled");
        errors.ShouldContain("lines[2].childMaterialId:validation.reference_invalid");
        errors.ShouldNotContain(error => error.StartsWith("lines[0]", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Submit_ConcurrentActivationsThatWouldFormACycle_LetExactlyOneWin()
    {
        // A→B 与 B→A 两个草稿并发生效：结构锁让后到的读到先到的结果，只有一个能生效，不会留下生效的环
        for (var round = 0; round < 4; round++)
        {
            using var client = NewClient();
            var scene = await SceneAsync(client);
            var forward = await CreateBomAsync(client, scene.Parent, [Line(scene.SemiFinished, "1")]);
            var backward = await CreateBomAsync(client, scene.SemiFinished, [Line(scene.Parent, "1")]);

            var responses = await Task.WhenAll(
                client.PostAsJsonAsync($"{Boms}/{forward["id"]!.GetValue<Guid>()}/submit", new { }, CancellationToken),
                client.PostAsJsonAsync($"{Boms}/{backward["id"]!.GetValue<Guid>()}/submit", new { }, CancellationToken));

            responses.Count(response => response.StatusCode == HttpStatusCode.OK).ShouldBe(1, string.Join(" | ", responses.Select(response => response.StatusCode.ToString())));
            var failed = responses.Single(response => response.StatusCode != HttpStatusCode.OK);
            FieldErrors(JsonNode.Parse(await failed.Content.ReadAsStringAsync(CancellationToken))!.AsObject())
                .ShouldContain(error => error.EndsWith("basedata.bom.circular_reference", StringComparison.Ordinal));
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task CreateVersion_InManualMode_KeepsTheCodeWithinTheLimit_AndDoesNotAccumulateSuffixes()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var longCode = new string('B', 50);
        using var first = await client.PostAsJsonAsync(Boms, new { values = new JsonObject { ["code"] = longCode, ["parentMaterialId"] = scene.Parent, ["lines"] = new JsonArray(Line(scene.ChildA, "1")) } }, CancellationToken);
        first.StatusCode.ShouldBe(HttpStatusCode.Created, await first.Content.ReadAsStringAsync(CancellationToken));
        var firstId = (await first.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
        await SubmitAsync(client, firstId);

        using var second = await client.PostAsJsonAsync($"{Boms}/{firstId}/versions", new { }, CancellationToken);

        second.StatusCode.ShouldBe(HttpStatusCode.Created, await second.Content.ReadAsStringAsync(CancellationToken));
        var v2 = (await second.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        var code = v2["values"]!["code"]!.GetValue<string>();
        code.Length.ShouldBeLessThanOrEqualTo(50);
        code.ShouldEndWith("-V2");

        // 从 V2 再建 V3：去掉「-V2」再接「-V3」，而不是「…-V2-V3」
        await SubmitAsync(client, v2["id"]!.GetValue<Guid>());
        using var third = await client.PostAsJsonAsync($"{Boms}/{v2["id"]!.GetValue<Guid>()}/versions", new { }, CancellationToken);
        third.StatusCode.ShouldBe(HttpStatusCode.Created, await third.Content.ReadAsStringAsync(CancellationToken));
        var v3Code = (await third.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["values"]!["code"]!.GetValue<string>();
        v3Code.ShouldBe(code[..^3] + "-V3");
    }

    [Fact]
    public async Task Expand_AppliesTheRootQuantityBeforeRounding()
    {
        // 0.000001 × (1 + 50%) = 0.0000015；基数 100 → 0.00015。先舍入再乘会得到 0.0002
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var micro = await MaterialTestData.UnitAsync(client, CancellationToken, "UG", "微克", scale: 6);
        var tiny = await MaterialAsync(client, "T-1", "微量件", "purchased", micro);
        var created = await CreateBomAsync(client, scene.Parent, [Line(tiny, "0.000001", lossRate: "50")]);

        var expanded = await client.GetFromJsonAsync<JsonObject>($"{Boms}/{created["id"]!.GetValue<Guid>()}/expand?quantity=100", CancellationToken);

        expanded!["nodes"]!.AsArray().Single()!["cumulativeQty"]!.GetValue<string>().ShouldBe("0.00015");
    }

    [Fact]
    public async Task Lines_ShowTheLabelsOfCustomReferenceFields()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        using var field = await client.PostAsJsonAsync("/api/kernel/business-objects/basedata.bom_line/fields", new { code = "aux_unit", type = "reference", referenceObject = "basedata.unit", name = "辅助单位" }, CancellationToken);
        field.StatusCode.ShouldBe(HttpStatusCode.Created, await field.Content.ReadAsStringAsync(CancellationToken));
        var kg = await MaterialTestData.UnitAsync(client, CancellationToken, "KG", "千克", 3);
        var line = Line(scene.ChildA, "1");
        line["ext"] = new JsonObject { ["aux_unit"] = kg };

        var created = await CreateBomAsync(client, scene.Parent, [line]);

        var rowId = created["values"]!["lines"]![0]!["id"]!.GetValue<Guid>().ToString("D");
        var display = created["detailDisplay"]!["lines"]![rowId]!;
        display["ext.aux_unit"]!.GetValue<string>().ShouldBe("千克");
        display["childMaterialId"]!.GetValue<string>().ShouldBe("A-1 子件A");
    }

    [Fact]
    public async Task Update_ClearingTheLossRate_ResetsItToZero_WhileOmittingKeepsIt()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var created = await CreateBomAsync(client, scene.Parent, [Line(scene.ChildA, "2", lossRate: "10")]);
        var id = created["id"]!.GetValue<Guid>();
        var rowId = created["values"]!["lines"]![0]!["id"]!.GetValue<Guid>();

        // 行里没有 lossRate：沿用原值
        using var omitted = await client.PutAsJsonAsync($"{Boms}/{id}", new { version = created["version"]!.GetValue<long>(), values = new JsonObject { ["lines"] = new JsonArray(Line(scene.ChildA, "3", id: rowId)) } }, CancellationToken);
        omitted.StatusCode.ShouldBe(HttpStatusCode.OK, await omitted.Content.ReadAsStringAsync(CancellationToken));
        var afterOmit = (await omitted.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        afterOmit["values"]!["lines"]![0]!["lossRate"]!.GetValue<string>().ShouldBe("10");

        // 显式清空：按 0 保存
        var cleared = Line(scene.ChildA, "3", id: rowId);
        cleared["lossRate"] = null;
        using var response = await client.PutAsJsonAsync($"{Boms}/{id}", new { version = afterOmit["version"]!.GetValue<long>(), values = new JsonObject { ["lines"] = new JsonArray(cleared) } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        var updated = (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        updated["values"]!["lines"]![0]!["lossRate"]!.GetValue<string>().ShouldBe("0");
    }

    [Fact]
    public async Task Expand_WhenCumulativeQuantityIsBeyondRange_ReturnsAControlledError()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var created = await CreateBomAsync(client, scene.Parent, [Line(scene.ChildA, "999999999999")]);

        using var response = await client.GetAsync($"{Boms}/{created["id"]!.GetValue<Guid>()}/expand?quantity=999999999999", CancellationToken);

        await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity, "basedata.bom.quantity_overflow");
        using var fine = await client.GetAsync($"{Boms}/{created["id"]!.GetValue<Guid>()}/expand?quantity=1000", CancellationToken);
        fine.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Create_And_Submit_RequireTheParentMaterialToBeEnabled()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var pcs = await MaterialTestData.UnitAsync(client, CancellationToken);
        var disabledParent = await MaterialAsync(client, "D-1", "停用成品", "self_made", pcs, "disabled");

        using var response = await PostBomAsync(client, disabledParent, [Line(scene.ChildA, "1")]);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(problem).ShouldBe(["parentMaterialId:common.record.disabled"]);

        // 已保存的草稿，父项之后被停用：提交（生效前再校验）同样被拒
        var created = await CreateBomAsync(client, scene.Parent, [Line(scene.ChildA, "1")]);
        await SetMaterialStatusAsync(client, scene.Parent, "disabled");
        using var submit = await client.PostAsJsonAsync($"{Boms}/{created["id"]!.GetValue<Guid>()}/submit", new { }, CancellationToken);
        var submitProblem = await ReadProblemAsync(submit, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(submitProblem).ShouldContain("parentMaterialId:common.record.disabled");
    }

    [Fact]
    public async Task Create_WithoutLines_IsRejected_AndUnknownColumnsAreRejected()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);

        using var noLines = await PostBomAsync(client, scene.Parent, []);
        var problem = await ReadProblemAsync(noLines, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(problem).ShouldContain("lines:validation.min_rows");

        using var unknown = await client.PostAsJsonAsync(Boms, new { values = new JsonObject { ["code"] = "BOM-X", ["parentMaterialId"] = scene.Parent, ["lines"] = new JsonArray(new JsonObject { ["childMaterialId"] = scene.ChildA, ["qty"] = "1", ["bogus"] = 1 }) } }, CancellationToken);
        await ReadProblemAsync(unknown, HttpStatusCode.UnprocessableEntity, "perm.field.readonly");
    }

    [Fact]
    public async Task Create_DirectSelfReference_ReturnsCircularPath()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);

        using var response = await PostBomAsync(client, scene.Parent, [Line(scene.Parent, "1")]);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        var error = problem["errors"]!.AsArray().Single(item => item!["code"]!.GetValue<string>() == "basedata.bom.circular_reference")!;
        error["field"]!.GetValue<string>().ShouldBe("lines[0].childMaterialId");
        error["args"]!["path"]!.GetValue<string>().ShouldBe("P-1 → P-1");
    }

    [Fact]
    public async Task Create_IndirectCircularReference_ReturnsPath()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        // P-1 用 S-1，S-1 用 P-1 会形成循环；先让 P-1 → S-1 生效，再保存 S-1 → P-1
        var first = await CreateBomAsync(client, scene.Parent, [Line(scene.SemiFinished, "1")]);
        await SubmitAsync(client, first["id"]!.GetValue<Guid>());

        using var response = await PostBomAsync(client, scene.SemiFinished, [Line(scene.ChildA, "1"), Line(scene.Parent, "1")]);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        var error = problem["errors"]!.AsArray().Single(item => item!["code"]!.GetValue<string>() == "basedata.bom.circular_reference")!;
        error["field"]!.GetValue<string>().ShouldBe("lines[1].childMaterialId");
        error["args"]!["path"]!.GetValue<string>().ShouldBe("S-1 → P-1 → S-1");
    }

    [Fact]
    public async Task Update_Draft_AppliesLineChangesByIdAndRenumbers()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var created = await CreateBomAsync(client, scene.Parent, [Line(scene.ChildA, "2"), Line(scene.ChildB, "3")]);
        var id = created["id"]!.GetValue<Guid>();
        var lines = created["values"]!["lines"]!.AsArray();
        var (firstId, secondId) = (lines[0]!["id"]!.GetValue<Guid>(), lines[1]!["id"]!.GetValue<Guid>());

        // 删除第二行、修改第一行的用量、新增一行并放到最前
        using var response = await client.PutAsJsonAsync($"{Boms}/{id}", new
        {
            version = created["version"]!.GetValue<long>(),
            values = new JsonObject
            {
                ["remark"] = "改过",
                ["lines"] = new JsonArray(
                    Line(scene.SemiFinished, "4"),
                    Line(scene.ChildA, "5", id: firstId, lineNo: 1)),
            },
        }, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        var updated = (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        updated["values"]!["remark"]!.GetValue<string>().ShouldBe("改过");
        var rows = updated["values"]!["lines"]!.AsArray();
        rows.Select(row => row!["lineNo"]!.GetValue<int>()).ShouldBe([1, 2]);
        rows.Select(row => row!["childMaterialId"]!.GetValue<Guid>()).ShouldBe([scene.SemiFinished, scene.ChildA]);
        rows[1]!["id"]!.GetValue<Guid>().ShouldBe(firstId);
        rows[1]!["qty"]!.GetValue<string>().ShouldBe("5");
        rows.Select(row => row!["id"]!.GetValue<Guid>()).ShouldNotContain(secondId);
        updated["version"]!.GetValue<long>().ShouldNotBe(created["version"]!.GetValue<long>());

        // 提交的行 id 不属于本单据：该行报 validation.row_unknown
        using var foreign = await client.PutAsJsonAsync($"{Boms}/{id}", new
        {
            version = updated["version"]!.GetValue<long>(),
            values = new JsonObject { ["lines"] = new JsonArray(Line(scene.ChildA, "1", id: Guid.CreateVersion7())) },
        }, CancellationToken);
        var problem = await ReadProblemAsync(foreign, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(problem).ShouldContain("lines[0]:validation.row_unknown");
    }

    [Fact]
    public async Task Update_WithStaleVersion_ReturnsConflict_AndWithoutLinesKeepsThem()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var created = await CreateBomAsync(client, scene.Parent, [Line(scene.ChildA, "2")]);
        var id = created["id"]!.GetValue<Guid>();
        var version = created["version"]!.GetValue<long>();

        using var headerOnly = await client.PutAsJsonAsync($"{Boms}/{id}", new { version, values = new JsonObject { ["remark"] = "只改表头" } }, CancellationToken);
        headerOnly.StatusCode.ShouldBe(HttpStatusCode.OK, await headerOnly.Content.ReadAsStringAsync(CancellationToken));
        var updated = (await headerOnly.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        updated["values"]!["lines"]!.AsArray().Count.ShouldBe(1);

        using var stale = await client.PutAsJsonAsync($"{Boms}/{id}", new { version, values = new JsonObject { ["remark"] = "过期" } }, CancellationToken);
        await ReadProblemAsync(stale, HttpStatusCode.Conflict, "common.concurrency.conflict");

        using var missing = await client.PutAsJsonAsync($"{Boms}/{id}", new { values = new JsonObject { ["remark"] = "没带版本" } }, CancellationToken);
        missing.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await missing.Content.ReadAsStringAsync(CancellationToken));
    }

    [Fact]
    public async Task Submit_WithoutApproval_ActivatesAndLocksTheBom_AndNewVersionReplacesTheOldOne()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var v1 = await CreateBomAsync(client, scene.Parent, [Line(scene.ChildA, "2")]);
        var v1Id = v1["id"]!.GetValue<Guid>();

        var submitted = await SubmitAsync(client, v1Id);
        submitted["status"]!.GetValue<string>().ShouldBe("active");
        submitted["approvalInstanceId"].ShouldBeNull();

        // 已生效：不能改、不能删
        using var edit = await client.PutAsJsonAsync($"{Boms}/{v1Id}", new { version = (await GetAsync(client, v1Id))["version"]!.GetValue<long>(), values = new JsonObject { ["remark"] = "x" } }, CancellationToken);
        await ReadProblemAsync(edit, HttpStatusCode.UnprocessableEntity, "basedata.bom.version_locked");
        using var delete = await client.DeleteAsync($"{Boms}/{v1Id}", CancellationToken);
        await ReadProblemAsync(delete, HttpStatusCode.UnprocessableEntity, "basedata.bom.not_deletable");

        // 新建版本：复制为草稿，版本号取下一个空闲的
        using var versionResponse = await client.PostAsJsonAsync($"{Boms}/{v1Id}/versions", new { }, CancellationToken);
        versionResponse.StatusCode.ShouldBe(HttpStatusCode.Created, await versionResponse.Content.ReadAsStringAsync(CancellationToken));
        var v2 = (await versionResponse.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        var v2Id = v2["id"]!.GetValue<Guid>();
        v2["values"]!["status"]!.GetValue<string>().ShouldBe("draft");
        v2["values"]!["versionNo"]!.GetValue<string>().ShouldBe("V2");
        v2["values"]!["code"]!.GetValue<string>().ShouldNotBe(v1["values"]!["code"]!.GetValue<string>());
        v2["values"]!["lines"]!.AsArray().Single()!["qty"]!.GetValue<string>().ShouldBe("2");

        // 新版生效，旧版自动失效；同一父项始终只有一个生效的 BOM
        (await SubmitAsync(client, v2Id))["status"]!.GetValue<string>().ShouldBe("active");
        (await GetAsync(client, v1Id))["values"]!["status"]!.GetValue<string>().ShouldBe("inactive");
        (await GetAsync(client, v2Id))["values"]!["status"]!.GetValue<string>().ShouldBe("active");

        // 已失效的也可以再建版本；草稿不行
        using var fromInactive = await client.PostAsJsonAsync($"{Boms}/{v1Id}/versions", new { versionNo = "V3" }, CancellationToken);
        fromInactive.StatusCode.ShouldBe(HttpStatusCode.Created, await fromInactive.Content.ReadAsStringAsync(CancellationToken));
        var v3Id = (await fromInactive.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
        using var fromDraft = await client.PostAsJsonAsync($"{Boms}/{v3Id}/versions", new { }, CancellationToken);
        await ReadProblemAsync(fromDraft, HttpStatusCode.UnprocessableEntity, "basedata.bom.cannot_create_version");

        // 版本号在同一父项下唯一
        using var duplicate = await PostBomAsync(client, scene.Parent, [Line(scene.ChildA, "1")], versionNo: "V1");
        var problem = await ReadProblemAsync(duplicate, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(problem).ShouldContain("versionNo:basedata.bom.version_duplicated");

        // 失效
        using var deactivate = await client.PostAsJsonAsync($"{Boms}/{v2Id}/deactivate", new { }, CancellationToken);
        deactivate.StatusCode.ShouldBe(HttpStatusCode.OK, await deactivate.Content.ReadAsStringAsync(CancellationToken));
        (await GetAsync(client, v2Id))["values"]!["status"]!.GetValue<string>().ShouldBe("inactive");
    }

    [Fact]
    public async Task Delete_Draft_RemovesTheBomWithItsLines()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var created = await CreateBomAsync(client, scene.Parent, [Line(scene.ChildA, "2")]);
        var id = created["id"]!.GetValue<Guid>();

        using var delete = await client.DeleteAsync($"{Boms}/{id}", CancellationToken);

        delete.StatusCode.ShouldBe(HttpStatusCode.NoContent, await delete.Content.ReadAsStringAsync(CancellationToken));
        using var read = await client.GetAsync($"{Boms}/{id}", CancellationToken);
        read.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Submit_FailsWhenAChildWasDisabledAfterSaving()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var created = await CreateBomAsync(client, scene.Parent, [Line(scene.ChildA, "2")]);
        await SetMaterialStatusAsync(client, scene.ChildA, "disabled");

        using var submit = await client.PostAsJsonAsync($"{Boms}/{created["id"]!.GetValue<Guid>()}/submit", new { }, CancellationToken);

        var problem = await ReadProblemAsync(submit, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(problem).ShouldContain("lines[0].childMaterialId:common.record.disabled");
        (await GetAsync(client, created["id"]!.GetValue<Guid>()))["values"]!["status"]!.GetValue<string>().ShouldBe("draft");
    }

    [Fact]
    public async Task Approval_Approve_ActivatesTheBom_AndReplacesTheOldVersion()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var approver = await EnableApprovalAsync(client);

        var v1 = await CreateBomAsync(client, scene.Parent, [Line(scene.ChildA, "2")]);
        var v1Id = v1["id"]!.GetValue<Guid>();
        var first = await SubmitAsync(client, v1Id);
        first["status"]!.GetValue<string>().ShouldBe("in_review");
        first["approvalStatus"]!.GetValue<string>().ShouldBe("pending");
        (await GetAsync(client, v1Id))["values"]!["status"]!.GetValue<string>().ShouldBe("in_review");

        // 审核中不能改
        using var edit = await client.PutAsJsonAsync($"{Boms}/{v1Id}", new { version = (await GetAsync(client, v1Id))["version"]!.GetValue<long>(), values = new JsonObject { ["remark"] = "x" } }, CancellationToken);
        await ReadProblemAsync(edit, HttpStatusCode.UnprocessableEntity, "basedata.bom.version_locked");

        await ActAsync(approver, first["approvalInstanceId"]!.GetValue<Guid>(), "approve");
        (await GetAsync(client, v1Id))["values"]!["status"]!.GetValue<string>().ShouldBe("active");

        // 新版走审批通过：旧版失效
        using var versionResponse = await client.PostAsJsonAsync($"{Boms}/{v1Id}/versions", new { }, CancellationToken);
        var v2Id = (await versionResponse.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
        var second = await SubmitAsync(client, v2Id);
        await ActAsync(approver, second["approvalInstanceId"]!.GetValue<Guid>(), "approve");
        (await GetAsync(client, v2Id))["values"]!["status"]!.GetValue<string>().ShouldBe("active");
        (await GetAsync(client, v1Id))["values"]!["status"]!.GetValue<string>().ShouldBe("inactive");
    }

    [Fact]
    public async Task Approval_RejectOrWithdraw_ReturnsTheBomToDraft_AndItCanBeSubmittedAgain()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var approver = await EnableApprovalAsync(client);
        var created = await CreateBomAsync(client, scene.Parent, [Line(scene.ChildA, "2")]);
        var id = created["id"]!.GetValue<Guid>();

        var rejected = await SubmitAsync(client, id);
        await ActAsync(approver, rejected["approvalInstanceId"]!.GetValue<Guid>(), "reject");
        (await GetAsync(client, id))["values"]!["status"]!.GetValue<string>().ShouldBe("draft");

        var withdrawn = await SubmitAsync(client, id);
        using var withdraw = await client.PostAsync($"{Approval}/instances/{withdrawn["approvalInstanceId"]!.GetValue<Guid>()}/withdraw", null, CancellationToken);
        withdraw.StatusCode.ShouldBe(HttpStatusCode.NoContent, await withdraw.Content.ReadAsStringAsync(CancellationToken));
        (await GetAsync(client, id))["values"]!["status"]!.GetValue<string>().ShouldBe("draft");

        var again = await SubmitAsync(client, id);
        again["status"]!.GetValue<string>().ShouldBe("in_review");
    }

    [Fact]
    public async Task Approval_CallbackFailure_RollsTheApprovalBack()
    {
        // 审批期间另一个 BOM 让这个 BOM 形成循环：通过时生效前再校验失败，审批与单据都保持原状
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var approver = await EnableApprovalAsync(client);
        var parentBom = await CreateBomAsync(client, scene.Parent, [Line(scene.SemiFinished, "1")]);
        var submitted = await SubmitAsync(client, parentBom["id"]!.GetValue<Guid>());

        // 审批流关闭的另一路：直接让 S-1 → P-1 的 BOM 先生效（审批开关对象级，这里临时关闭流程）
        await SetApprovalEnabledAsync(client, approver, false);
        var reverse = await CreateBomAsync(client, scene.SemiFinished, [Line(scene.ChildA, "1")]);
        await SubmitAsync(client, reverse["id"]!.GetValue<Guid>()); // S-1 → A-1 生效，不成环
        // 再让 S-1 的草稿新版指向 P-1：此时 P-1 的待审批 BOM 尚未生效，不成环 → 直接生效；随后审批 P-1 → S-1 通过时发现 S-1 → P-1 已生效
        var newVersion = await client.PostAsJsonAsync($"{Boms}/{reverse["id"]!.GetValue<Guid>()}/versions", new { }, CancellationToken);
        var newVersionBom = (await newVersion.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        using var repoint = await client.PutAsJsonAsync($"{Boms}/{newVersionBom["id"]!.GetValue<Guid>()}", new
        {
            version = newVersionBom["version"]!.GetValue<long>(),
            values = new JsonObject { ["lines"] = new JsonArray(Line(scene.Parent, "1")) },
        }, CancellationToken);
        repoint.StatusCode.ShouldBe(HttpStatusCode.OK, await repoint.Content.ReadAsStringAsync(CancellationToken));
        (await SubmitAsync(client, newVersionBom["id"]!.GetValue<Guid>()))["status"]!.GetValue<string>().ShouldBe("active");

        await ActAsync(approver, submitted["approvalInstanceId"]!.GetValue<Guid>(), "approve", HttpStatusCode.BadRequest);
        (await GetAsync(client, parentBom["id"]!.GetValue<Guid>()))["values"]!["status"]!.GetValue<string>().ShouldBe("in_review");
    }

    [Fact]
    public async Task Expand_ReturnsTheMultiLevelStructureWithCumulativeQuantities()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        // P-1: 2×S-1 + 1×A-1；S-1: 3×A-1（损耗 10%）+ 1×B-1
        var semi = await CreateBomAsync(client, scene.SemiFinished, [Line(scene.ChildA, "3", lossRate: "10"), Line(scene.ChildB, "1")]);
        await SubmitAsync(client, semi["id"]!.GetValue<Guid>());
        var top = await CreateBomAsync(client, scene.Parent, [Line(scene.SemiFinished, "2"), Line(scene.ChildA, "1")]);
        await SubmitAsync(client, top["id"]!.GetValue<Guid>());
        var topId = top["id"]!.GetValue<Guid>();

        var expanded = await client.GetFromJsonAsync<JsonObject>($"{Boms}/{topId}/expand?quantity=10", CancellationToken);

        expanded!["parentMaterialCode"]!.GetValue<string>().ShouldBe("P-1");
        expanded["quantity"]!.GetValue<string>().ShouldBe("10");
        var nodes = expanded["nodes"]!.AsArray();
        nodes.Select(node => $"{node!["key"]!.GetValue<string>()}|{node["materialCode"]!.GetValue<string>()}|{node["level"]!.GetValue<int>()}")
            .ShouldBe(["1|S-1|1", "1.1|A-1|2", "1.2|B-1|2", "2|A-1|1"]);
        nodes[1]!["parentKey"]!.GetValue<string>().ShouldBe("1");
        nodes[0]!["parentKey"].ShouldBeNull();
        nodes[0]!["hasChildren"]!.GetValue<bool>().ShouldBeTrue();
        nodes[1]!["hasChildren"]!.GetValue<bool>().ShouldBeFalse();
        // 累计用量：10 × 2 × 3 × 1.1 = 66（子件A 精度 2 位）；S-1 本身 = 20；B-1 = 10 × 2 × 1 = 20；直接用的 A-1 = 10
        nodes.Select(node => node!["cumulativeQty"]!.GetValue<string>()).ShouldBe(["20", "66", "20", "10"]);
        nodes[1]!["qty"]!.GetValue<string>().ShouldBe("3");
        nodes[1]!["lossRate"]!.GetValue<string>().ShouldBe("10");

        // 层级限制：只展开一层，S-1 标记为被截断
        var limited = await client.GetFromJsonAsync<JsonObject>($"{Boms}/{topId}/expand?levels=1", CancellationToken);
        var limitedNodes = limited!["nodes"]!.AsArray();
        limitedNodes.Count.ShouldBe(2);
        limitedNodes[0]!["truncated"]!.GetValue<bool>().ShouldBeTrue();
        limitedNodes[1]!["truncated"]!.GetValue<bool>().ShouldBeFalse();

        using var tooDeep = await client.GetAsync($"{Boms}/{topId}/expand?levels=99", CancellationToken);
        tooDeep.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task WhereUsed_ListsDirectAndHigherLevelUsers()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var semi = await CreateBomAsync(client, scene.SemiFinished, [Line(scene.ChildA, "3"), Line(scene.ChildB, "1")]);
        await SubmitAsync(client, semi["id"]!.GetValue<Guid>());
        var top = await CreateBomAsync(client, scene.Parent, [Line(scene.SemiFinished, "2")]);
        await SubmitAsync(client, top["id"]!.GetValue<Guid>());

        var direct = await client.GetFromJsonAsync<JsonObject>($"{Boms}/where-used/{scene.ChildA}", CancellationToken);
        direct!["total"]!.GetValue<long>().ShouldBe(1);
        var item = direct["items"]!.AsArray().Single()!;
        item["parentMaterialCode"]!.GetValue<string>().ShouldBe("S-1");
        item["level"]!.GetValue<int>().ShouldBe(1);
        item["qty"]!.GetValue<string>().ShouldBe("3");

        var multi = await client.GetFromJsonAsync<JsonObject>($"{Boms}/where-used/{scene.ChildA}?levels=3", CancellationToken);
        multi!["items"]!.AsArray().Select(row => $"{row!["level"]!.GetValue<int>()}:{row["parentMaterialCode"]!.GetValue<string>()}").ShouldBe(["1:S-1", "2:P-1"]);

        // 状态筛选只作用于第一层
        var none = await client.GetFromJsonAsync<JsonObject>($"{Boms}/where-used/{scene.ChildA}?status=draft", CancellationToken);
        none!["total"]!.GetValue<long>().ShouldBe(0);

        using var unknownMaterial = await client.GetAsync($"{Boms}/where-used/{Guid.CreateVersion7()}", CancellationToken);
        unknownMaterial.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Material_ReferencedByBom_CannotChangeUnitOrBeDeleted()
    {
        // ADR 0032 #7：BOM 接入后物料的单位被锁定、物料不可删除
        using var client = NewClient();
        var scene = await SceneAsync(client);
        await CreateBomAsync(client, scene.Parent, [Line(scene.ChildA, "2")]);
        var otherUnit = await MaterialTestData.UnitAsync(client, CancellationToken, "BOX", "箱");

        var childA = await client.GetFromJsonAsync<JsonObject>($"{Materials}/{scene.ChildA}", CancellationToken);
        using var change = await client.PutAsJsonAsync($"{Materials}/{scene.ChildA}", new { version = childA!["version"]!.GetValue<long>(), values = new JsonObject { ["uomId"] = otherUnit } }, CancellationToken);
        await ReadProblemAsync(change, HttpStatusCode.UnprocessableEntity, "basedata.material.unit_locked");

        using var deleteChild = await client.DeleteAsync($"{Materials}/{scene.ChildA}", CancellationToken);
        await ReadProblemAsync(deleteChild, HttpStatusCode.UnprocessableEntity, "common.record.referenced");
        using var deleteParent = await client.DeleteAsync($"{Materials}/{scene.Parent}", CancellationToken);
        await ReadProblemAsync(deleteParent, HttpStatusCode.UnprocessableEntity, "common.record.referenced");
    }

    [Fact]
    public async Task MaterialLookup_ReturnsOnlyEnabledMaterialsWithUnitAttrs()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);

        var lookup = await client.GetFromJsonAsync<JsonObject>($"{Materials}/lookup?keyword=子件", CancellationToken);

        var items = lookup!["items"]!.AsArray();
        items.Select(item => item!["label"]!.GetValue<string>()).ShouldBe(["A-1 子件A", "B-1 子件B"]);
        items[0]!["attrs"]!["scale"]!.GetValue<int>().ShouldBe(2);
        items[0]!["attrs"]!["roundingRule"]!.GetValue<string>().ShouldBe("half_up");
        items[0]!["attrs"]!["uomName"]!.GetValue<string>().ShouldBe("千克");

        var disabled = await client.GetFromJsonAsync<JsonObject>($"{Materials}/lookup?keyword=停用", CancellationToken);
        disabled!["items"]!.AsArray().ShouldBeEmpty();
        _ = scene;
    }

    [Fact]
    public async Task FormSchema_IncludesTheLinesSubTableWithUnitDrivenQuantity()
    {
        using var client = NewClient();

        var schema = await client.GetFromJsonAsync<JsonObject>("/api/kernel/form-schemas/basedata.bom?mode=create", CancellationToken);

        var detail = schema!["details"]!.AsArray().Single()!;
        detail["key"]!.GetValue<string>().ShouldBe("lines");
        detail["objectCode"]!.GetValue<string>().ShouldBe("basedata.bom_line");
        detail["minRows"]!.GetValue<int>().ShouldBe(1);
        var columns = detail["fields"]!.AsArray();
        columns.Select(column => column!["key"]!.GetValue<string>()).ShouldBe(["lineNo", "childMaterialId", "qty", "lossRate", "isKeyPart", "remark"]);
        columns[0]!["readonly"]!.GetValue<bool>().ShouldBeTrue();
        columns[2]!["quantity"]!["unitFrom"]!.GetValue<string>().ShouldBe("row.childMaterialId");
        schema["fields"]!.AsArray().Single(field => field!["key"]!.GetValue<string>() == "status")!["readonly"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    public async Task List_FiltersByStatus_AndShowsParentDisplay()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var active = await CreateBomAsync(client, scene.Parent, [Line(scene.ChildA, "1")]);
        await SubmitAsync(client, active["id"]!.GetValue<Guid>());
        await CreateBomAsync(client, scene.SemiFinished, [Line(scene.ChildB, "1")]);

        using var response = await client.PostAsJsonAsync($"{Boms}/query", new { filters = new[] { new { field = "status", @operator = "eq", value = "active" } } }, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        var result = (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        var row = result["items"]!.AsArray().Single()!;
        row["values"]!["versionNo"]!.GetValue<string>().ShouldBe("V1");
        row["display"]!["parentMaterialId"]!.GetValue<string>().ShouldBe("P-1 成品");
        row["values"]!.AsObject().ContainsKey("lines").ShouldBeFalse();
    }

    [Fact]
    public async Task Actions_ReflectTheCurrentStatus()
    {
        using var client = NewClient();
        var scene = await SceneAsync(client);
        var created = await CreateBomAsync(client, scene.Parent, [Line(scene.ChildA, "1")]);
        var id = created["id"]!.GetValue<Guid>();

        var draft = await client.GetFromJsonAsync<JsonArray>($"{Boms}/{id}/actions", CancellationToken);
        draft!.Select(action => action!["action"]!.GetValue<string>()).ShouldBe(["submit"]);

        await SubmitAsync(client, id);
        var active = await client.GetFromJsonAsync<JsonArray>($"{Boms}/{id}/actions", CancellationToken);
        active!.Select(action => action!["action"]!.GetValue<string>()).ShouldBe(["deactivate"]);
    }

    [Fact]
    public async Task ActionsByStatus_DoNotDependOnAnyRecord()
    {
        using var client = NewClient();

        (await client.GetFromJsonAsync<JsonArray>($"{Boms}/actions?status=draft", CancellationToken))!
            .Select(action => action!["action"]!.GetValue<string>()).ShouldBe(["submit"]);
        (await client.GetFromJsonAsync<JsonArray>($"{Boms}/actions?status=active", CancellationToken))!
            .Select(action => action!["action"]!.GetValue<string>()).ShouldBe(["deactivate"]);
        (await client.GetFromJsonAsync<JsonArray>($"{Boms}/actions?status=no_such_state", CancellationToken))!.ShouldBeEmpty();

        using var missing = await client.GetAsync($"{Boms}/actions", CancellationToken);
        missing.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    private static JsonObject Line(Guid child, string qty, string? lossRate = null, bool? isKeyPart = null, string? remark = null, Guid? id = null, int? lineNo = null)
    {
        var line = new JsonObject { ["childMaterialId"] = child, ["qty"] = qty };
        if (id is not null)
        {
            line["id"] = id;
        }

        if (lossRate is not null)
        {
            line["lossRate"] = lossRate;
        }

        if (isKeyPart is not null)
        {
            line["isKeyPart"] = isKeyPart;
        }

        if (remark is not null)
        {
            line["remark"] = remark;
        }

        if (lineNo is not null)
        {
            line["lineNo"] = lineNo;
        }

        return line;
    }

    private static Task<HttpResponseMessage> PostBomAsync(HttpClient client, Guid parent, IEnumerable<JsonObject> lines, string? versionNo = null)
    {
        var values = new JsonObject { ["code"] = "BOM-" + Guid.CreateVersion7().ToString("N")[^12..], ["parentMaterialId"] = parent, ["lines"] = new JsonArray([.. lines.Select(line => (JsonNode)line)]) };
        if (versionNo is not null)
        {
            values["versionNo"] = versionNo;
        }

        return client.PostAsJsonAsync(Boms, new { values }, CancellationToken);
    }

    private static async Task<JsonObject> CreateBomAsync(HttpClient client, Guid parent, IEnumerable<JsonObject> lines, string? versionNo = null)
    {
        using var response = await PostBomAsync(client, parent, lines, versionNo);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    private static async Task<JsonObject> GetAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<JsonObject>($"{Boms}/{id}", CancellationToken))!;

    private static async Task<JsonObject> SubmitAsync(HttpClient client, Guid id)
    {
        using var response = await client.PostAsJsonAsync($"{Boms}/{id}/submit", new { }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    private static async Task SetMaterialStatusAsync(HttpClient client, Guid id, string status)
    {
        var material = await client.GetFromJsonAsync<JsonObject>($"{Materials}/{id}", CancellationToken);
        using var response = await client.PutAsJsonAsync($"{Materials}/{id}", new { version = material!["version"]!.GetValue<long>(), values = new JsonObject { ["status"] = status } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    /// <summary>开启 BOM 的审批流（一个审批人的单节点），返回审批人的客户端。</summary>
    private async Task<HttpClient> EnableApprovalAsync(HttpClient admin)
    {
        var tenantId = TenantOf(admin);
        var account = "U-" + Guid.CreateVersion7().ToString("N")[^20..];
        var phone = "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        using var created = await admin.PostAsJsonAsync("/api/basedata/users", new { values = new { account, name = "审批人", phone } }, CancellationToken);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(CancellationToken));
        var userId = (await created.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
        var approver = fixture.CreateClient(tenantId, userId);
        Approvers[approver] = userId;

        await SaveFlowAsync(admin, userId, enabled: true);
        return approver;
    }

    private Task SetApprovalEnabledAsync(HttpClient admin, HttpClient approver, bool enabled) =>
        SaveFlowAsync(admin, Approvers[approver], enabled);

    private static async Task SaveFlowAsync(HttpClient admin, Guid approverId, bool enabled)
    {
        var current = await admin.GetFromJsonAsync<JsonObject>($"{Approval}/flows/basedata.bom", CancellationToken);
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

        using var save = await admin.PutAsJsonAsync($"{Approval}/flows/basedata.bom", body, CancellationToken);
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

    private Dictionary<HttpClient, Guid> Approvers { get; } = [];

    /// <summary>新租户的管理客户端（放行一切权限），并登记其租户 ID 以便创建审批人。</summary>
    private HttpClient NewClient()
    {
        var tenantId = Guid.CreateVersion7();
        var client = fixture.CreateClient(tenantId);
        _tenants[client] = tenantId;
        return client;
    }

    private Guid TenantOf(HttpClient client) => _tenants[client];

    /// <summary>该测试租户里的一组基础物料：成品 P-1（自制）、半成品 S-1（自制）、子件 A-1 / B-1（外购，千克，精度 2 位）、停用的物料、外购的「父项」。</summary>
    private static async Task<Scene> SceneAsync(HttpClient client)
    {
        var kg = await MaterialTestData.UnitAsync(client, CancellationToken, "KG", "千克", scale: 2);
        var pcs = await MaterialTestData.UnitAsync(client, CancellationToken);
        return new Scene(
            await MaterialAsync(client, "P-1", "成品", "self_made", pcs),
            await MaterialAsync(client, "S-1", "半成品", "self_made", pcs),
            await MaterialAsync(client, "A-1", "子件A", "purchased", kg),
            await MaterialAsync(client, "B-1", "子件B", "purchased", kg),
            await MaterialAsync(client, "X-1", "停用件", "purchased", kg, "disabled"),
            await MaterialAsync(client, "W-1", "外购件", "purchased", pcs));
    }

    private static async Task<Guid> MaterialAsync(HttpClient client, string code, string name, string type, Guid uom, string status = "active")
    {
        using var response = await client.PostAsJsonAsync(Materials, new { values = new { code, name, materialType = type, uomId = uom, status } }, CancellationToken);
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

    private sealed record Scene(Guid Parent, Guid SemiFinished, Guid ChildA, Guid ChildB, Guid DisabledMaterial, Guid PurchasedMaterial);
}
