using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.Kernel.Schemas;

namespace BaseData.IntegrationTests;

/// <summary>表单 Schema 接口（BE-009，契约 §4）在真实宿主上的行为，以物料为例。每个用例用新租户。</summary>
public class FormSchemaApiTests(BaseDataHostFixture fixture)
{
    private const string MaterialForm = "/api/kernel/form-schemas/basedata.material";
    private const string Fields = "/api/kernel/business-objects/basedata.material/fields";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Get_ReturnsSystemFieldsThenCustomFields_PassingChecker()
    {
        using var client = fixture.CreateClient();
        using var created = await client.PostAsJsonAsync(
            Fields,
            new { code = "customer_part_no", type = "text", name = "客户料号", help = "客户图纸上的料号", required = true, rules = new { maxLength = 20 } },
            CancellationToken);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(CancellationToken));

        var json = await client.GetStringAsync(new Uri(MaterialForm + "?mode=create", UriKind.Relative), CancellationToken);

        var schema = JsonSerializer.Deserialize<FormSchema>(json, SchemaJson.Options)!;
        SchemaChecker.CheckFormSchema(schema).ShouldBeEmpty();
        schema.Mode.ShouldBe(FormMode.Create);
        schema.FormCode.ShouldBe("basedata.material.default");
        schema.Fields.Select(field => field.Key).ShouldBe(["code", "name", "spec", "categoryId", "materialType", "uomId", "defaultRoutingId", "status", "ext.customer_part_no"]);
        schema.Groups.ShouldHaveSingleItem().Fields.ShouldBe(["code", "name", "spec", "categoryId", "materialType", "uomId", "defaultRoutingId", "status", "ext.customer_part_no"]);

        var code = schema.Fields[0];
        code.LabelKey.ShouldBe("field.basedata.material.code");
        code.Required.ShouldBe(true); // 默认编码方式是手工输入：新建表单上编码必填
        code.Readonly.ShouldBeNull();
        code.Rules!.MaxLength.ShouldBe(50);

        var custom = schema.Fields[8];
        custom.Source.ShouldBe(FieldSource.Custom);
        custom.Label.ShouldBe("客户料号");
        custom.Help.ShouldBe("客户图纸上的料号");
        custom.Required.ShouldBe(true);
        custom.Rules!.MaxLength.ShouldBe(20);

