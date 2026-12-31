using System.Text.Json.Nodes;
using BaseData.Api.Printing;
using Platform.Kernel.Metadata;
using Platform.Kernel.Schemas;

namespace BaseData.UnitTests;

/// <summary>打印数据源取附件与引用展开值的辅助（BE-325）。</summary>
public sealed class PrintValueFilterTests
{
    private static ObjectField Field(string key, FieldType type, FieldSource source) => new() { Key = key, Source = source, Type = type };

    private static ObjectFieldSet Fields(params ObjectField[] fields) => new("basedata.material", "r1", fields);

    [Fact]
    public void Attachments_ReturnsIdsOfVisibleCustomImageAndAttachmentFields()
    {
        var first = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();
        var ext = new JsonObject
        {
            ["photo"] = new JsonArray(first.ToString(), second.ToString(), "not-a-guid"),
            ["doc"] = new JsonArray(),
            ["hidden"] = new JsonArray(Guid.CreateVersion7().ToString()),
            ["note"] = "text",
        };
        var visible = Fields(
            Field("ext.photo", FieldType.Image, FieldSource.Custom),
            Field("ext.doc", FieldType.Attachment, FieldSource.Custom),
            Field("ext.note", FieldType.Text, FieldSource.Custom));

        var result = PrintValueFilter.Attachments(ext, visible);

        result.Keys.ShouldBe(["ext.photo"]);
        result["ext.photo"].ShouldBe([first, second]);
    }

    [Fact]
    public void Related_GivesCodeAndNameOnlyForVisibleReference()
    {
        var visible = Fields(Field("uomId", FieldType.Reference, FieldSource.System));

        PrintValueFilter.Related("uomId", visible, "PCS", "个").ShouldBe(new Dictionary<string, string?> { ["uomId.code"] = "PCS", ["uomId.name"] = "个" });
        PrintValueFilter.Related("defaultRoutingId", visible, "R1", "主路线").ShouldBeEmpty();
        PrintValueFilter.Related("uomId", visible, null, null).ShouldBeEmpty();
    }
}
