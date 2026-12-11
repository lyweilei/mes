using Platform.Kernel.Modularity;
using Platform.Kernel.Schemas;
using static Platform.Kernel.UnitTests.Modularity.AppModuleCatalogTests;

namespace Platform.Kernel.UnitTests.Modularity;

/// <summary>业务对象声明的启动校验（BE-008，ADR 0009）。</summary>
public class BusinessObjectDefinitionTests
{
    [Fact]
    public void FromModules_WithValidBusinessObject_Succeeds()
    {
        var module = Module(new BusinessObjectDefinition("basedata.material", "basedata.material")
        {
            SystemFields =
            [
                new SystemFieldDefinition("code", FieldType.Text) { Required = true, Filterable = true },
                new SystemFieldDefinition("materialType", FieldType.Select) { Options = [new FieldOption { Value = "self_made", LabelKey = "enum.basedata.material_type.self_made" }] },
                new SystemFieldDefinition("weight", FieldType.Decimal) { Scale = 3 },
            ],
        });

        Should.NotThrow(() => AppModuleCatalog.FromModules([module]));
    }

    [Theory]
    [InlineData("production.material")]
    [InlineData("material")]
    [InlineData("basedata.Material")]
    [InlineData("basedata.material.extra")]
    public void FromModules_WithTableOutsideModuleSchema_Throws(string tableName)
    {
        var module = Module(new BusinessObjectDefinition("basedata.material", tableName));

        var exception = Should.Throw<InvalidOperationException>(() => AppModuleCatalog.FromModules([module]));

        exception.Message.ShouldContain(tableName);
    }

    [Theory]
    [InlineData("Code")]
    [InlineData("unit_name")]
    [InlineData("ext")]
    [InlineData("id")]
    public void FromModules_WithInvalidSystemFieldKey_Throws(string key)
    {
        var module = Module(new BusinessObjectDefinition("basedata.material", "basedata.material")
        {
            SystemFields = [new SystemFieldDefinition(key, FieldType.Text)],
        });

        Should.Throw<InvalidOperationException>(() => AppModuleCatalog.FromModules([module])).Message.ShouldContain($"'{key}'");
    }

    [Fact]
    public void FromModules_WithDuplicateSystemField_Throws()
    {
        var module = Module(new BusinessObjectDefinition("basedata.material", "basedata.material")
        {
            SystemFields = [new SystemFieldDefinition("code", FieldType.Text), new SystemFieldDefinition("code", FieldType.Text)],
        });

        Should.Throw<InvalidOperationException>(() => AppModuleCatalog.FromModules([module])).Message.ShouldContain("重复");
    }

    [Theory]
    [MemberData(nameof(InvalidSystemFields))]
    public void FromModules_WithInconsistentSystemFieldConfiguration_Throws(SystemFieldDefinition field)
    {
        var module = Module(new BusinessObjectDefinition("basedata.material", "basedata.material") { SystemFields = [field] });

        Should.Throw<InvalidOperationException>(() => AppModuleCatalog.FromModules([module]));
    }

    public static TheoryData<SystemFieldDefinition> InvalidSystemFields() =>
    [
        new SystemFieldDefinition("status", FieldType.Select),
        new SystemFieldDefinition("name", FieldType.Text) { Options = [new FieldOption { Value = "a", Label = "A" }] },
        new SystemFieldDefinition("qty", FieldType.Integer) { Scale = 2 },
        new SystemFieldDefinition("qty", FieldType.Decimal) { Scale = 7 },
        new SystemFieldDefinition("categoryId", FieldType.Reference),
        new SystemFieldDefinition("drawing", FieldType.Attachment),
        new SystemFieldDefinition("rate", FieldType.Formula),
    ];

    [Fact]
    public void FromModules_WithReferenceFieldHavingOptions_IsAccepted()
    {
        var module = Module(new BusinessObjectDefinition("basedata.material", "basedata.material")
        {
            SystemFields = [new SystemFieldDefinition("categoryId", FieldType.Reference) { Reference = _categoryReference }],
        });

        Should.NotThrow(() => AppModuleCatalog.FromModules([module]));
    }

    [Fact]
    public void FromModules_WithReferenceOptionsOnNonReferenceField_Throws()
    {
        var module = Module(new BusinessObjectDefinition("basedata.material", "basedata.material")
        {
            SystemFields = [new SystemFieldDefinition("name", FieldType.Text) { Reference = _categoryReference }],
        });

        Should.Throw<InvalidOperationException>(() => AppModuleCatalog.FromModules([module])).Message.ShouldContain("'name'");
    }

    [Theory]
    [InlineData("code", "field.basedata.material.code")]
    [InlineData("categoryId", "field.basedata.material.category_id")]
    [InlineData("defaultRoutingId", "field.basedata.material.default_routing_id")]
    public void FieldLabelKey_DerivesFromObjectCodeAndSnakeCaseKey(string key, string expected)
    {
        var businessObject = new BusinessObjectDefinition("basedata.material", "basedata.material");

        businessObject.FieldLabelKey(new SystemFieldDefinition(key, FieldType.Text)).ShouldBe(expected);
    }

    private static readonly ReferenceOptions _categoryReference = new() { ObjectCode = "basedata.material_category", LookupUrl = "/api/basedata/material-categories/lookup" };

    private static FakeModule Module(BusinessObjectDefinition businessObject) =>
        new("basedata") { BusinessObjects = [businessObject] };
}
