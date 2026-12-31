using System.Text.Json;
using Platform.Kernel.Schemas;
using SortDirection = Platform.Kernel.Schemas.SortDirection;

namespace Platform.Kernel.UnitTests.Schemas;

/// <summary>检查器的反例：每条约束各举一例（与前端 checker.spec.ts 对应）。</summary>
public class SchemaCheckerTests
{
    private static readonly FormSchema _form = ContractSamples.MaterialForm;
    private static readonly ListSchema _list = ContractSamples.MaterialList;

    [Fact]
    public void CheckFormSchema_WithUnsupportedVersion_ReportsVersion() =>
        SchemaChecker.CheckFormSchema(_form with { SchemaVersion = "2.0" }).ShouldContain(p => p.StartsWith("schemaVersion:"));

    [Fact]
    public void CheckFormSchema_WithDuplicateKey_ReportsDuplicate() =>
        SchemaChecker.CheckFormSchema(_form with { Fields = [.. _form.Fields, _form.Fields[0]] })
            .ShouldContain("fields[code]: duplicate key");

    [Theory]
    [InlineData(FieldSource.System, "ext.foo")]
    [InlineData(FieldSource.System, "Code")]
    [InlineData(FieldSource.Custom, "customer_part_no")]
    [InlineData(FieldSource.Custom, "ext.CustomerPartNo")]
    public void CheckFormSchema_WithKeyNotMatchingSource_ReportsKey(FieldSource source, string key)
    {
        var field = Text(key) with { Source = source };

        SchemaChecker.CheckFormSchema(WithExtraField(field)).ShouldContain($"fields[{key}].key: invalid key for source '{Name(source)}'");
    }

    [Fact]
    public void CheckFormSchema_WithoutLabel_ReportsLabel() =>
        SchemaChecker.CheckFormSchema(WithExtraField(Text("ext.no_label") with { Label = null }))
            .ShouldContain("fields[ext.no_label]: labelKey or label is required");

    [Fact]
    public void CheckFormSchema_SelectWithoutOptions_ReportsOptions() =>
        SchemaChecker.CheckFormSchema(WithExtraField(Text("ext.choice") with { Type = FieldType.Select }))
            .ShouldContain("fields[ext.choice].options: required for type 'select'");

    [Fact]
    public void CheckFormSchema_ReferenceWithoutConfig_ReportsReference() =>
        SchemaChecker.CheckFormSchema(WithExtraField(Text("ext.ref") with { Type = FieldType.Reference }))
            .ShouldContain("fields[ext.ref].reference: required for type 'reference'");

    [Fact]
    public void CheckFormSchema_InvalidReferenceConfig_ReportsEach()
    {
        var field = Text("ext.r") with { Type = FieldType.Reference, Reference = new ReferenceOptions { ObjectCode = "Uom", LookupUrl = "http://x" } };

        SchemaChecker.CheckFormSchema(WithExtraField(field)).ShouldBe(
            ["fields[ext.r].reference.objectCode: 'Uom' is invalid", "fields[ext.r].reference.lookupUrl: must start with /api/"]);
    }

    [Fact]
    public void CheckFormSchema_FormulaRequiredWithDefault_ReportsEach()
    {
        var field = Text("ext.f") with
        {
            Type = FieldType.Formula,
            Formula = new FormulaOptions { ResultType = FieldType.Select },
            Required = true,
            DefaultValue = JsonDocument.Parse("\"x\"").RootElement,
        };

        SchemaChecker.CheckFormSchema(WithExtraField(field)).ShouldBe(
            [
                "fields[ext.f].formula.resultType: 'select' is not allowed",
                "fields[ext.f]: formula field cannot be required",
                "fields[ext.f].defaultValue: does not match type 'formula'",
            ]);
    }

    [Fact]
    public void CheckFormSchema_InvalidHeader_ReportsEach() =>
        SchemaChecker.CheckFormSchema(_form with { ObjectCode = "material", FormCode = "x", Revision = " " }).ShouldBe(
            ["objectCode: 'material' is invalid", "revision: must not be empty", "formCode: 'x' is invalid"]);

    [Fact]
    public void CheckFormSchema_RuleOnWrongType_ReportsRule()
    {
        var field = Text("ext.flag") with { Type = FieldType.Switch, Rules = new FieldRules { MaxLength = 10 } };

        SchemaChecker.CheckFormSchema(WithExtraField(field))
            .ShouldContain("fields[ext.flag].rules: minLength / maxLength only allowed for text / textarea");
    }

