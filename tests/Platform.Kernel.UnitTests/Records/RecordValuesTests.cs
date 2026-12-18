using System.Text.Json;
using Platform.Kernel.Records;

namespace Platform.Kernel.UnitTests.Records;

/// <summary>记录值读取：多值引用（契约 1.3 <c>multiReference</c>）。</summary>
public class RecordValuesTests
{
    private static readonly RecordInputField[] _fields = [new("departmentIds", RecordInputKind.MultiReference)];

    private static RecordValues Read(string json) =>
        new(new Dictionary<string, JsonElement> { ["departmentIds"] = JsonDocument.Parse(json).RootElement.Clone() }, _fields);

    [Fact]
    public void References_ReadsUuidArray()
    {
        var a = Guid.CreateVersion7();
        var b = Guid.CreateVersion7();
        var values = Read($"[\"{a}\",\"{b}\"]");

        values.References("departmentIds").ShouldBe([a, b]);
        values.Problem.ShouldBeNull();
    }

    [Fact]
    public void References_NullOrMissing_IsEmpty()
    {
        Read("null").References("departmentIds").ShouldBeEmpty();
        Read("[]").References("departmentIds").ShouldBeEmpty();
        Read("[]").References("other").ShouldBeEmpty();
        Read("null").Problem.ShouldBeNull();
    }

    [Theory]
    [InlineData("\"d\"")]
    [InlineData("[\"not-a-uuid\"]")]
    [InlineData("[1]")]
    public void References_WrongShape_IsRequestInvalid(string json)
    {
        var values = Read(json);

        values.References("departmentIds").ShouldBeEmpty();
        values.Problem.ShouldNotBeNull();
    }
}
