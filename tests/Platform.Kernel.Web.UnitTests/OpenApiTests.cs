using System.Net;

namespace Platform.Kernel.Web.UnitTests;

public class OpenApiTests
{
    [Fact]
    public async Task Document_DescribesProblemDetailsAndCommonErrorResponses()
    {
        await using var app = await TestApp.StartAsync();

        using var response = await app.Client.GetAsync(new Uri("/openapi/v1.json", UriKind.Relative), TestContext.Current.CancellationToken);
        var document = await TestApp.ReadJsonAsync(response);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        document.GetProperty("info").GetProperty("title").GetString().ShouldBe("MES API");
        var problem = document.GetProperty("components").GetProperty("schemas").GetProperty("ProblemDetails");
        problem.GetProperty("required").EnumerateArray().Select(item => item.GetString()).ShouldBe(["status", "code", "messageKey", "traceId"], ignoreOrder: true);

        var notFound = document.GetProperty("paths").GetProperty("/ok").GetProperty("get").GetProperty("responses").GetProperty("404");
        notFound.GetProperty("content").GetProperty("application/problem+json").GetProperty("schema").GetProperty("$ref").GetString()
            .ShouldBe("#/components/schemas/ProblemDetails");
    }
}