    [Fact]
    public void CheckFormSchema_MinGreaterThanMax_ReportsRange()
    {
        var field = Text("ext.qty") with { Type = FieldType.Decimal, Rules = new FieldRules { Min = "10", Max = "1.5" } };

        SchemaChecker.CheckFormSchema(WithExtraField(field)).ShouldContain("fields[ext.qty].rules: min is greater than max");
    }

    [Fact]
    public void CheckFormSchema_InvalidPattern_ReportsPattern() =>
        SchemaChecker.CheckFormSchema(WithExtraField(Text("ext.p") with { Rules = new FieldRules { Pattern = "([A-Z" } }))
            .ShouldContain("fields[ext.p].rules.pattern: not a valid ECMAScript regular expression");

    [Theory]
    [InlineData(FieldType.Text, "123")]
    [InlineData(FieldType.Integer, "1.5")]
    [InlineData(FieldType.Decimal, "1.5")]
    [InlineData(FieldType.Date, "\"2026-02-30\"")]
    [InlineData(FieldType.Switch, "\"true\"")]
    public void CheckFormSchema_DefaultValueOfWrongType_ReportsDefault(FieldType type, string json)
    {
        var field = Text("ext.v") with { Type = type, DefaultValue = JsonDocument.Parse(json).RootElement };

        SchemaChecker.CheckFormSchema(WithExtraField(field)).ShouldContain($"fields[ext.v].defaultValue: does not match type '{Name(type)}'");
    }

    [Fact]
    public void CheckFormSchema_ScaleOnText_ReportsScale() =>
        SchemaChecker.CheckFormSchema(WithExtraField(Text("ext.s") with { Scale = 2 }))
            .ShouldContain("fields[ext.s].scale: only allowed for decimal / money");

    [Fact]
    public void CheckFormSchema_FieldNotInAnyGroup_ReportsPlacement() =>
        SchemaChecker.CheckFormSchema(_form with { Fields = [.. _form.Fields, Text("ext.orphan")] })
            .ShouldContain("fields[ext.orphan]: not placed in any group");

    [Fact]
    public void CheckFormSchema_GroupWithUnknownField_ReportsUnknown() =>
        SchemaChecker.CheckFormSchema(_form with { Groups = [.. _form.Groups, Group("extra", "ext.missing")] })
            .ShouldContain("groups[extra]: unknown field 'ext.missing'");

    [Fact]
    public void CheckFormSchema_FieldInTwoGroups_ReportsDuplicatePlacement() =>
        SchemaChecker.CheckFormSchema(_form with { Groups = [.. _form.Groups, Group("extra", "code")] })
            .ShouldContain("groups[extra]: field 'code' is placed in more than one group");

    [Fact]
    public void CheckFormSchema_SpanExceedsColumns_ReportsSpan()
    {
        var schema = WithExtraField(Text("ext.wide") with { Span = 3 });

        SchemaChecker.CheckFormSchema(schema).ShouldContain("fields[ext.wide].span: 3 exceeds group columns 2");
    }

    [Fact]
    public void CheckFormSchema_InvalidDetailRows_ReportsRows()
    {
        var bom = ContractSamples.Read<FormSchema>("bom.form.json");
        var detail = bom.Details![0] with { MinRows = 5, MaxRows = 2 }; // 样例 bom.form.json 带一个明细子表

        SchemaChecker.CheckFormSchema(bom with { Details = [detail] }).ShouldContain("details[lines]: invalid minRows / maxRows");
    }

    private static FormSchema PickerForm(Func<FormDetail, FormDetail> change)
    {
        var bom = ContractSamples.Read<FormSchema>("bom.form.json");
        var column = bom.Details![0].Fields.First(field => field.Key == "childMaterialId");
        var detail = bom.Details![0] with
        {
            MinRows = 0,
            Layout = DetailLayout.Picker,
            PickerColumn = "childMaterialId",
            Fields = [column],
        };
        return bom with { Details = [change(detail)] };
    }

    [Fact]
    public void CheckFormSchema_ValidPickerDetail_HasNoProblems() =>
        SchemaChecker.CheckFormSchema(PickerForm(detail => detail)).ShouldBeEmpty();

    [Fact]
    public void CheckFormSchema_PickerWithoutPickerColumn_Reports() =>
        SchemaChecker.CheckFormSchema(PickerForm(detail => detail with { PickerColumn = null }))
            .ShouldContain("details[lines]: layout 'picker' requires pickerColumn");

