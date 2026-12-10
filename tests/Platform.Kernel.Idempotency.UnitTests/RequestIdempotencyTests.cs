using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Idempotency.UnitTests;

public class RequestIdempotencyTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("0193b7c4-5a6e-7c3d-9f00-1a2b3c4d5e6f")]
    [InlineData("a")]
    [InlineData("retry_ABC-123")]
    public void TryParseRequestId_AcceptsSingleTokenValue(string value)
    {
        RequestIdempotency.TryParseRequestId(new StringValues(value), out var requestId).ShouldBeTrue();
        requestId.ShouldBe(value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("中文")]
    [InlineData("a/b")]
    public void TryParseRequestId_RejectsInvalidCharactersOrEmpty(string value)
    {
        RequestIdempotency.TryParseRequestId(new StringValues(value), out _).ShouldBeFalse();
    }

    [Fact]
    public void TryParseRequestId_RejectsTooLongOrMultipleValues()
    {
        RequestIdempotency.TryParseRequestId(new StringValues(new string('a', 64)), out _).ShouldBeTrue();
        RequestIdempotency.TryParseRequestId(new StringValues(new string('a', 65)), out _).ShouldBeFalse();
        RequestIdempotency.TryParseRequestId(new StringValues(["a", "b"]), out _).ShouldBeFalse();
        RequestIdempotency.TryParseRequestId(StringValues.Empty, out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("POST", true)]
    [InlineData("PUT", true)]
    [InlineData("PATCH", true)]
    [InlineData("DELETE", true)]
    [InlineData("GET", false)]
    [InlineData("HEAD", false)]
    [InlineData("OPTIONS", false)]
    public void AppliesTo_OnlyWriteMethods(string method, bool expected)
    {
        var context = Contexts.Create(method);

        RequestIdempotency.AppliesTo(context).ShouldBe(expected);
    }

    [Fact]
    public void AppliesTo_SkipsExemptEndpointsAndUnmatchedRoutes()
    {
        RequestIdempotency.AppliesTo(Contexts.Create("POST", new IdempotencyExemptAttribute("只读查询"))).ShouldBeFalse();
        RequestIdempotency.AppliesTo(Contexts.Create("POST", new TenantIsolationExemptAttribute("登录链路"))).ShouldBeFalse();

        var unmatched = Contexts.Create("POST");
        unmatched.SetEndpoint(null);
        RequestIdempotency.AppliesTo(unmatched).ShouldBeFalse();
    }

    [Fact]
    public async Task ComputeFingerprint_IsStableAndRewindsBody()
    {
        var first = Contexts.Create("POST", body: """{"a":1}""");
        var second = Contexts.Create("POST", body: """{"a":1}""");

        var fingerprint = await RequestIdempotency.ComputeFingerprintAsync(first.Request, Token);

        fingerprint.ShouldBe(await RequestIdempotency.ComputeFingerprintAsync(second.Request, Token));
        fingerprint.Length.ShouldBe(64);
        first.Request.Body.Position.ShouldBe(0);
        (await new StreamReader(first.Request.Body).ReadToEndAsync(Token)).ShouldBe("""{"a":1}""");
    }

    [Fact]
    public async Task ComputeFingerprint_DiffersByMethodPathQueryAndBody()
    {
        var baseline = await FingerprintAsync("POST", "/api/x", "", """{"a":1}""");

        (await FingerprintAsync("PUT", "/api/x", "", """{"a":1}""")).ShouldNotBe(baseline);
        (await FingerprintAsync("POST", "/api/y", "", """{"a":1}""")).ShouldNotBe(baseline);
        (await FingerprintAsync("POST", "/api/x", "?v=1", """{"a":1}""")).ShouldNotBe(baseline);
        (await FingerprintAsync("POST", "/api/x", "", """{"a":2}""")).ShouldNotBe(baseline);
    }

    private static Task<string> FingerprintAsync(string method, string path, string query, string body)
    {
        var context = Contexts.Create(method, body: body);
        context.Request.Path = path;
        context.Request.QueryString = new QueryString(query.Length == 0 ? null : query);
        return RequestIdempotency.ComputeFingerprintAsync(context.Request, Token);
    }
}

internal static class Contexts
{
    public static DefaultHttpContext Create(string method, object? metadata = null, string? body = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = "/api/basedata/materials";
        if (body is not null)
        {
            context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
            context.Request.ContentType = "application/json";
        }

        var endpointMetadata = metadata is null ? new EndpointMetadataCollection() : new EndpointMetadataCollection(metadata);
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, endpointMetadata, "test"));
        return context;
    }
}
