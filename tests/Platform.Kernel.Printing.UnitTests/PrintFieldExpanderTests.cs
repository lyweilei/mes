using Platform.Kernel.Metadata;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.Printing.UnitTests;

/// <summary>打印字段清单的引用展开（ADR 0098）：路径、深度上限、防环。</summary>
public class PrintFieldExpanderTests
{
    private static readonly Dictionary<string, ObjectFieldSet> _objects = new()
    {
        ["order"] = Set("order", Field("code", FieldType.Text), Ref("materialId", "material"), Ref("self", "order"), MultiRef("tags", "tag")),
        ["material"] = Set("material", Field("name", FieldType.Text), Ref("categoryId", "category")),
        ["category"] = Set("category", Field("name", FieldType.Text), Ref("parentId", "group")),
        ["group"] = Set("group", Field("name", FieldType.Text)),
        ["tag"] = Set("tag", Field("name", FieldType.Text)),
    };

    [Fact]
    public async Task Expand_ReferenceFields_AreExpandedWithPathKeysUpToDepth()
    {
        var fields = await new PrintFieldExpander(new FakeProvider(), maxDepth: 2).ExpandAsync("order", CancellationToken.None);

        var material = fields.Single(field => field.Key == "materialId");
        material.ReferenceObject.ShouldBe("material");
        material.Children!.Select(child => child.Key).ShouldBe(["materialId.name", "materialId.categoryId"]);

        var category = material.Children!.Single(child => child.Key == "materialId.categoryId");
        category.Children!.Select(child => child.Key).ShouldBe(["materialId.categoryId.name", "materialId.categoryId.parentId"]);

        // 第 3 层不再展开
        category.Children!.Single(child => child.Key == "materialId.categoryId.parentId").Children.ShouldBeNull();
    }

    [Fact]
    public async Task Expand_ZeroDepth_DoesNotExpand()
    {
        var fields = await new PrintFieldExpander(new FakeProvider(), maxDepth: 0).ExpandAsync("order", CancellationToken.None);

        fields.ShouldAllBe(field => field.Children == null);
        fields.Single(field => field.Key == "materialId").ReferenceObject.ShouldBe("material");
    }

    [Fact]
    public async Task Expand_ReferenceBackToAncestor_IsNotExpandedAgain()
    {
        var fields = await new PrintFieldExpander(new FakeProvider(), maxDepth: 2).ExpandAsync("order", CancellationToken.None);

        fields.Single(field => field.Key == "self").Children.ShouldBeNull();
    }

    [Fact]
    public async Task Expand_MultiReference_KeepsTargetButDoesNotExpand()
    {
        var fields = await new PrintFieldExpander(new FakeProvider(), maxDepth: 2).ExpandAsync("order", CancellationToken.None);

        var tags = fields.Single(field => field.Key == "tags");
        tags.ReferenceObject.ShouldBe("tag");
        tags.Children.ShouldBeNull();
    }

    [Fact]
    public async Task Expand_UnknownObject_ReturnsEmpty() =>
        (await new PrintFieldExpander(new FakeProvider(), maxDepth: 2).ExpandAsync("missing", CancellationToken.None)).ShouldBeEmpty();

    [Fact]
    public void SystemVariables_HaveUniqueKeysAndResourceKeys()
    {
        PrintSystemVariables.All.Select(item => item.Key).Distinct().Count().ShouldBe(PrintSystemVariables.All.Count);
        PrintSystemVariables.All.ShouldAllBe(item => item.LabelKey!.StartsWith("ui.kernel.print.sys.", StringComparison.Ordinal));
        PrintSystemVariables.All.Single(item => item.Key == PrintSystemVariables.FactoryLogo).Type.ShouldBe(FieldType.Image);
        PrintSystemVariables.IsSystemKey("sys.pages").ShouldBeTrue();
        PrintSystemVariables.IsSystemKey("code").ShouldBeFalse();
    }

    private static ObjectFieldSet Set(string code, params ObjectField[] fields) => new(code, "1", fields);

    private static ObjectField Field(string key, FieldType type) =>
        new() { Key = key, Source = FieldSource.System, Type = type, LabelKey = $"field.{key}" };

    private static ObjectField Ref(string key, string target) =>
        Field(key, FieldType.Reference) with { Reference = new ReferenceOptions { ObjectCode = target, LookupUrl = $"/api/{target}" } };

    private static ObjectField MultiRef(string key, string target) =>
        Field(key, FieldType.MultiReference) with { Reference = new ReferenceOptions { ObjectCode = target, LookupUrl = $"/api/{target}" } };

    private sealed class FakeProvider : IObjectFieldProvider
    {
        public Task<ObjectFieldSet?> GetAsync(string objectCode, CancellationToken cancellationToken) =>
            Task.FromResult(_objects.GetValueOrDefault(objectCode));
    }
}
