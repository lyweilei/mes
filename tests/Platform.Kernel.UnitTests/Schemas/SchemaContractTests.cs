using Platform.Kernel.Schemas;

namespace Platform.Kernel.UnitTests.Schemas;

public class SchemaContractTests
{
    [Theory]
    [InlineData("1.0")]
    [InlineData("1.1")]
    [InlineData("1.7")]
    [InlineData("1.12")]
    public void IsSupported_WithSameMajor_ReturnsTrue(string version) =>
        SchemaContract.IsSupported(version).ShouldBeTrue();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2.0")]
    [InlineData("0.9")]
    [InlineData("1")]
    [InlineData("1.0.0")]
    [InlineData("1.x")]
    [InlineData("v1.0")]
    public void IsSupported_WithOtherVersion_ReturnsFalse(string? version) =>
        SchemaContract.IsSupported(version).ShouldBeFalse();

    [Fact]
    public void Version_IsSupported() => SchemaContract.IsSupported(SchemaContract.Version).ShouldBeTrue();
}
