namespace Platform.Kernel.Data.UnitTests;

public class SnakeCaseTests
{
    [Theory]
    [InlineData("Material", "material")]
    [InlineData("MaterialCategory", "material_category")]
    [InlineData("BomLine", "bom_line")]
    [InlineData("AppUserDepartment", "app_user_department")]
    [InlineData("HTTPRequest", "http_request")]
    [InlineData("Line2", "line2")]
    public void Convert_PascalCase_ReturnsSnakeCase(string input, string expected)
    {
        SnakeCase.Convert(input).ShouldBe(expected);
    }
}
