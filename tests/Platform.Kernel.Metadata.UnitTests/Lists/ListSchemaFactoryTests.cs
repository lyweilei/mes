using Platform.Kernel.Metadata.Lists;
using Platform.Kernel.Schemas;

using SortDirection = Platform.Kernel.Schemas.SortDirection;

namespace Platform.Kernel.Metadata.UnitTests.Lists;

/// <summary>字段清单 → 列表 Schema（契约 §5，BE-010）。</summary>
public class ListSchemaFactoryTests
{
    [Fact]
    public void Create_AllFieldTypes_PassesSchemaChecker()
    {
        var schema = ListTestFields.Schema();

        SchemaChecker.CheckListSchema(schema).ShouldBeEmpty();
        schema.SchemaVersion.ShouldBe(SchemaContract.Version);
        schema.ObjectCode.ShouldBe(ListTestFields.ObjectCode);
        schema.ListCode.ShouldBe("basedata.material.default");
        schema.Revision.ShouldBe("r-test");
        schema.PageSizes.ShouldBe([20, 50, 100, 200]);
        schema.DefaultPageSize.ShouldBe(20);
        schema.Export.ShouldBe(new ExportOptions { Enabled = true, SyncMaxRows = 5000 });
    }

    [Fact]
    public void Create_Fields_AreListVisibleOrFilterable_InFieldSetOrder()
    {
        var schema = ListTestFields.Schema();

        schema.Fields.Select(field => field.Key).ShouldNotContain("ext.hidden");
        schema.Fields.Select(field => field.Key).ShouldContain("ext.list_only");
        schema.Fields[0].Key.ShouldBe("code");
        schema.Columns.Select(column => column.Key).ShouldBe(schema.Fields.Select(field => field.Key));
    }

    [Fact]
    public void Create_FilterableField_GetsFullOperatorRowOfItsType()
    {
        var schema = ListTestFields.Schema();

        foreach (var field in schema.Fields.Where(field => field.Filterable == true))
        {
            field.Operators.ShouldBe(FilterOperatorMatrix.ByType[field.Type], field.Key);
        }

        var listOnly = schema.Fields.Single(field => field.Key == "ext.list_only");
        listOnly.Filterable.ShouldBeNull();
        listOnly.Operators.ShouldBeNull();
        listOnly.Exportable.ShouldBe(false);
    }

    [Theory]
    [InlineData("code", true)]
    [InlineData("qty", true)]
    [InlineData("isKey", true)]
    [InlineData("remark", null)]
    [InlineData("tags", null)]
    [InlineData("files", null)]
    [InlineData("ext.colors", null)]
    [InlineData("ext.note", null)]
    [InlineData("ext.dec", true)]
    public void Create_Sortable_ExcludesMultiSelectTextareaAttachment(string key, bool? sortable)
    {
        ListTestFields.Schema().Fields.Single(field => field.Key == key).Sortable.ShouldBe(sortable);
    }

    [Fact]
    public void Create_CopiesLabelsOptionsAndScale()
    {
        var schema = ListTestFields.Schema();

        var code = schema.Fields.Single(field => field.Key == "code");
        code.Source.ShouldBe(FieldSource.System);
        code.LabelKey.ShouldBe("field.basedata.material.code");
        code.Label.ShouldBeNull();

        var dec = schema.Fields.Single(field => field.Key == "ext.dec");
        dec.Source.ShouldBe(FieldSource.Custom);
        dec.Label.ShouldBe("dec");
        dec.Scale.ShouldBe(3);

        schema.Fields.Single(field => field.Key == "ext.grade").Options.ShouldBe(ListTestFields.Choices);
    }

    [Fact]
    public void Create_DefaultSort_IsFirstSortableSystemFieldAscending()
    {
        var schema = ListTestFields.Schema();

        schema.DefaultSort.ShouldNotBeNull().ShouldBe([new SortSpec { Field = "code", Direction = SortDirection.Asc }]);
    }

    [Fact]
    public void Create_ReferenceAndFormulaWithoutConfig_AreLeftOut()
    {
        var fieldSet = new ObjectFieldSet(
            ListTestFields.ObjectCode,
            "r",
            [
                new ObjectField { Key = "categoryId", Source = FieldSource.System, Type = FieldType.Reference, LabelKey = "field.x.category", Filterable = true, ListVisible = true },
                new ObjectField { Key = "ext.weight", Source = FieldSource.Custom, Type = FieldType.Formula, Label = "w", ListVisible = true },
            ]);

        var schema = ListSchemaFactory.Create(fieldSet);

        schema.Fields.ShouldBeEmpty();
        schema.Columns.ShouldBeEmpty();
        schema.DefaultSort.ShouldBeNull();
        SchemaChecker.CheckListSchema(schema).ShouldBeEmpty();
    }
}
