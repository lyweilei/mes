using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Platform.Kernel.ImportExport.Export;
using Platform.Kernel.Lists;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

namespace Platform.Kernel.ImportExport.UnitTests.Export;

/// <summary>接口约定 <see cref="ImportExportExtensions.MapListExport"/>：文件响应、错误响应、OpenAPI 描述。</summary>
public class ListExportEndpointTests
{
    private const string Route = "/api/basedata/materials/export";

    [Fact]
    public async Task Post_ReturnsXlsxAttachmentWithUtf8FileName()
    {
        await using var app = await StartAsync(TestData.MaterialList);

        using var response = await app.Client.PostAsync(new Uri(Route, UriKind.Relative), Body(TestData.MaterialExportRequest), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe(ListExcelWriter.ContentType);
        var disposition = response.Content.Headers.ContentDisposition.ShouldNotBeNull();
        disposition.DispositionType.ShouldBe("attachment");
        disposition.FileNameStar.ShouldNotBeNull().ShouldStartWith(TestData.MaterialTitle + "_");
        disposition.FileNameStar.ShouldEndWith(".xlsx");

        var content = await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
        TestData.ReadSheet(content).Count.ShouldBe(3);
    }

    [Fact]
    public async Task Post_TooManyRows_IsProblemDetailsWithMax()
    {
        var schema = TestData.MaterialList with { Export = new ExportOptions { Enabled = true, SyncMaxRows = 1 } };
        await using var app = await StartAsync(schema);

        using var response = await app.Client.PostAsync(new Uri(Route, UriKind.Relative), Body(new ExportRequest()), TestContext.Current.CancellationToken);
        var problem = await ReadJsonAsync(response);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        problem.GetProperty("code").GetString().ShouldBe("kernel.export.too_many_rows");
        problem.GetProperty("args").GetProperty("max").GetInt32().ShouldBe(1);
        problem.GetProperty("title").GetString().ShouldBe("导出结果超过 1 行，请缩小筛选范围后再导出");
    }

    [Fact]
    public async Task Post_ExportDisabled_IsForbidden()
    {
        var schema = TestData.MaterialList with { Export = new ExportOptions { Enabled = false, SyncMaxRows = 5000 } };
        await using var app = await StartAsync(schema);

        using var response = await app.Client.PostAsync(new Uri(Route, UriKind.Relative), Body(new ExportRequest()), TestContext.Current.CancellationToken);
        var problem = await ReadJsonAsync(response);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        problem.GetProperty("code").GetString().ShouldBe("perm.function.denied");
    }

    [Fact]
    public async Task Post_InvalidColumns_IsBadRequest()
    {
        await using var app = await StartAsync(TestData.MaterialList);

        using var response = await app.Client.PostAsync(new Uri(Route, UriKind.Relative), Body(new ExportRequest { Columns = ["ext.drawings"] }), TestContext.Current.CancellationToken);
        var problem = await ReadJsonAsync(response);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        problem.GetProperty("code").GetString().ShouldBe("common.request.invalid");
    }

    [Fact]
    public async Task OpenApi_DescribesBinaryXlsxResponse()
    {
        await using var app = await StartAsync(TestData.MaterialList);

        using var response = await app.Client.GetAsync(new Uri("/openapi/v1.json", UriKind.Relative), TestContext.Current.CancellationToken);
        var document = await ReadJsonAsync(response);

        var operation = document.GetProperty("paths").GetProperty(Route).GetProperty("post");
        operation.GetProperty("operationId").GetString().ShouldBe("ExportMaterials");
        operation.GetProperty("requestBody").GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString()
            .ShouldBe("#/components/schemas/ExportRequest");
        var schema = operation.GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty(ListExcelWriter.ContentType).GetProperty("schema");
        schema.GetProperty("type").GetString().ShouldBe("string");
        schema.GetProperty("format").GetString().ShouldBe("binary");
    }

    private static JsonContent Body(ExportRequest request) => JsonContent.Create(request, options: SchemaJson.Options);

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<TestApp> StartAsync(ListSchema schema)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddKernelWeb();
        builder.Services.AddSingleton(TestData.Texts);
        builder.Services.AddKernelListExport(builder.Configuration);
        builder.Services.AddSingleton<IListSchemaProvider>(new FakeSchemaProvider(schema));
        builder.Services.AddSingleton<IListRowSource>(new FakeRowSource(TestData.MaterialRows));

        var app = builder.Build();
        app.UseKernelWeb();
        app.MapListExport(Route, "basedata.material").WithName("ExportMaterials");
        app.MapKernelOpenApi();

        await app.StartAsync(TestContext.Current.CancellationToken);
        return new TestApp(app);
    }

    private sealed class TestApp(WebApplication app) : IAsyncDisposable
    {
        public HttpClient Client { get; } = app.GetTestClient();

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await app.DisposeAsync();
        }
    }
}
