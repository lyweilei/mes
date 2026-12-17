using System.Text.Json;
using BuildingBlocks.Errors;
using Platform.Kernel.Errors;
using Platform.Kernel.Forms;
using Platform.Kernel.Metadata;
using Platform.Kernel.Schemas;

using static Platform.Kernel.UnitTests.Forms.FormValueValidatorTests;

namespace Platform.Kernel.UnitTests.Forms;

/// <summary>明细子表（契约 §4.4、ADR 0057）：Schema 产出、行校验、按 id 对比。</summary>
public class DetailFormTests
{
    private static readonly Guid _row1 = Guid.Parse("01930000-0000-7000-8000-0000000000a1");
    private static readonly Guid _row2 = Guid.Parse("01930000-0000-7000-8000-0000000000a2");

    private static readonly ObjectFieldSet _header = new(
        "basedata.bom", "r-h",
        [new ObjectField { Key = "code", Source = FieldSource.System, Type = FieldType.Text, LabelKey = "f.code", Required = true }]);

    private static readonly ObjectFieldSet _lineFields = new(
        "basedata.bom_line", "r-l",
        [
            new ObjectField { Key = "lineNo", Source = FieldSource.System, Type = FieldType.Integer, LabelKey = "f.line_no", Immutable = true },
            new ObjectField { Key = "qty", Source = FieldSource.System, Type = FieldType.Decimal, LabelKey = "f.qty", Required = true, Scale = 3 },
            new ObjectField { Key = "ext.position", Source = FieldSource.Custom, Type = FieldType.Text, Label = "位号", Rules = new FieldRules { MaxLength = 3 } },
        ]);

    private static DetailDeclaration Lines(bool isReadonly = false, int? min = null, int? max = null) => new()
    {
        Key = "lines",
        ObjectCode = "basedata.bom_line",
        TitleKey = "ui.bom.lines",
        Fields = _lineFields,
        MinRows = min,
        MaxRows = max,
        Readonly = isReadonly,
    };

    private static FormSchema Build(FormMode mode, FormLayout? layout = null, DetailDeclaration? lines = null) =>
        FormSchemaBuilder.Build(_header, mode, layout, [lines ?? Lines(min: 1, max: 3)]);

    private static string[] Errors(Result result) => result.IsSuccess
        ? []
        : [.. result.Error.FieldErrors!.Select(error => $"{error.Field}:{error.Code}")];

    private static Dictionary<string, IReadOnlyList<KeyValuePair<Guid, IReadOnlyDictionary<string, JsonElement>>>> Previous() =>
        new()
        {
            ["lines"] =
            [
                new(_row1, Values("""{"lineNo":1,"qty":"2","ext":{"position":"R1"}}""")),
                new(_row2, Values("""{"lineNo":2,"qty":"3"}""")),
            ],
        };

    [Theory]
    [InlineData(FormMode.Create)]
    [InlineData(FormMode.Edit)]
    [InlineData(FormMode.View)]
    public void Build_ProducesDetailThatPassesChecker(FormMode mode)
    {
        var schema = Build(mode);

        SchemaChecker.CheckFormSchema(schema).ShouldBeEmpty();
        var detail = schema.Details.ShouldHaveSingleItem();
        detail.Key.ShouldBe("lines");
        detail.ObjectCode.ShouldBe("basedata.bom_line");
        detail.Fields.Select(field => field.Key).ShouldBe(["lineNo", "qty", "ext.position"]);
        detail.MinRows.ShouldBe(1);
        detail.MaxRows.ShouldBe(3);
        detail.Readonly.ShouldBe(mode == FormMode.View ? true : null);
        schema.Revision.ShouldBe("r-h.r-l");
    }

    private static readonly ObjectFieldSet _pickerFields = new(
        "basedata.process_user", "r-p",
        [new ObjectField { Key = "userId", Source = FieldSource.System, Type = FieldType.Reference, LabelKey = "f.user", Reference = new ReferenceOptions { ObjectCode = "basedata.user", LookupUrl = "/api/basedata/users/lookup" } }]);

    private static DetailDeclaration Picker(string? pickerColumn = "userId") => new()
    {
        Key = "users",
        ObjectCode = "basedata.process_user",
        TitleKey = "ui.process.users",
        Fields = _pickerFields,
        PickerColumn = pickerColumn,
    };

    [Fact]
    public void Build_WithPickerDeclaration_EmitsPickerLayout()
    {
        var schema = FormSchemaBuilder.Build(_header, FormMode.Edit, null, [Picker()]);

        var detail = schema.Details.ShouldHaveSingleItem();
        detail.Layout.ShouldBe(DetailLayout.Picker);
        detail.PickerColumn.ShouldBe("userId");
        SchemaChecker.CheckFormSchema(schema).ShouldBeEmpty();
    }

    [Fact]
    public void Build_WithoutPickerDeclaration_LeavesLayoutUnset()
    {
        var detail = Build(FormMode.Edit).Details.ShouldHaveSingleItem();

        detail.Layout.ShouldBeNull();
        detail.PickerColumn.ShouldBeNull();
    }