    [Fact]
    public void CheckFormSchema_PickerColumnOnTableLayout_Reports() =>
        SchemaChecker.CheckFormSchema(PickerForm(detail => detail with { Layout = DetailLayout.Table }))
            .ShouldContain("details[lines]: pickerColumn is only allowed with layout 'picker'");

    [Fact]
    public void CheckFormSchema_PickerColumnNotInFields_Reports() =>
        SchemaChecker.CheckFormSchema(PickerForm(detail => detail with { PickerColumn = "nope" }))
            .ShouldContain("details[lines]: pickerColumn 'nope' is not a column of this detail");

    [Fact]
    public void CheckFormSchema_PickerColumnNotReference_Reports() =>
        SchemaChecker.CheckFormSchema(PickerForm(detail => detail with { Fields = [detail.Fields[0] with { Type = FieldType.Text, Reference = null }] }))
            .ShouldContain("details[lines]: pickerColumn 'childMaterialId' must be a reference column");

    [Fact]
    public void CheckFormSchema_PickerWithExtraColumn_Reports()
    {
        var bom = ContractSamples.Read<FormSchema>("bom.form.json");
        var extra = bom.Details![0].Fields.First(field => field.Key == "lineNo");

        SchemaChecker.CheckFormSchema(PickerForm(detail => detail with { Fields = [.. detail.Fields, extra] }))
            .ShouldContain("details[lines]: a picker detail must have exactly one column (the pickerColumn)");
    }

    [Fact]
    public void CheckFormSchema_DetailWithInvalidObjectCode_ReportsObjectCode()
    {
        var bom = ContractSamples.Read<FormSchema>("bom.form.json");
        var detail = bom.Details![0] with { ObjectCode = "BomLine" };

        SchemaChecker.CheckFormSchema(bom with { Details = [detail] }).ShouldContain("details[lines].objectCode: 'BomLine' is invalid");
    }

    [Fact]
    public void CheckFormSchema_NonPositiveWidth_ReportsWidth()
    {
        var bom = ContractSamples.Read<FormSchema>("bom.form.json");

        SchemaChecker.CheckFormSchema(ReplaceBomColumn(bom, "remark", column => column with { Width = 0 }))
            .ShouldContain("details[lines].fields[remark].width: must be >= 1");
    }

    [Fact]
    public void CheckFormSchema_QuantityOnNonDecimal_ReportsQuantity() =>
        SchemaChecker.CheckFormSchema(WithExtraField(Text("ext.q") with { Quantity = new QuantityOptions { Scale = 0, RoundingRule = "up" } }))
            .ShouldContain("fields[ext.q].quantity: only allowed for decimal");

    [Theory]
    [InlineData(null, null, null)]
    [InlineData(2, null, null)]
    [InlineData(2, "up", "row.childMaterialId")]
    public void CheckFormSchema_QuantityWithoutExactlyOneForm_ReportsQuantity(int? scale, string? rule, string? unitFrom)
    {
        var bom = ContractSamples.Read<FormSchema>("bom.form.json");
        var quantity = new QuantityOptions { Scale = scale, RoundingRule = rule, UnitFrom = unitFrom };

        SchemaChecker.CheckFormSchema(ReplaceBomColumn(bom, "qty", column => column with { Quantity = quantity }))
            .ShouldContain("details[lines].fields[qty].quantity: give either unitFrom, or both scale and roundingRule");
    }

    [Fact]
    public void CheckFormSchema_QuantityWithUnknownRule_ReportsRule()
    {
        var bom = ContractSamples.Read<FormSchema>("bom.form.json");
        var quantity = new QuantityOptions { Scale = 7, RoundingRule = "round" };

        SchemaChecker.CheckFormSchema(ReplaceBomColumn(bom, "qty", column => column with { Quantity = quantity })).ShouldBe(
        [
            "details[lines].fields[qty].quantity.scale: must be within 0..6",
            "details[lines].fields[qty].quantity.roundingRule: 'round' is not supported",
        ]);
    }

    [Fact]
    public void CheckFormSchema_UnitFromNotReference_ReportsUnitFrom()
    {
        var bom = ContractSamples.Read<FormSchema>("bom.form.json");
        var quantity = new QuantityOptions { UnitFrom = "row.remark" };

        SchemaChecker.CheckFormSchema(ReplaceBomColumn(bom, "qty", column => column with { Quantity = quantity }))
            .ShouldBe(["details[lines].fields[qty].quantity.unitFrom: 'row.remark' is not a reference field"]);
    }

