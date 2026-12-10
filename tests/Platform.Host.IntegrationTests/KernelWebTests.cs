using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Platform.Kernel.Web;

namespace Platform.Host.IntegrationTests;

/// <summary>宿主装配了内核 Web 约定（BE-013）：统一错误响应、追踪号响应头、OpenAPI 文档。</summary>
public class KernelWebTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UnknownRoute_ReturnsProblemDetailsWithTraceId()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/api/no-such-endpoint", UriKind.Relative), Token);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        body.RootElement.GetProperty("code").GetString().ShouldBe("common.resource.not_found");
        body.RootElement.GetProperty("traceId").GetString()
            .ShouldBe(response.Headers.GetValues(TraceIds.HeaderName).ShouldHaveSingleItem());
    }

    [Fact]
    public async Task Health_CarriesTraceIdHeader()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/health", UriKind.Relative), Token);

        response.Headers.Contains(TraceIds.HeaderName).ShouldBeTrue();
    }

    [Fact]
    public async Task OpenApiDocument_IsServed()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/openapi/v1.json", UriKind.Relative), Token);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        document.RootElement.GetProperty("components").GetProperty("schemas").TryGetProperty("ProblemDetails", out _).ShouldBeTrue();
    }
}
