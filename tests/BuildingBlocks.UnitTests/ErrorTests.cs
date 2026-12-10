using BuildingBlocks.Errors;

namespace BuildingBlocks.UnitTests;

public class ErrorCodeTests
{
    [Theory]
    [InlineData("common.request.invalid")]
    [InlineData("basedata.bom.circular_reference")]
    [InlineData("tenant.user_limit.reached")]
    public void Constructor_WithValidCode_SetsMessageKey(string code)
    {
        var errorCode = new ErrorCode(code, ErrorKind.BusinessRule);

        errorCode.Code.ShouldBe(code);
        errorCode.MessageKey.ShouldBe("error." + code);
    }

    [Theory]
    [InlineData("")]
    [InlineData("common.invalid")]
    [InlineData("Common.request.invalid")]
    [InlineData("common.request.invalid.extra")]
    [InlineData("common.request-x.invalid")]
    [InlineData("1common.request.invalid")]
    public void Constructor_WithMalformedCode_Throws(string code) =>
        Should.Throw<ArgumentException>(() => new ErrorCode(code, ErrorKind.Invalid));

    [Fact]
    public void Constructor_WithUndefinedKind_Throws() =>
        Should.Throw<ArgumentOutOfRangeException>(() => new ErrorCode("common.request.invalid", (ErrorKind)999));

    [Fact]
    public void Equality_IsByCodeAndKind() =>
        new ErrorCode("common.request.invalid", ErrorKind.Invalid).ShouldBe(CommonErrors.RequestInvalid);
}

public class AppErrorTests
{
    [Fact]
    public void Validation_UsesValidationFailedCodeAndKeepsFieldErrors()
    {
        var error = AppError.Validation(FieldError.Validation("name", "validation.required"));

        error.Code.ShouldBe(CommonErrors.ValidationFailed);
        error.FieldErrors.ShouldHaveSingleItem().ShouldBe(new FieldError("name", "validation.required", "validation.required"));
    }

    [Fact]
    public void Validation_WithoutFieldErrors_Throws() =>
        Should.Throw<ArgumentException>(() => AppError.Validation());

    [Fact]
    public void FieldErrorValidation_WithNonValidationKey_Throws() =>
        Should.Throw<ArgumentException>(() => FieldError.Validation("name", "common.request.invalid"));

    [Fact]
    public void FieldErrorFromCode_UsesErrorMessageKey()
    {
        var code = new ErrorCode("basedata.bom.circular_reference", ErrorKind.BusinessRule);

        var fieldError = FieldError.FromCode("lines[0].childMaterialId", code);

        fieldError.Code.ShouldBe("basedata.bom.circular_reference");
        fieldError.MessageKey.ShouldBe("error.basedata.bom.circular_reference");
    }

    [Fact]
    public void ImplicitConversionFromCode_HasNoArgsOrFieldErrors()
    {
        AppError error = CommonErrors.NotFound;

        error.Args.ShouldBeEmpty();
        error.FieldErrors.ShouldBeEmpty();
        error.Detail.ShouldBeNull();
    }
}

public class ResultTests
{
    [Fact]
    public void Ok_IsSuccessAndHasNoError()
    {
        var result = Result.Ok();

        result.IsSuccess.ShouldBeTrue();
        Should.Throw<InvalidOperationException>(() => result.Error);
    }

    [Fact]
    public void Fail_CarriesError()
    {
        Result result = CommonErrors.ConcurrencyConflict;

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(CommonErrors.ConcurrencyConflict);
    }

    [Fact]
    public void GenericOk_CarriesValue()
    {
        Result<int> result = 42;

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBe(42);
    }

    [Fact]
    public void GenericFail_ValueThrows()
    {
        var result = Result.Fail<string>(AppError.NotFound());

        result.IsFailure.ShouldBeTrue();
        Should.Throw<InvalidOperationException>(() => result.Value);
    }

    [Fact]
    public void GenericOk_WithNullValue_Throws() =>
        Should.Throw<ArgumentNullException>(() => Result.Ok<string>(null!)); // 故意传 null 验证防御
}
