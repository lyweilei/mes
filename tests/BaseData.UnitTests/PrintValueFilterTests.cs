using System.Text.Json.Nodes;
using BaseData.Api.Printing;
using Platform.Kernel.Metadata;
using Platform.Kernel.Permissions;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

namespace BaseData.UnitTests;

/// <summary>打印值的字段权限与自定义字段（FE-306 评审跟进）：隐藏字段不印，可见的自定义字段按文本印出。</summary>
public sealed class PrintValueFilterTests
{
    private const string Object = "basedata.material";

    private static readonly ObjectFieldSet _fields = new(Object, "r1",
    [
        new ObjectField { Key = "code", Source = FieldSource.System, Type = FieldType.Text },
        new ObjectField { Key = "spec", Source = FieldSource.System, Type = FieldType.Text },
        new ObjectField { Key = "ext.customer_no", Source = FieldSource.Custom, Type = FieldType.Text },
        new ObjectField { Key = "ext.grade", Source = FieldSource.Custom, Type = FieldType.Select, Options = [new FieldOption { Value = "a", Label = "甲级" }] },
        new ObjectField { Key = "ext.hidden_note", Source = FieldSource.Custom, Type = FieldType.Text },
    ]);

    private static PrintValueFilter Filter(params string[] hidden) =>
        new(new FakeFields(), new FakeAccess(hidden), new LocaleResources(new Dictionary<string, string>()));

    private static readonly Dictionary<string, string?> _system = new() { ["code"] = "M-1", ["spec"] = "120×80" };

    private static readonly JsonObject _ext = new() { ["customer_no"] = "C-9", ["grade"] = "a", ["hidden_note"] = "机密" };

    [Fact]
    public async Task Build_HiddenSystemAndCustomFields_AreNotPrinted()
    {
        var filter = Filter("spec", "ext.hidden_note");
        var visible = await filter.VisibleFieldsAsync(Object, TestContext.Current.CancellationToken);

        var values = filter.Build(_system, _ext, visible);

        values.ShouldNotContainKey("spec");
        values.ShouldNotContainKey("ext.hidden_note");
        values["code"].ShouldBe("M-1");
    }

    [Fact]
    public async Task Build_VisibleCustomFields_ArePrintedAsText()
    {
        var filter = Filter();
        var visible = await filter.VisibleFieldsAsync(Object, TestContext.Current.CancellationToken);

        var values = filter.Build(_system, _ext, visible);

        values["ext.customer_no"].ShouldBe("C-9");
        values["ext.grade"].ShouldBe("甲级");
        values["spec"].ShouldBe("120×80");
    }

    [Fact]
    public async Task Build_ExtraSummaryKey_IsKept_EvenThoughNotAField()
    {
        var filter = Filter();
        var visible = await filter.VisibleFieldsAsync(Object, TestContext.Current.CancellationToken);

        var values = filter.Build(new Dictionary<string, string?> { ["code"] = "R-1", ["materials"] = "P-1 成品" }, [], visible, "materials");

        values["materials"].ShouldBe("P-1 成品");
    }

    private sealed class FakeFields : IObjectFieldProvider
    {
        public Task<ObjectFieldSet?> GetAsync(string objectCode, CancellationToken cancellationToken) => Task.FromResult<ObjectFieldSet?>(_fields);
    }

    private sealed class FakeAccess(string[] hidden) : IFieldAccessProvider
    {
        public Task<FieldAccess> GetAsync(string objectCode, CancellationToken cancellationToken) =>
            Task.FromResult(new FieldAccess(hidden.ToDictionary(key => key, _ => FieldAccessKind.Hidden)));
    }
}