    [Fact]
    public void Build_WhenPickerColumnRemovedByFieldPermission_OmitsDetail()
    {
        var noColumn = new ObjectFieldSet("basedata.process_user", "r-p", []);
        var declaration = Picker() with { Fields = noColumn };

        var schema = FormSchemaBuilder.Build(_header, FormMode.Edit, null, [declaration]);

        (schema.Details ?? []).ShouldBeEmpty();
    }

    [Fact]
    public void Build_WithDetailLayout_OrdersHidesAndAppliesDefaults()
    {
        var layout = new FormLayout
        {
            FormCode = "basedata.bom.x",
            RevisionSuffix = ".fx1",
            Columns = 2,
            Groups = [new FormLayoutGroup { Code = "a", Title = "甲", Fields = [new FormLayoutField { Key = "code" }] }],
            Details =
            [
                new FormLayoutDetail
                {
                    Key = "lines",
                    Columns =
                    [
                        new FormLayoutDetailColumn { Key = "qty", Width = 120, DefaultValue = JsonDocument.Parse("\"1\"").RootElement },
                        new FormLayoutDetailColumn { Key = "gone" },
                        new FormLayoutDetailColumn { Key = "lineNo", Hidden = true, Readonly = true },
                    ],
                },
            ],
        };

        var detail = Build(FormMode.Edit, layout).Details!.Single();

        detail.Fields.Select(field => field.Key).ShouldBe(["qty", "lineNo", "ext.position"]); // 未放置的列追加在最后
        detail.Fields[0].Width.ShouldBe(120);
        detail.Fields[0].DefaultValue.ShouldNotBeNull(); // 子表默认值在编辑表单也下发
        detail.Fields[1].Hidden.ShouldBe(true);
        detail.Fields[1].Readonly.ShouldBe(true);
        SchemaChecker.CheckFormSchema(Build(FormMode.Edit, layout)).ShouldBeEmpty();
    }

    [Fact]
    public void Build_DetailKeyClashingWithHeaderField_Throws() =>
        Should.Throw<ArgumentException>(() => FormSchemaBuilder.Build(_header, FormMode.Create, null, [Lines() with { Key = "code" }]));

    [Fact]
    public void Validate_ValidRows_Succeeds() =>
        FormSubmission.Validate(
            Build(FormMode.Edit),
            Values("""{"code":"B1","lines":[{"id":"01930000-0000-7000-8000-0000000000a1","qty":"5","ext":{"position":"R2"}},{"id":null,"qty":"1.5"}]}"""),
            Values("""{"code":"B1"}"""), Previous()).IsSuccess.ShouldBeTrue();

    [Fact]
    public void Validate_CellErrors_UseRowPaths() =>
        Errors(FormSubmission.Validate(
            Build(FormMode.Edit),
            Values("""{"lines":[{"id":null,"qty":null},{"id":null,"qty":"1.2345","ext":{"position":"abcd"}}]}"""),
            Values("""{"code":"B1"}"""), Previous()))
            .ShouldBe(["lines[0].qty:validation.required", "lines[1].qty:validation.decimal_scale", "lines[1].ext.position:validation.max_length"]);

    [Fact]
    public void Validate_UnknownRowId_IsRowLevelError() =>
        Errors(FormSubmission.Validate(
            Build(FormMode.Edit),
            Values("""{"lines":[{"id":"01930000-0000-7000-8000-0000000000ff","qty":"1"},{"id":"01930000-0000-7000-8000-0000000000a1","qty":"1"},{"id":"01930000-0000-7000-8000-0000000000a1","qty":"1"}]}"""),
            Values("""{"code":"B1"}"""), Previous()))
            .ShouldBe(["lines[0]:validation.row_unknown", "lines[2]:validation.row_unknown"]);

    [Fact]
    public void Validate_RowCountLimits_AreReportedOnTheDetail()
    {
        Errors(FormSubmission.Validate(Build(FormMode.Create), Values("""{"code":"B1","lines":[]}"""))).ShouldBe(["lines:validation.min_rows"]);
        Errors(FormSubmission.Validate(Build(FormMode.Create), Values("""{"code":"B1"}"""))).ShouldBe(["lines:validation.min_rows"]);

        var four = string.Join(',', Enumerable.Repeat("""{"id":null,"qty":"1"}""", 4));
        Errors(FormSubmission.Validate(Build(FormMode.Create), Values($$"""{"code":"B1","lines":[{{four}}]}"""))).ShouldBe(["lines:validation.max_rows"]);
    }