    [Fact]
    public void CheckFormSchema_RowPathOutsideDetail_ReportsRowPath()
    {
        var field = new FormFieldSchema
        {
            Key = "ext.qty",
            Type = FieldType.Decimal,
            Source = FieldSource.Custom,
            Label = "x",
            Quantity = new QuantityOptions { UnitFrom = "row.childMaterialId" },
        };

        SchemaChecker.CheckFormSchema(WithExtraField(field))
            .ShouldBe(["fields[ext.qty].quantity.unitFrom: 'row.' path 'row.childMaterialId' is only allowed in detail fields"]);
    }

    [Fact]
    public void CheckFormSchema_ParamsWithUnknownSourceOrBadName_ReportsParams()
    {
        var bom = ContractSamples.Read<FormSchema>("bom.form.json");
        Dictionary<string, string> parameters = new() { ["material_id"] = "parentMaterialId", ["routingId"] = "routingId" };

        SchemaChecker.CheckFormSchema(ReplaceBomColumn(bom, "routingStepId", column => column with
        {
            Reference = column.Reference! with { Params = parameters },
        })).ShouldBe(
        [
            "details[lines].fields[routingStepId].reference.params: invalid parameter name 'material_id'",
            "details[lines].fields[routingStepId].reference.params: unknown field 'routingId'",
        ]);
    }

    [Fact]
    public void CheckFormSchema_FillTargetingItselfOrFormula_ReportsFill()
    {
        var routing = ContractSamples.Read<FormSchema>("routing.form.json");
        Dictionary<string, string> fill = new() { ["row.processId"] = "id", ["row.standardHours"] = "hours", ["row.missing"] = "x" };
        var detail = routing.Details![0];
        var columns = detail.Fields.Select(column => column.Key == "processId"
            ? column with { Reference = column.Reference! with { Fill = fill } }
            : column).ToList();

        SchemaChecker.CheckFormSchema(routing with { Details = [detail with { Fields = columns }] }).ShouldBe(
        [
            "details[steps].fields[processId].reference.fill: target 'row.processId' cannot be the field itself or a formula field",
            "details[steps].fields[processId].reference.fill: target 'row.standardHours' cannot be the field itself or a formula field",
            "details[steps].fields[processId].reference.fill: unknown field 'row.missing'",
        ]);
    }

    [Fact]
    public void CheckListSchema_OperatorOutsideMatrix_ReportsOperator()
    {
        var field = ListField("ext.customer_part_no") with { Operators = [FilterOperator.Between] };

        SchemaChecker.CheckListSchema(ReplaceListField(field))
            .ShouldContain("fields[ext.customer_part_no]: operator 'between' is not allowed for type 'text'");
    }

    [Fact]
    public void CheckListSchema_FilterableWithoutOperators_ReportsOperators()
    {
        var field = ListField("ext.customer_part_no") with { Operators = null };

        SchemaChecker.CheckListSchema(ReplaceListField(field))
            .ShouldContain("fields[ext.customer_part_no]: filterable field requires operators");
    }

    [Fact]
    public void CheckListSchema_SortableMultiSelect_ReportsSortable()
    {
        var field = ListField("ext.colors") with { Sortable = true };

        SchemaChecker.CheckListSchema(ReplaceListField(field)).ShouldContain("fields[ext.colors]: type 'multiSelect' cannot be sortable");
    }

    [Fact]
    public void CheckListSchema_FormulaUsesResultTypeOperators()
    {
        var field = ListField("ext.unit_weight_kg") with { Filterable = true, Operators = [FilterOperator.Between, FilterOperator.Contains] };

        SchemaChecker.CheckListSchema(ReplaceListField(field)).ShouldBe(
            ["fields[ext.unit_weight_kg]: operator 'contains' is not allowed for type 'decimal'"]);
    }

    [Fact]
    public void CheckListSchema_InvalidLayout_ReportsEachProblem()
    {
        var schema = _list with
        {
            Columns = [.. _list.Columns, new ListColumn { Key = "ext.missing" }, new ListColumn { Key = "code", Width = 0 }],
            DefaultSort = [new SortSpec { Field = "spec", Direction = SortDirection.Asc }],
            PageSizes = [20, 500],
            DefaultPageSize = 30,
            Export = new ExportOptions { Enabled = true, SyncMaxRows = 0 },
        };

        SchemaChecker.CheckListSchema(schema).ShouldBe(
            [
                "columns[ext.missing]: unknown field",
                "columns[code]: duplicate column",
                "columns[code].width: must be positive",
                "defaultSort[spec]: field is not sortable",
                "pageSizes: must be non-empty and within 1..200",
                "defaultPageSize: must be one of pageSizes",
                "export.syncMaxRows: must be positive",
            ],
            ignoreOrder: true);
    }

