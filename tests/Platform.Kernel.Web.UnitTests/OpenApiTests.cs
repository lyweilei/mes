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

    [Fact]
    public async Task Document_IsShapedForClientGeneration()
    {
        await using var app = await TestApp.StartAsync();

        using var response = await app.Client.GetAsync(new Uri("/openapi/v1.json", UriKind.Relative), TestContext.Current.CancellationToken);
        var document = await TestApp.ReadJsonAsync(response);
        var schemas = document.GetProperty("components").GetProperty("schemas");

        // NSwag 按 OpenAPI 3.0 的 nullable 写法生成可空类型
        document.GetProperty("openapi").GetString().ShouldStartWith("3.0");

        // 对象只含声明的属性：生成的 TS 类型不带 [key: string]: any 索引签名
        schemas.GetProperty("Sample").GetProperty("additionalProperties").GetBoolean().ShouldBeFalse();
        schemas.GetProperty("ProblemDetails").GetProperty("additionalProperties").GetBoolean().ShouldBeFalse();
        schemas.GetProperty("ProblemFieldError").GetProperty("additionalProperties").GetBoolean().ShouldBeFalse();
        schemas.GetProperty("ProblemDetails").GetProperty("properties").GetProperty("errors").GetProperty("items").GetProperty("$ref").GetString()
            .ShouldBe("#/components/schemas/ProblemFieldError");

        // 数字严格为 JSON 数字：整数不再描述为 integer | string
        schemas.GetProperty("Counter").GetProperty("properties").GetProperty("value").GetProperty("type").GetString().ShouldBe("integer");
    }
}
