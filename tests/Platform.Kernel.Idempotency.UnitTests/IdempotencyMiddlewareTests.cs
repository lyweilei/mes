using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Web;

namespace Platform.Kernel.Idempotency.UnitTests;

/// <summary>中间件的各分支；存储以替身代替（PostgreSQL 实现见集成测试）。</summary>
public class IdempotencyMiddlewareTests
{
    private const string RequestId = "0193b7c4-5a6e-7c3d-9f00-1a2b3c4d5e6f";

    private static readonly Guid _tenantId = Guid.CreateVersion7();
    private static readonly Guid _userId = Guid.CreateVersion7();

    private readonly IIdempotencyStore _store = Substitute.For<IIdempotencyStore>();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WithoutHeader_PassesThroughWithoutStore()
    {
        var context = CreateContext();
        context.Request.Headers.Remove(RequestIdempotency.HeaderName);
        var calls = 0;

        await InvokeAsync(context, _ => { calls++; return Task.CompletedTask; });

        calls.ShouldBe(1);
        _store.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task WithoutUser_PassesThroughWithoutStore()
    {
        var context = CreateContext(withUser: false);
        var calls = 0;

        await InvokeAsync(context, _ => { calls++; return Task.CompletedTask; });

        calls.ShouldBe(1);
        _store.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task InvalidRequestId_Returns400WithoutExecuting()
    {
        var context = CreateContext();
        context.Request.Headers[RequestIdempotency.HeaderName] = "not valid";
        var calls = 0;

        await InvokeAsync(context, _ => { calls++; return Task.CompletedTask; });

        calls.ShouldBe(0);
        context.Response.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        (await ReadCodeAsync(context)).ShouldBe("common.request.invalid");
    }

    [Fact]
    public async Task Acquired_ExecutesAndCompletesWithCapturedResponse()
    {
        var context = CreateContext();
        Claim(IdempotencyClaim.Acquired);
        IdempotentResponse? saved = null;
        await _store.CompleteAsync(Arg.Any<IdempotencyKey>(), Arg.Any<string>(), Arg.Do<IdempotentResponse>(response => saved = response), Arg.Any<CancellationToken>());

        await InvokeAsync(context, async http =>
        {
            http.Response.StatusCode = StatusCodes.Status201Created;
            http.Response.ContentType = "application/json";
            http.Response.Headers.Location = "/api/x/1";
            await http.Response.WriteAsync("""{"id":1}""", Token);
        });

        await _store.Received(1).CompleteAsync(new IdempotencyKey(_userId, RequestId), Arg.Any<string>(), Arg.Any<IdempotentResponse>(), Arg.Any<CancellationToken>());
        saved.ShouldNotBeNull();
        saved.StatusCode.ShouldBe(StatusCodes.Status201Created);
        saved.ContentType.ShouldBe("application/json");
        saved.Location.ShouldBe("/api/x/1");
        Encoding.UTF8.GetString(saved.Body.Span).ShouldBe("""{"id":1}""");
        (await ReadBodyAsync(context)).ShouldBe("""{"id":1}""");
    }

    [Fact]
    public async Task Replay_WritesStoredResponseWithoutExecuting()
    {
        var context = CreateContext();
        Claim(IdempotencyClaim.Replay(new IdempotentResponse(StatusCodes.Status201Created, "application/json", "/api/x/1", Encoding.UTF8.GetBytes("""{"id":1}"""))));
        var calls = 0;

        await InvokeAsync(context, _ => { calls++; return Task.CompletedTask; });

        calls.ShouldBe(0);
        context.Response.StatusCode.ShouldBe(StatusCodes.Status201Created);
        context.Response.ContentType.ShouldBe("application/json");
        context.Response.Headers.Location.ToString().ShouldBe("/api/x/1");
        context.Response.Headers[RequestIdempotency.ReplayedHeaderName].ToString().ShouldBe("true");
        (await ReadBodyAsync(context)).ShouldBe("""{"id":1}""");
    }

    [Fact]
    public async Task InProgress_Returns409RequestDuplicated()
    {
        var context = CreateContext();
        Claim(IdempotencyClaim.InProgress);

        await InvokeAsync(context, _ => throw new InvalidOperationException("不应执行"));

        context.Response.StatusCode.ShouldBe(StatusCodes.Status409Conflict);
        (await ReadCodeAsync(context)).ShouldBe("common.request.duplicated");
    }

    [Fact]
    public async Task Mismatch_Returns422RequestIdReused()
    {
        var context = CreateContext();
        Claim(IdempotencyClaim.Mismatch);

        await InvokeAsync(context, _ => throw new InvalidOperationException("不应执行"));

        context.Response.StatusCode.ShouldBe(StatusCodes.Status422UnprocessableEntity);
        (await ReadCodeAsync(context)).ShouldBe("common.request.id_reused");
    }

    [Fact]
    public async Task ServerError_ReleasesClaim()
    {
        var context = CreateContext();
        Claim(IdempotencyClaim.Acquired);

        await InvokeAsync(context, http =>
        {
            http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return Task.CompletedTask;
        });

        await _store.Received(1).ReleaseAsync(Arg.Any<IdempotencyKey>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _store.DidNotReceive().CompleteAsync(Arg.Any<IdempotencyKey>(), Arg.Any<string>(), Arg.Any<IdempotentResponse>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Exception_ReleasesClaimAndRethrows()
    {
        var context = CreateContext();
        Claim(IdempotencyClaim.Acquired);

        await Should.ThrowAsync<InvalidOperationException>(() => InvokeAsync(context, _ => throw new InvalidOperationException("boom")));

        await _store.Received(1).ReleaseAsync(Arg.Any<IdempotencyKey>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResponseTooLarge_ReleasesClaim()
    {
        var context = CreateContext();
        Claim(IdempotencyClaim.Acquired);

        await InvokeAsync(context, http => http.Response.WriteAsync(new string('x', 32), Token), maxResponseBytes: 16);

        await _store.Received(1).ReleaseAsync(Arg.Any<IdempotencyKey>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        (await ReadBodyAsync(context)).Length.ShouldBe(32);
    }

    private static DefaultHttpContext CreateContext(bool withUser = true)
    {
        var tenant = new TenantContext();
        tenant.Initialize(_tenantId, withUser ? _userId : null);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new TestEnvironment());
        services.AddKernelProblemDetails();
        services.AddSingleton<ITenantContext>(tenant);

        var context = Contexts.Create("POST", body: """{"values":{}}""");
        context.RequestServices = services.BuildServiceProvider();
        context.Request.Headers[RequestIdempotency.HeaderName] = RequestId;
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static async Task<string> ReadBodyAsync(HttpContext context)
    {
        context.Response.Body.Position = 0;
        return await new StreamReader(context.Response.Body).ReadToEndAsync(Token);
    }

    private static async Task<string?> ReadCodeAsync(HttpContext context) =>
        JsonDocument.Parse(await ReadBodyAsync(context)).RootElement.GetProperty("code").GetString();

    private void Claim(IdempotencyClaim claim) =>
        _store.TryClaimAsync(Arg.Any<IdempotencyKey>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(claim);

    private Task InvokeAsync(HttpContext context, RequestDelegate next, int maxResponseBytes = 1024)
    {
        var middleware = new IdempotencyMiddleware(
            next,
            Options.Create(new IdempotencyOptions { MaxResponseBytes = maxResponseBytes }),
            NullLogger<IdempotencyMiddleware>.Instance);
        return middleware.InvokeAsync(context, context.RequestServices.GetRequiredService<ITenantContext>(), _store);
    }

    private sealed class TestEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;

        public string ApplicationName { get; set; } = "test";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