    [Theory]
    [InlineData("""{ "field": "ext.remark", "operator": "contains", "value": "x" }""", "filters[0]: field 'ext.remark' is not filterable")]
    [InlineData("""{ "field": "name", "operator": "isEmpty" }""", "filters[0]: operator 'isEmpty' is not allowed for field 'name'")]
    [InlineData("""{ "field": "code", "operator": "in", "value": [] }""", "filters[0].value: invalid value for operator 'in'")]
    [InlineData("""{ "field": "code", "operator": "eq" }""", "filters[0].value: invalid value for operator 'eq'")]
    [InlineData("""{ "field": "ext.safety_stock", "operator": "between", "value": ["1"] }""", "filters[0].value: invalid value for operator 'between'")]
    [InlineData("""{ "field": "ext.safety_stock", "operator": "gte", "value": 1.5 }""", "filters[0].value: invalid value for operator 'gte'")]
    [InlineData("""{ "field": "ext.colors", "operator": "contains", "value": "green" }""", "filters[0].value: invalid value for operator 'contains'")]
    [InlineData("""{ "field": "ext.drawings", "operator": "isEmpty", "value": "x" }""", "filters[0].value: invalid value for operator 'isEmpty'")]
    [InlineData("""{ "field": "categoryId", "operator": "eq", "value": "not-a-uuid" }""", "filters[0].value: invalid value for operator 'eq'")]
    [InlineData("""{ "field": "createdAt", "operator": "gte", "value": "2026-12-01T00:00:00" }""", "filters[0].value: invalid value for operator 'gte'")]
    public void CheckListQuery_WithInvalidFilter_ReportsFilter(string condition, string expected)
    {
        var request = new ListQueryRequest { Filters = [JsonSerializer.Deserialize<FilterCondition>(condition, SchemaJson.Options)!] }; // 字面量 JSON 不为 null

        SchemaChecker.CheckListQuery(_list, request).ShouldBe([expected]);
    }

    [Fact]
    public void CheckListQuery_WithInvalidSortAndPaging_ReportsEach()
    {
        var request = new ListQueryRequest
        {
            Sort = [new SortSpec { Field = "spec", Direction = SortDirection.Asc }, new SortSpec { Field = "code", Direction = SortDirection.Asc }, new SortSpec { Field = "code", Direction = SortDirection.Desc }],
            Page = 0,
            PageSize = 201,
        };

        SchemaChecker.CheckListQuery(_list, request).ShouldBe(
            ["sort[spec]: field is not sortable", "sort[code]: duplicate sort field", "page: must be >= 1", "pageSize: must be within 1..200"],
            ignoreOrder: true);
    }

    [Fact]
    public void CheckExport_WithInvalidColumns_ReportsEach()
    {
        var schema = _list with { Export = new ExportOptions { Enabled = false, SyncMaxRows = 5000 } };
        var request = new ExportRequest { Columns = ["code", "code", "ext.drawings", "ext.missing"] };

        SchemaChecker.CheckExport(schema, request).ShouldBe(
            ["export: not enabled", "columns[code]: duplicate column", "columns[ext.drawings]: field is not exportable", "columns[ext.missing]: unknown field"],
            ignoreOrder: true);
    }

    private static FormFieldSchema Text(string key) =>
        new() { Key = key, Type = FieldType.Text, Source = FieldSource.Custom, Label = "x" };

    private static FormGroup Group(string code, params string[] fields) => new() { Code = code, Title = "x", Fields = fields };

    private static FormSchema WithExtraField(FormFieldSchema field) => _form with
    {
        Fields = [.. _form.Fields, field],
        Groups = [.. _form.Groups, Group("extra", field.Key)],
    };

    private static FormSchema ReplaceBomColumn(FormSchema bom, string key, Func<FormFieldSchema, FormFieldSchema> change)
    {
        var detail = bom.Details![0];
        return bom with { Details = [detail with { Fields = [.. detail.Fields.Select(column => column.Key == key ? change(column) : column)] }] };
    }

    private static ListFieldSchema ListField(string key) => _list.Fields.Single(field => field.Key == key);

    private static ListSchema ReplaceListField(ListFieldSchema field) => _list with
    {
        Fields = [.. _list.Fields.Select(existing => existing.Key == field.Key ? field : existing)],
    };

    private static string Name<TEnum>(TEnum value)
        where TEnum : struct, Enum => JsonSerializer.Serialize(value, SchemaJson.Options).Trim('"');
}
