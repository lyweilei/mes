namespace Platform.Kernel.Printing.UnitTests;

public sealed class PrintTextTests
{
    private static readonly Dictionary<string, string?> _values = new() { ["code"] = "M-1", ["name"] = "螺栓", ["empty"] = null };

    [Theory]
    [InlineData("编码：{{code}}", "编码：M-1")]
    [InlineData("{{ code }}/{{name}}", "M-1/螺栓")]
    [InlineData("无占位符", "无占位符")]
    [InlineData("缺失：{{nope}}|空：{{empty}}", "缺失：|空：")]
    [InlineData("{{code}}{{code}}", "M-1M-1")]
    [InlineData("半个{{code", "半个{{code")]
    public void Resolve_ReplacesPlaceholders(string template, string expected) =>
        PrintText.Resolve(template, _values).ShouldBe(expected);

    [Fact]
    public void Keys_ExcludesPageTokens() =>
        PrintText.Keys("{{code}} 第 {{page}}/{{pages}} 页 {{ext.color}}").ShouldBe(["code", "ext.color"]);

    [Fact]
    public void Resolve_DoesNotReinterpretValues() =>
        PrintText.Resolve("{{a}}", new Dictionary<string, string?> { ["a"] = "{{b}}", ["b"] = "x" }).ShouldBe("{{b}}");
}