    [Fact]
    public void Validate_NoMaxRows_HasNoSystemLimit()
    {
        var many = string.Join(',', Enumerable.Repeat("""{"id":null,"qty":"1"}""", 1500));
        FormSubmission.Validate(Build(FormMode.Create, lines: Lines()), Values($$"""{"code":"B1","lines":[{{many}}]}""")).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void Validate_EditWithoutDetail_LeavesRowsUntouched() =>
        FormSubmission.Validate(Build(FormMode.Edit), Values("""{"code":"B2"}"""), Values("""{"code":"B1"}"""), Previous()).IsSuccess.ShouldBeTrue();

    [Fact]
    public void Validate_ReadonlyColumn_RejectsChangesAndNewValues()
    {
        // lineNo 在编辑表单是只读列？明细列不因 Immutable 只读，需由设计 / 声明置只读；这里用设计置只读
        var layout = new FormLayout
        {
            FormCode = "x",
            RevisionSuffix = ".f",
            Columns = 2,
            Groups = [new FormLayoutGroup { Code = "a", Title = "甲", Fields = [new FormLayoutField { Key = "code" }] }],
            Details = [new FormLayoutDetail { Key = "lines", Columns = [new FormLayoutDetailColumn { Key = "lineNo", Readonly = true }] }],
        };
        var schema = Build(FormMode.Edit, layout);

        // 已有行值不变 → 通过；改变 → 拒绝；新行带值 → 拒绝；新行为空 → 通过
        FormSubmission.Validate(schema, Values("""{"lines":[{"id":"01930000-0000-7000-8000-0000000000a1","lineNo":1,"qty":"2"},{"id":null,"qty":"1"}]}"""), Values("""{"code":"B1"}"""), Previous())
            .IsSuccess.ShouldBeTrue();
        FormSubmission.Validate(schema, Values("""{"lines":[{"id":"01930000-0000-7000-8000-0000000000a1","lineNo":9,"qty":"2"}]}"""), Values("""{"code":"B1"}"""), Previous())
            .Error.Code.ShouldBe(PermErrors.FieldReadonly);
        FormSubmission.Validate(schema, Values("""{"lines":[{"id":null,"lineNo":9,"qty":"2"}]}"""), Values("""{"code":"B1"}"""), Previous())
            .Error.Code.ShouldBe(PermErrors.FieldReadonly);
    }

    [Fact]
    public void Validate_ReadonlyDetail_RejectsAddRemoveButAllowsSameRows()
    {
        var schema = Build(FormMode.Edit, lines: Lines(isReadonly: true));
        const string Row1 = """{"id":"01930000-0000-7000-8000-0000000000a1","lineNo":1,"qty":"2","ext":{"position":"R1"}}""";
        const string Row2 = """{"id":"01930000-0000-7000-8000-0000000000a2","lineNo":2,"qty":"3"}""";

        FormSubmission.Validate(schema, Values($$"""{"lines":[{{Row1}},{{Row2}}]}"""), Values("""{"code":"B1"}"""), Previous()).IsSuccess.ShouldBeTrue();
        FormSubmission.Validate(schema, Values($$"""{"lines":[{{Row2}},{{Row1}}]}"""), Values("""{"code":"B1"}"""), Previous()).Error.Code.ShouldBe(PermErrors.FieldReadonly); // 调序
        FormSubmission.Validate(schema, Values($$"""{"lines":[{{Row1}}]}"""), Values("""{"code":"B1"}"""), Previous()).Error.Code.ShouldBe(PermErrors.FieldReadonly);
        FormSubmission.Validate(schema, Values($$"""{"lines":[{{Row1}},{{Row2}},{"id":null,"qty":"1"}]}"""), Values("""{"code":"B1"}"""), Previous()).Error.Code.ShouldBe(PermErrors.FieldReadonly);
    }

    [Fact]
    public void Validate_MalformedRows_AreBadRequests()
    {
        foreach (var json in new[]
        {
            """{"lines":{"qty":"1"}}""",
            """{"lines":[1]}""",
            """{"lines":[{"id":"not-a-guid","qty":"1"}]}""",
            """{"lines":[{"id":null,"qty":"1","ext":5}]}""",
            """{"lines":[{"id":null,"qty":"1","qty":"2"}]}""",
        })
        {
            FormSubmission.Validate(Build(FormMode.Create), Values(json)).Error.Code.ShouldBe(CommonErrors.RequestInvalid, json);
        }

        // 子表里不认识的列
        FormSubmission.Validate(Build(FormMode.Create), Values("""{"lines":[{"id":null,"qty":"1","nope":1}]}""")).Error.Code.ShouldBe(PermErrors.FieldReadonly);
    }

    [Fact]
    public void Diff_SplitsAddedModifiedDeleted()
    {
        var rows = DetailRows.Read(JsonDocument.Parse("""[{"id":null},{"id":"01930000-0000-7000-8000-0000000000a2"}]""").RootElement)!;

        var changes = DetailRows.Diff([_row1, _row2], rows);

        changes.Added.ShouldBe([0]);
        changes.Modified.ShouldBe([(1, _row2)]);
        changes.DeletedIds.ShouldBe([_row1]);
        Should.Throw<ArgumentException>(() => DetailRows.Diff([_row1], rows));
    }
}
