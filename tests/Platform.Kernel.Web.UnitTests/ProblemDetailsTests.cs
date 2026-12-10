using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Platform.Kernel.Web.UnitTests;

public class ProblemDetailsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task BusinessFailure_ReturnsProblemWithCodeMessageKeyAndRenderedTitle()
    {
        await using var app = await TestApp.StartAsync();

        using var response = await app.Client.GetAsync(new Uri("/duplicated", UriKind.Relative), Token);
        var body = await TestApp.ReadJsonAsync(response);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        body.GetProperty("type").GetString().ShouldBe("about:blank");
        body.GetProperty("status").GetInt32().ShouldBe(422);
        body.GetProperty("code").GetString().ShouldBe("common.code.duplicated");
        body.GetProperty("messageKey").GetString().ShouldBe("error.common.code.duplicated");
        body.GetProperty("args").GetProperty("code").GetString().ShouldBe("M001");
        body.GetProperty("title").GetString().ShouldBe("编码「M001」已存在");
        body.TryGetProperty("requestId", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task NotFound_KeepsDeveloperDetailAndOmitsEmptyArgs()
    {
        await using var app = await TestApp.StartAsync();

        using var response = await app.Client.GetAsync(new Uri("/not-found", UriKind.Relative), Token);
        var body = await TestApp.ReadJsonAsync(response);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        body.GetProperty("code").GetString().ShouldBe("common.resource.not_found");
        body.GetProperty("detail").GetString().ShouldBe("物料 0193 不存在");
        body.TryGetProperty("args", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task ValidationFailure_ListsFieldErrors()
    {
        await using var app = await TestApp.StartAsync();

        using var response = await app.Client.GetAsync(new Uri("/validation", UriKind.Relative), Token);
        var body = await TestApp.ReadJsonAsync(response);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        body.GetProperty("code").GetString().ShouldBe("common.validation.failed");
        var errors = body.GetProperty("errors").EnumerateArray().ToList();
        errors.Count.ShouldBe(2);
        errors[0].GetProperty("field").GetString().ShouldBe("name");
        errors[0].GetProperty("code").GetString().ShouldBe("validation.max_length");
        errors[0].GetProperty("messageKey").GetString().ShouldBe("validation.max_length");
        errors[0].GetProperty("args").GetProperty("max").GetInt32().ShouldBe(50);
    }

    [Fact]
    public async Task UnhandledException_InProduction_Returns500WithoutDetails()
    {
        await using var app = await TestApp.StartAsync();

        using var response = await app.Client.GetAsync(new Uri("/throw", UriKind.Relative), Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        var body = JsonDocument.Parse(text).RootElement;

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        body.GetProperty("code").GetString().ShouldBe("common.server.error");
        var traceId = body.GetProperty("traceId").GetString();
        body.GetProperty("args").GetProperty("traceId").GetString().ShouldBe(traceId);
        body.GetProperty("title").GetString().ShouldBe($"系统繁忙，请稍后再试（追踪号：{traceId}）");
        text.ShouldNotContain("内部细节");
        text.ShouldNotContain("InvalidOperationException");
    }

    [Fact]
    public async Task UnhandledConcurrencyConflict_Returns409ConcurrencyConflict()
    {
        await using var app = await TestApp.StartAsync();

        using var response = await app.Client.PutAsync(new Uri("/conflict", UriKind.Relative), null, Token);
        var body = await TestApp.ReadJsonAsync(response);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        body.GetProperty("code").GetString().ShouldBe("common.concurrency.conflict");
        body.GetProperty("messageKey").GetString().ShouldBe("error.common.concurrency.conflict");
        body.GetProperty("title").GetString().ShouldBe("数据已被他人修改，请刷新后重试");
    }

    [Fact]
    public async Task UnhandledException_InDevelopment_IncludesExceptionInDetail()
    {
        await using var app = await TestApp.StartAsync("Development");

        using var response = await app.Client.GetAsync(new Uri("/throw", UriKind.Relative), Token);
        var body = await TestApp.ReadJsonAsync(response);

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        body.GetProperty("detail").GetString().ShouldNotBeNull().ShouldContain("InvalidOperationException");
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public async Task MalformedJsonBody_Returns400RequestInvalid(string environment)
    {
        await using var app = await TestApp.StartAsync(environment);
        using var content = new StringContent("{\"name\":", Encoding.UTF8, "application/json");

        using var response = await app.Client.PostAsync(new Uri("/echo", UriKind.Relative), content, Token);
        var body = await TestApp.ReadJsonAsync(response);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        body.GetProperty("code").GetString().ShouldBe("common.request.invalid");
    }

    [Fact]
    public async Task UnknownRoute_Returns404Problem()
    {
        await using var app = await TestApp.StartAsync();

        using var response = await app.Client.GetAsync(new Uri("/no-such-route", UriKind.Relative), Token);
        var body = await TestApp.ReadJsonAsync(response);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        body.GetProperty("code").GetString().ShouldBe("common.resource.not_found");
        body.GetProperty("title").GetString().ShouldBe("数据不存在或已被删除");
    }

    [Fact]
    public async Task MethodNotAllowed_Returns405RequestInvalid()
    {
        await using var app = await TestApp.StartAsync();

        using var response = await app.Client.PutAsync(new Uri("/echo", UriKind.Relative), null, Token);
        var body = await TestApp.ReadJsonAsync(response);

        response.StatusCode.ShouldBe(HttpStatusCode.MethodNotAllowed);
        body.GetProperty("code").GetString().ShouldBe("common.request.invalid");
    }

    [Fact]
    public async Task EveryResponse_CarriesTraceIdHeaderMatchingBody()
    {
        await using var app = await TestApp.StartAsync();

        using var success = await app.Client.GetAsync(new Uri("/ok", UriKind.Relative), Token);
        using var failure = await app.Client.GetAsync(new Uri("/not-found", UriKind.Relative), Token);
        var body = await TestApp.ReadJsonAsync(failure);

        success.Headers.GetValues(TraceIds.HeaderName).ShouldHaveSingleItem().ShouldNotBeNullOrWhiteSpace();
        failure.Headers.GetValues(TraceIds.HeaderName).ShouldHaveSingleItem().ShouldBe(body.GetProperty("traceId").GetString());
    }

    [Fact]
    public async Task Success_ReturnsValueWithEnumsAsSnakeCaseStrings()
    {
        await using var app = await TestApp.StartAsync();

        using var response = await app.Client.GetAsync(new Uri("/ok", UriKind.Relative), Token);
        var body = await TestApp.ReadJsonAsync(response);
        using var deleted = await app.Client.DeleteAsync(new Uri("/ok", UriKind.Relative), Token);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        body.GetProperty("kind").GetString().ShouldBe("semi_finished");
        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task EnumAsInteger_IsRejected()
    {
        await using var app = await TestApp.StartAsync();

        using var accepted = await app.Client.PostAsJsonAsync(new Uri("/echo", UriKind.Relative), new { name = "A", kind = "purchased" }, Token);
        using var rejected = await app.Client.PostAsJsonAsync(new Uri("/echo", UriKind.Relative), new { name = "A", kind = 1 }, Token);

        accepted.StatusCode.ShouldBe(HttpStatusCode.OK);
        rejected.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Numbers_AreAcceptedOnlyAsJsonNumbers()
    {
        await using var app = await TestApp.StartAsync();

        using var accepted = await app.Client.PostAsJsonAsync(new Uri("/count", UriKind.Relative), new { value = 5 }, Token);
        using var rejected = await app.Client.PostAsJsonAsync(new Uri("/count", UriKind.Relative), new { value = "5" }, Token);

        accepted.StatusCode.ShouldBe(HttpStatusCode.OK);
        rejected.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}
