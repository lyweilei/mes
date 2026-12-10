using BuildingBlocks.Errors;
using Platform.Kernel.Errors;
using Platform.Kernel.ImportExport.Export;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.ImportExport.UnitTests.Export;

/// <summary>导出请求按列表 Schema 校验（契约 §7.5）。</summary>
public class ExportPlannerTests
{
    [Fact]
    public void Plan_SampleRequest_KeepsColumnOrderFiltersAndSort()
    {
        var request = TestData.MaterialExportRequest;

        var plan = ExportPlanner.Plan(TestData.MaterialList, request, TestData.Texts).Value;

        plan.Columns.Select(column => column.Field.Key)
            .ShouldBe(["code", "name", "categoryId", "uomId", "ext.customer_part_no", "status"]);
        plan.Filters.ShouldBe(request.Filters!);
        plan.Sort.ShouldBe(request.Sort!);
    }

    [Fact]
    public void Plan_Headers_AreDisplayNames()
    {
        var plan = ExportPlanner.Plan(TestData.MaterialList, new ExportRequest
        {
            Columns = ["code", "spec", "categoryId", "ext.customer_part_no", "ext.unit_weight_kg"],
        }, TestData.Texts).Value;

        // 预置字段取资源键文案；租户改名（label）优先于资源键；自定义字段取租户录入的名称（契约 §3.3）
        plan.Columns.Select(column => column.Header).ShouldBe(["物料编码", "规格", "物料分类", "客户料号", "单件重量（kg）"]);
    }

    [Fact]
    public void Plan_HeaderWithoutText_FallsBackToResourceKeyThenFieldKey()
    {
        var schema = TestData.MaterialList with
        {
            Fields = [.. TestData.MaterialList.Fields.Select(field => field.Key == "code" ? field with { LabelKey = "field.missing.key" } : field)],
        };

        var plan = ExportPlanner.Plan(schema, new ExportRequest { Columns = ["code"] }, TestData.Texts).Value;

        plan.Columns.Single().Header.ShouldBe("field.missing.key");
    }

    [Fact]
    public void Plan_WithoutColumnsAndSort_UsesSchemaDefaults()
    {
        var schema = TestData.MaterialList;

        var plan = ExportPlanner.Plan(schema, new ExportRequest(), TestData.Texts).Value;

        plan.Columns.Select(column => column.Field.Key).ShouldBe(schema.Columns.Select(column => column.Key));
        plan.Columns[0].WidthPx.ShouldBe(140);
        plan.Sort.ShouldBe(schema.DefaultSort!);
        plan.Filters.ShouldBeEmpty();
    }

    [Fact]
    public void Plan_DefaultColumns_SkipNonExportableFields()
    {
        var schema = TestData.MaterialList with
        {
            Columns = [new ListColumn { Key = "code" }, new ListColumn { Key = "ext.drawings" }],
        };

        var plan = ExportPlanner.Plan(schema, new ExportRequest(), TestData.Texts).Value;

        plan.Columns.Select(column => column.Field.Key).ShouldBe(["code"]);
    }

    [Fact]
    public void Plan_DefaultColumnsWithNothingExportable_IsInvalid()
    {
        var schema = TestData.MaterialList with { Columns = [new ListColumn { Key = "ext.drawings" }] };

        ExportPlanner.Plan(schema, new ExportRequest(), TestData.Texts).Error.Code.ShouldBe(CommonErrors.RequestInvalid);
    }

    [Fact]
    public void Plan_ExportDisabled_IsForbidden()
    {
        var schema = TestData.MaterialList with { Export = new ExportOptions { Enabled = false, SyncMaxRows = 5000 } };

        var error = ExportPlanner.Plan(schema, TestData.MaterialExportRequest, TestData.Texts).Error;

        error.Code.ShouldBe(PermErrors.FunctionDenied);
    }

    [Theory]
    [InlineData("""{ "columns": ["code", "ext.drawings"] }""", "not exportable")]
    [InlineData("""{ "columns": ["code", "ext.no_such_field"] }""", "unknown field")]
    [InlineData("""{ "columns": ["code", "code"] }""", "duplicate column")]
    [InlineData("""{ "columns": [] }""", "must not be empty")]
    [InlineData("""{ "filters": [{ "field": "ext.unit_weight_kg", "operator": "eq", "value": "1" }] }""", "is not filterable")]
    [InlineData("""{ "filters": [{ "field": "code", "operator": "gt", "value": "M" }] }""", "is not allowed")]
    [InlineData("""{ "filters": [{ "field": "categoryId", "operator": "eq", "value": "not-a-uuid" }] }""", "invalid value")]
    [InlineData("""{ "sort": [{ "field": "uomId", "direction": "asc" }] }""", "not sortable")]
    public void Plan_RequestOutsideSchema_IsInvalid(string json, string problem)
    {
        var error = ExportPlanner.Plan(TestData.MaterialList, TestData.Json<ExportRequest>(json), TestData.Texts).Error;

        error.Code.ShouldBe(CommonErrors.RequestInvalid);
        error.Detail.ShouldNotBeNull().ShouldContain(problem);
    }
}
