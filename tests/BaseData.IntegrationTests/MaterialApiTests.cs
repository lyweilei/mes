using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;

namespace BaseData.IntegrationTests;

/// <summary>物料接口（F-B03 简化版，BE-012）。每个用例用新租户，互不影响。</summary>
public class MaterialApiTests(BaseDataHostFixture fixture)
{
    private const string Materials = "/api/basedata/materials";
    private const string Fields = "/api/kernel/business-objects/basedata.material/fields";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_ThenGet_ReturnsRecord()
    {
        using var client = fixture.CreateClient();

        var uomId = await MaterialTestData.UnitAsync(client, CancellationToken);
        using var response = await client.PostAsJsonAsync(Materials, Values(new { code = "M-0001", name = "电机安装支架", materialType = "self_made", uomId }), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = await ReadAsync(response);
        var id = created["id"]!.GetValue<Guid>();
        response.Headers.Location!.ToString().ShouldBe($"{Materials}/{id}");
        created["version"]!.GetValue<long>().ShouldBeGreaterThan(0);

        var fetched = await client.GetFromJsonAsync<JsonObject>($"{Materials}/{id}", CancellationToken);
        JsonNode.DeepEquals(fetched!["values"], JsonNode.Parse($$$"""{"code":"M-0001","name":"电机安装支架","spec":null,"categoryId":null,"materialType":"self_made","uomId":"{{{uomId}}}","defaultRoutingId":null,"status":"draft","ext":{}}""")).ShouldBeTrue(fetched.ToJsonString());
        fetched["version"]!.GetValue<long>().ShouldBe(created["version"]!.GetValue<long>());
        fetched["display"]!["uomId"]!.GetValue<string>().ShouldBe("个");
    }

    [Fact]
    public async Task Create_MissingOrBlankFields_ReturnsRequiredErrors()
    {
        using var client = fixture.CreateClient();

        using var response = await client.PostAsJsonAsync(Materials, Values(new { code = " ", materialType = (string?)null }), CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(problem).ShouldBe(["code:validation.required", "materialType:validation.required", "name:validation.required", "uomId:validation.required"]);
    }

    [Fact]
    public async Task Create_TooLong_ReturnsMaxLengthByCodePoints()
    {
        using var client = fixture.CreateClient();

        // 50 个码点的编码放行（含代理对字符），51 个拒绝
        using var ok = await client.PostAsJsonAsync(Materials, Values(new { code = string.Concat(Enumerable.Repeat("𠀀", 50)), name = "a", materialType = "self_made", uomId = await MaterialTestData.UnitAsync(client, CancellationToken) }), CancellationToken);
        ok.StatusCode.ShouldBe(HttpStatusCode.Created);

        using var response = await client.PostAsJsonAsync(Materials, Values(new { code = new string('a', 51), name = "a", materialType = "self_made", uomId = await MaterialTestData.UnitAsync(client, CancellationToken) }), CancellationToken);
        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        var error = problem["errors"]!.AsArray().ShouldHaveSingleItem()!;
        error["field"]!.GetValue<string>().ShouldBe("code");
        error["code"]!.GetValue<string>().ShouldBe("validation.max_length");
        error["args"]!["max"]!.GetValue<int>().ShouldBe(50);
    }

    [Fact]
    public async Task Create_DuplicateCode_ReturnsCodeDuplicated()
    {
        using var client = fixture.CreateClient();
        await CreateAsync(client, "M-DUP");

        using var response = await client.PostAsJsonAsync(Materials, Values(new { code = "M-DUP", name = "另一个", materialType = "self_made", uomId = await MaterialTestData.UnitAsync(client, CancellationToken) }), CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity, "common.code.duplicated");
        problem["args"]!["code"]!.GetValue<string>().ShouldBe("M-DUP");
    }

    [Fact]
    public async Task Create_UnknownField_ReturnsFieldReadonly()
    {
        using var client = fixture.CreateClient();

        using var response = await client.PostAsJsonAsync(Materials, Values(new { code = "M-1", name = "a", materialType = "self_made", uomId = await MaterialTestData.UnitAsync(client, CancellationToken), weight = "x" }), CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity, "perm.field.readonly");
        problem["args"]!["field"]!.GetValue<string>().ShouldBe("weight");
    }

    [Fact]
    public async Task Create_NonStringValue_ReturnsRequestInvalid()
    {
        using var client = fixture.CreateClient();

        using var response = await client.PostAsJsonAsync(Materials, Values(new { code = 1, name = "a", materialType = "self_made", uomId = await MaterialTestData.UnitAsync(client, CancellationToken) }), CancellationToken);

        await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.request.invalid");
    }

    [Fact]
    public async Task Create_WithoutUser_ReturnsSessionExpired()
    {
        using var client = fixture.CreateClient(withUser: false);

        using var response = await client.PostAsJsonAsync(Materials, Values(new { code = "M-1", name = "a", materialType = "self_made", uomId = Guid.CreateVersion7() }), CancellationToken);

        await ReadProblemAsync(response, HttpStatusCode.Unauthorized, "auth.session.expired");
    }

    [Fact]
    public async Task Update_ChangesSubmittedFieldsKeepsOthersAndBumpsVersion()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "M-UPD");
        var id = created["id"]!.GetValue<Guid>();

        using var response = await client.PutAsJsonAsync(
            $"{Materials}/{id}", new { version = created["version"]!.GetValue<long>(), values = new { code = "M-UPD", name = "新名称" } }, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var updated = await ReadAsync(response);
        updated["values"]!["name"]!.GetValue<string>().ShouldBe("新名称");
        updated["values"]!["materialType"]!.GetValue<string>().ShouldBe("self_made");
        updated["values"]!["status"]!.GetValue<string>().ShouldBe("draft");
        updated["version"]!.GetValue<long>().ShouldNotBe(created["version"]!.GetValue<long>());
    }

    [Fact]
    public async Task Update_StaleVersion_ReturnsConflict()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "M-VER");
        var id = created["id"]!.GetValue<Guid>();
        var version = created["version"]!.GetValue<long>();
        (await client.PutAsJsonAsync($"{Materials}/{id}", new { version, values = new { name = "第一次" } }, CancellationToken)).EnsureSuccessStatusCode();