        // 契约的枚举写法（不受宿主蛇形枚举约定影响）
        var node = JsonNode.Parse(json)!;
        node["mode"]!.GetValue<string>().ShouldBe("create");
        node["fields"]![0]!["source"]!.GetValue<string>().ShouldBe("system");
    }

    [Fact]
    public async Task Get_Edit_CodeIsReadonly_View_AllReadonly()
    {
        using var client = fixture.CreateClient();

        var edit = await client.GetFromJsonAsync<FormSchema>(MaterialForm + "?mode=edit", SchemaJson.Options, CancellationToken);
        edit!.Fields.Where(field => field.Readonly == true).Select(field => field.Key).ShouldBe(["code", "status"]); // 状态只经状态机流转

        var view = await client.GetFromJsonAsync<FormSchema>(MaterialForm + "?mode=view", SchemaJson.Options, CancellationToken);
        view!.Fields.ShouldAllBe(field => field.Readonly == true);
        SchemaChecker.CheckFormSchema(view).ShouldBeEmpty();
    }

    [Fact]
    public async Task Get_RevisionChangesWhenFieldsChange()
    {
        using var client = fixture.CreateClient();
        var before = await client.GetFromJsonAsync<FormSchema>(MaterialForm + "?mode=edit", SchemaJson.Options, CancellationToken);

        (await client.PostAsJsonAsync(Fields, new { code = "batch_no", type = "text", name = "批次" }, CancellationToken)).EnsureSuccessStatusCode();

        var after = await client.GetFromJsonAsync<FormSchema>(MaterialForm + "?mode=edit", SchemaJson.Options, CancellationToken);
        after!.Revision.ShouldNotBe(before!.Revision);
        after.Fields.Select(field => field.Key).ShouldContain("ext.batch_no");
    }

    private static readonly object[] _prefixSerial = [new { kind = "prefix", text = "BM" }, new { kind = "serial", length = 3 }];

    private static async Task<bool?> CodeRequiredAsync(HttpClient client, string objectCode, string mode)
    {
        var json = await client.GetStringAsync(new Uri($"/api/kernel/form-schemas/{objectCode}?mode={mode}", UriKind.Relative), CancellationToken);
        return JsonSerializer.Deserialize<FormSchema>(json, SchemaJson.Options)!.Fields.Single(field => field.Key == "code").Required;
    }

    [Fact]
    public async Task Get_CreateForm_MarksCodeRequiredOnlyWhenNumberingIsManual()
    {
        using var client = fixture.CreateClient(Guid.CreateVersion7());
        const string Department = "basedata.department";

        (await CodeRequiredAsync(client, Department, "create")).ShouldBe(true);
        (await CodeRequiredAsync(client, Department, "edit")).ShouldBeNull();

        long? version = null;
        foreach (var mode in new[] { "auto", "auto_editable" })
        {
            using var response = await client.PutAsJsonAsync($"/api/kernel/numbering/objects/{Department}/rule", new { mode, segments = _prefixSerial, version }, CancellationToken);
            response.EnsureSuccessStatusCode();
            version = (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["version"]!.GetValue<long>();
            (await CodeRequiredAsync(client, Department, "create")).ShouldBeNull();
            (await CodeRequiredAsync(client, Department, "edit")).ShouldBeNull();
        }
    }

    [Fact]
    public async Task Get_ProcessForm_EmitsPickerDetails_PassingChecker()
    {
        using var client = fixture.CreateClient();

        var json = await client.GetStringAsync(new Uri("/api/kernel/form-schemas/basedata.process?mode=edit", UriKind.Relative), CancellationToken);

        var schema = JsonSerializer.Deserialize<FormSchema>(json, SchemaJson.Options)!;
        SchemaChecker.CheckFormSchema(schema).ShouldBeEmpty();
        schema.Details!.Count.ShouldBe(2);
        schema.Details.ShouldAllBe(detail => detail.Layout == DetailLayout.Picker && detail.Fields.Count == 1);
        schema.Details.Select(detail => detail.PickerColumn).ShouldBe(["userId", "defectItemId"]);
        JsonNode.Parse(json)!["details"]![0]!["layout"]!.GetValue<string>().ShouldBe("picker");
    }

    [Theory]
    [InlineData("basedata.process_report_user")]
    [InlineData("basedata.process_defect_item")]
    public async Task CreateCustomField_OnPickerRowObject_ReturnsCustomDisabled(string objectCode)
    {
        using var client = fixture.CreateClient();

        using var response = await client.PostAsJsonAsync(
            $"/api/kernel/business-objects/{objectCode}/fields",
            new { code = "shift", type = "text", name = "班次" },
            CancellationToken);

        await ShouldBeProblemAsync(response, HttpStatusCode.UnprocessableEntity, "kernel.field.custom_disabled");
    }

    [Theory]
    [InlineData("")]
    [InlineData("?mode=Edit")]
    [InlineData("?mode=delete")]
    public async Task Get_InvalidMode_ReturnsRequestInvalid(string query)
    {
        using var client = fixture.CreateClient();

        using var response = await client.GetAsync(new Uri(MaterialForm + query, UriKind.Relative), CancellationToken);

        await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest, "common.request.invalid");
    }

    [Fact]
    public async Task Get_UnknownObject_ReturnsNotFound()
    {
        using var client = fixture.CreateClient();

        using var response = await client.GetAsync(new Uri("/api/kernel/form-schemas/basedata.nothing?mode=edit", UriKind.Relative), CancellationToken);

        await ShouldBeProblemAsync(response, HttpStatusCode.NotFound, "common.resource.not_found");
    }

    private static async Task ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(status, body);
        JsonNode.Parse(body)!["code"]!.GetValue<string>().ShouldBe(code, body);
    }
}
