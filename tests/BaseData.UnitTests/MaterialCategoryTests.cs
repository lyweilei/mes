using BaseData.Domain.MaterialCategories;

namespace BaseData.UnitTests;

/// <summary>物料分类领域规则（BE-114）。</summary>
public class MaterialCategoryTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 11, 0, 0, 0, TimeSpan.Zero);
    private static readonly Guid _user = Guid.CreateVersion7();

    [Fact]
    public void Create_Valid_TrimsAndNormalizes()
    {
        var result = MaterialCategory.Create(" C-1 ", " 结构件 ", null, "  ", [], _now, _user);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Code.ShouldBe("C-1");
        result.Value.Name.ShouldBe("结构件");
        result.Value.CodeSegment.ShouldBeNull();
        result.Value.EffectiveCodeSegment.ShouldBe("C-1");
    }

    [Fact]
    public void EffectiveCodeSegment_PrefersExplicitSegment()
    {
        var category = MaterialCategory.Create("C-1", "A", null, " JG ", [], _now, _user).Value;

        category.CodeSegment.ShouldBe("JG");
        category.EffectiveCodeSegment.ShouldBe("JG");
    }

    [Theory]
    [InlineData("含 空格")]
    [InlineData("中文")]
    [InlineData("0123456789012345678901234567890")]
    public void Create_InvalidSegment_Fails(string segment)
    {
        var result = MaterialCategory.Create("C-1", "A", null, segment, [], _now, _user);

        result.Error.FieldErrors.ShouldContain(error => error.Field == MaterialCategoryFields.CodeSegment);
    }

    [Fact]
    public void Create_BlankCodeAndName_ReportsBoth()
    {
        var result = MaterialCategory.Create(" ", null, null, null, [], _now, _user);

        result.Error.FieldErrors.Select(error => error.Field).ShouldBe([MaterialCategoryFields.Code, MaterialCategoryFields.Name]);
    }

    [Fact]
    public void Create_TooLongName_Fails() =>
        MaterialCategory.Create("C", new string('名', MaterialCategory.NameMaxLength + 1), null, null, [], _now, _user)
            .Error.FieldErrors.ShouldContain(error => error.Field == MaterialCategoryFields.Name);

    [Fact]
    public void ValidateInput_IgnoresCode()
    {
        MaterialCategory.ValidateInput("名称", null).ShouldBeEmpty();
        MaterialCategory.ValidateInput(" ", "bad seg").Select(error => error.Field).ShouldBe([MaterialCategoryFields.Name, MaterialCategoryFields.CodeSegment]);
    }

    [Fact]
    public void Update_ChangesNameParentAndSegment_KeepsCode()
    {
        var category = MaterialCategory.Create("C-1", "A", null, null, [], _now, _user).Value;
        var parent = Guid.CreateVersion7();

        var result = category.Update("B", parent, "SEG", [], _now.AddHours(1), _user);

        result.IsSuccess.ShouldBeTrue();
        category.Code.ShouldBe("C-1");
        category.Name.ShouldBe("B");
        category.ParentId.ShouldBe(parent);
        category.CodeSegment.ShouldBe("SEG");
        category.UpdatedAt.ShouldBe(_now.AddHours(1));
    }

    [Fact]
    public void Update_Invalid_LeavesUnchanged()
    {
        var category = MaterialCategory.Create("C-1", "A", null, null, [], _now, _user).Value;

        category.Update(" ", null, null, [], _now, _user).IsFailure.ShouldBeTrue();

        category.Name.ShouldBe("A");
    }
}