        using var response = await client.PutAsJsonAsync($"{Materials}/{id}", new { version, values = new { name = "第二次" } }, CancellationToken);

        await ReadProblemAsync(response, HttpStatusCode.Conflict, "common.concurrency.conflict");
    }

    [Fact]
    public async Task Update_WithoutVersion_ReturnsValidationError()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "M-NOVER");

        using var response = await client.PutAsJsonAsync($"{Materials}/{created["id"]}", Values(new { name = "x" }), CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(problem).ShouldBe(["version:validation.required"]);
    }

    [Fact]
    public async Task Update_ChangedCode_ReturnsFieldReadonly()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "M-CODE");

        using var response = await client.PutAsJsonAsync(
            $"{Materials}/{created["id"]}", new { version = created["version"]!.GetValue<long>(), values = new { code = "M-OTHER" } }, CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity, "perm.field.readonly");
        problem["args"]!["field"]!.GetValue<string>().ShouldBe("code");
    }

    [Fact]
    public async Task Delete_RemovesMaterial()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "M-DEL");

        using var deleted = await client.DeleteAsync(new Uri($"{Materials}/{created["id"]}", UriKind.Relative), CancellationToken);
        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using var fetched = await client.GetAsync(new Uri($"{Materials}/{created["id"]}", UriKind.Relative), CancellationToken);
        await ReadProblemAsync(fetched, HttpStatusCode.NotFound, "common.resource.not_found");

        // 删除后编码可再用（物理删除，docs/standards/06 §5）
        await CreateAsync(client, "M-DEL");
    }

    [Fact]
    public async Task CustomField_IsWrittenReadAndHiddenAfterDeletionWithValueKept()
    {
        using var client = fixture.CreateClient();
        await CreateFieldAsync(client, "customer_part_no", "text");
        await CreateFieldAsync(client, "shelf_life_days", "integer");

        var created = await CreateAsync(client, "M-EXT", new { customer_part_no = "CP-778", shelf_life_days = 365 });
        var id = created["id"]!.GetValue<Guid>();
        created["values"]!["ext"]!.ToJsonString().ShouldBe("""{"customer_part_no":"CP-778","shelf_life_days":365}""");

        // 字段删除后不再展示，但业务表中的历史值保留（ADR 0009 #6）
        (await client.DeleteAsync(new Uri($"{Fields}/ext.customer_part_no", UriKind.Relative), CancellationToken)).EnsureSuccessStatusCode();
        var fetched = await client.GetFromJsonAsync<JsonObject>($"{Materials}/{id}", CancellationToken);
        fetched!["values"]!["ext"]!.ToJsonString().ShouldBe("""{"shelf_life_days":365}""");

        // 修改时清空仍有效的字段；已删除字段的值原样保留，且不能再写入
        using var update = await client.PutAsJsonAsync(
            $"{Materials}/{id}", new { version = fetched["version"]!.GetValue<long>(), values = new { ext = new { shelf_life_days = (int?)null } } }, CancellationToken);
        (await ReadAsync(update))["values"]!["ext"]!.ToJsonString().ShouldBe("{}");
        (await ReadStoredExtAsync(id)).ShouldBe("""{"customer_part_no": "CP-778"}""");

        using var rejected = await client.PutAsJsonAsync(
            $"{Materials}/{id}", new { version = 0, values = new { ext = new { customer_part_no = "CP-1" } } }, CancellationToken);
        var problem = await ReadProblemAsync(rejected, HttpStatusCode.UnprocessableEntity, "perm.field.readonly");
        problem["args"]!["field"]!.GetValue<string>().ShouldBe("ext.customer_part_no");
    }

    [Fact]
    public async Task CustomField_WrongType_ReturnsFieldError()
    {
        using var client = fixture.CreateClient();
        await CreateFieldAsync(client, "shelf_life_days", "integer");

        // 整数字段提交字符串：契约 §4.3 的类型校验，作为字段错误返回（与前端 validateField 一致）
        using var response = await client.PostAsJsonAsync(
            Materials, Values(new { code = "M-1", name = "a", materialType = "self_made", uomId = await MaterialTestData.UnitAsync(client, CancellationToken), ext = new { shelf_life_days = "365" } }), CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(problem).ShouldBe(["ext.shelf_life_days:validation.integer"]);
    }

    [Fact]
    public async Task CustomField_RulesViolated_ReturnsFieldErrorsLikeFrontend()
    {
        using var client = fixture.CreateClient();
        await CreateFieldAsync(client, new { code = "customer_part_no", type = "text", name = "客户料号", required = true, rules = new { maxLength = 8, pattern = "[A-Z]{2}-\\d{1,6}" } });
        await CreateFieldAsync(client, new { code = "shelf_life_days", type = "integer", name = "保质期", rules = new { min = "1", max = "3650" } });

        using var response = await client.PostAsJsonAsync(
            Materials,
            Values(new { code = "M-RULE", name = "a", materialType = "self_made", uomId = await MaterialTestData.UnitAsync(client, CancellationToken), ext = new { customer_part_no = "cp-778", shelf_life_days = 0 } }),
            CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        problem["messageKey"]!.GetValue<string>().ShouldBe("error.common.validation.failed");
        var errors = problem["errors"]!.AsArray();
        FieldErrors(problem).ShouldBe(["ext.customer_part_no:validation.pattern", "ext.shelf_life_days:validation.min"]);
        errors.Single(error => error!["field"]!.GetValue<string>() == "ext.shelf_life_days")!["args"]!["min"]!.GetValue<string>().ShouldBe("1");

        // 必填的自定义字段未填
        using var missing = await client.PostAsJsonAsync(Materials, Values(new { code = "M-RULE", name = "a", materialType = "self_made", uomId = await MaterialTestData.UnitAsync(client, CancellationToken) }), CancellationToken);
        FieldErrors(await ReadProblemAsync(missing, HttpStatusCode.BadRequest, "common.validation.failed")).ShouldBe(["ext.customer_part_no:validation.required"]);

        await CreateAsync(client, "M-RULE", new { customer_part_no = "CP-778", shelf_life_days = 365 });
    }

    [Fact]
    public async Task CustomField_DisabledOption_CanBeKeptButNotNewlyChosen()
    {
        using var client = fixture.CreateClient();
        await CreateFieldAsync(client, new { code = "grade", type = "select", name = "等级", options = new[] { new { value = "a", label = "A" }, new { value = "b", label = "B" } } });
        var created = await CreateAsync(client, "M-OPT", new { grade = "b" });
        var id = created["id"]!.GetValue<Guid>();

        var field = await client.GetFromJsonAsync<JsonObject>($"{Fields}/ext.grade", CancellationToken);
        using var disabled = await client.PutAsJsonAsync(
            $"{Fields}/ext.grade",
            new { version = field!["version"]!.GetValue<uint>(), name = "等级", options = new object[] { new { value = "a", label = "A" }, new { value = "b", label = "B", disabled = true } } },
            CancellationToken);
        disabled.StatusCode.ShouldBe(HttpStatusCode.OK, await disabled.Content.ReadAsStringAsync(CancellationToken));

        // 保留原有的停用选项：放行
        using var kept = await client.PutAsJsonAsync(
            $"{Materials}/{id}", new { version = created["version"]!.GetValue<long>(), values = new { name = "改名", ext = new { grade = "b" } } }, CancellationToken);
        kept.StatusCode.ShouldBe(HttpStatusCode.OK, await kept.Content.ReadAsStringAsync(CancellationToken));

        // 新录入停用选项：拒绝
        using var rejected = await client.PostAsJsonAsync(Materials, Values(new { code = "M-OPT2", name = "a", materialType = "self_made", uomId = await MaterialTestData.UnitAsync(client, CancellationToken), ext = new { grade = "b" } }), CancellationToken);
        FieldErrors(await ReadProblemAsync(rejected, HttpStatusCode.BadRequest, "common.validation.failed")).ShouldBe(["ext.grade:validation.option_invalid"]);
    }

    [Fact]
    public async Task CustomField_OfAnotherTenant_IsUnknownHere()
    {
        using var owner = fixture.CreateClient();
        await CreateFieldAsync(owner, "batch_no", "text");
        using var other = fixture.CreateClient();

        using var response = await other.PostAsJsonAsync(
            Materials, Values(new { code = "M-1", name = "a", materialType = "self_made", uomId = await MaterialTestData.UnitAsync(other, CancellationToken), ext = new { batch_no = "B1" } }), CancellationToken);

        await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity, "perm.field.readonly");
    }

    private static object Values(object values) => new { values };

    private static async Task<JsonObject> CreateAsync(HttpClient client, string code, object? ext = null)
    {
        using var response = await client.PostAsJsonAsync(
            Materials, Values(new { code, name = "物料-" + code, materialType = "self_made", uomId = await MaterialTestData.UnitAsync(client, CancellationToken), ext = ext ?? new { } }), CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return await ReadAsync(response);
    }

    private static Task CreateFieldAsync(HttpClient client, string code, string type) =>
        CreateFieldAsync(client, new { code, type, name = code, filterable = true });

    private static async Task CreateFieldAsync(HttpClient client, object field)
    {
        using var response = await client.PostAsJsonAsync(Fields, field, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    private static async Task<JsonObject> ReadAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken)).ShouldNotBeNull();

    private static async Task<JsonObject> ReadProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(status, body);
        var problem = JsonNode.Parse(body).ShouldBeOfType<JsonObject>();
        problem["code"]!.GetValue<string>().ShouldBe(code, body);
        return problem;
    }

    private static List<string> FieldErrors(JsonObject problem) =>
        [.. problem["errors"]!.AsArray().Select(error => $"{error!["field"]}:{error["code"]}").Order(StringComparer.Ordinal)];

    /// <summary>以超级用户直接读库中的 ext（绕过接口与 RLS）：验证已删除字段的历史值仍在。</summary>
    private async Task<string> ReadStoredExtAsync(Guid id)
    {
        await using var connection = new NpgsqlConnection(fixture.Database.SuperuserConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using var command = new NpgsqlCommand("SELECT ext::text FROM basedata.material WHERE id = @id", connection);
        command.Parameters.AddWithValue("id", id);
        return (string)(await command.ExecuteScalarAsync(CancellationToken))!; // 行一定存在
    }
}
