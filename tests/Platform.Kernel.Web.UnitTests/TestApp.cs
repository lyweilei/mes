using System.Text.Json;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Platform.Kernel.Web.UnitTests;

/// <summary>只装配内核 Web 约定的最小应用，端点覆盖各类错误来源。</summary>
internal sealed class TestApp : IAsyncDisposable
{
    private readonly WebApplication _app;

    private TestApp(WebApplication app)
    {
        _app = app;
        Client = app.GetTestClient();
    }

    public HttpClient Client { get; }

    public static async Task<TestApp> StartAsync(string environment = "Production")
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddKernelWeb();

        var app = builder.Build();
        app.UseKernelWeb();

        app.MapGet("/not-found", () => AppError.NotFound("物料 0193 不存在").ToHttpResult());
        app.MapGet("/duplicated", () => Result.Fail<string>(new AppError(
            CommonErrors.CodeDuplicated,
            new Dictionary<string, object?> { ["code"] = "M001" })).ToHttpResult());
        app.MapGet("/validation", () => AppError.Validation(
            FieldError.Validation("name", "validation.max_length", new Dictionary<string, object?> { ["max"] = 50 }),
            FieldError.Validation("code", "validation.required")).ToHttpResult());
        app.MapGet("/ok", () => Result.Ok(new Sample("A", SampleKind.SemiFinished)).ToHttpResult());
        app.MapDelete("/ok", () => Result.Ok().ToHttpResult());
        app.MapGet("/throw", IResult () => throw new InvalidOperationException("内部细节 13812345678"));
        app.MapPut("/conflict", IResult () => throw new ConcurrencyConflictException("Material 已被他人修改或删除。"));
        app.MapPost("/echo", (Sample sample) => Results.Ok(sample));
        app.MapPost("/count", (Counter counter) => Results.Ok(counter));
        app.MapKernelOpenApi();

        await app.StartAsync().ConfigureAwait(false);
        return new TestApp(app);
    }

    public static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.DisposeAsync().ConfigureAwait(false);
    }
}

internal enum SampleKind
{
    Purchased,
    SemiFinished,
}

internal sealed record Sample(string Name, SampleKind Kind);

internal sealed record Counter(int Value);
