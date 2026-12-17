using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Platform.Kernel.Attachments;

namespace Platform.Kernel.Jobs.UnitTests;

public sealed class JobContextTests
{
    private sealed record Payload(string Name, int Count);

    private static JobContext Create(string payload, IObjectStorage? storage = null, Guid? tenant = null) =>
        new(Guid.CreateVersion7(), tenant ?? Guid.CreateVersion7(), payload, null!, storage ?? Substitute.For<IObjectStorage>(), TimeProvider.System, TimeSpan.Zero);

    [Fact]
    public void GetPayload_DeserializesWebCasedJson()
    {
        var context = Create("""{"name":"物料","count":3}""");

        context.GetPayload<Payload>().ShouldBe(new Payload("物料", 3));
    }

    [Fact]
    public void GetPayload_WithNullPayload_Throws() =>
        Should.Throw<InvalidOperationException>(() => Create("null").GetPayload<Payload>());

    [Fact]
    public void SetResult_RejectsInvalidJson() =>
        Should.Throw<System.Text.Json.JsonException>(() => Create("null").SetResult("{not json"));

    [Fact]
    public void SetResult_KeepsTheSummary()
    {
        var context = Create("null");

        context.SetResult("""{"ok":5,"failed":1}""");

        context.ResultJson.ShouldBe("""{"ok":5,"failed":1}""");
    }

    [Fact]
    public async Task SaveResultFileAsync_PutsTheObjectUnderATenantAndTaskKey()
    {
        var storage = Substitute.For<IObjectStorage>();
        storage.GetSizeAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(42L);
        var tenant = Guid.CreateVersion7();
        var context = Create("null", storage, tenant);
        using var content = new MemoryStream([1, 2, 3]);

        await context.SaveResultFileAsync("导出.xlsx", "application/octet-stream", content, TestContext.Current.CancellationToken);

        var key = JobContext.ResultKey(tenant, context.TaskId);
        key.ShouldStartWith($"jobs/{tenant:N}/");
        await storage.Received(1).PutAsync(key, content, "application/octet-stream", Arg.Any<CancellationToken>());
        context.ResultFile.ShouldBe(new ResultFileInfo(key, "导出.xlsx", "application/octet-stream", 42));
    }

    [Fact]
    public void ResultKey_DiffersAcrossTenantsForTheSameTaskId()
    {
        var task = Guid.CreateVersion7();

        JobContext.ResultKey(Guid.CreateVersion7(), task).ShouldNotBe(JobContext.ResultKey(Guid.CreateVersion7(), task));
    }

    [Fact]
    public async Task ReportProgressAsync_RejectsNegativeValues() =>
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => Create("null").ReportProgressAsync(-1, 0, TestContext.Current.CancellationToken));
}

public sealed class JobStatusesTests
{
    [Theory]
    [InlineData(JobStatuses.Succeeded, true)]
    [InlineData(JobStatuses.Failed, true)]
    [InlineData(JobStatuses.Cancelled, true)]
    [InlineData(JobStatuses.Pending, false)]
    [InlineData(JobStatuses.Running, false)]
    public void IsFinal_OnlyForTerminalStates(string status, bool expected) =>
        JobStatuses.IsFinal(status).ShouldBe(expected);
}

public sealed class JobRegistrationTests
{
    private sealed class FirstHandler : IJobHandler
    {
        public string Type => "test.first";

        public Task ExecuteAsync(IJobContext context, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class SecondHandler : IJobHandler
    {
        public string Type => "test.second";

        public Task ExecuteAsync(IJobContext context, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    [Fact]
    public void AddJobHandler_RegistersEachHandlerOnce()
    {
        var services = new ServiceCollection();
        services.AddJobHandler<FirstHandler>().AddJobHandler<FirstHandler>().AddJobHandler<SecondHandler>();

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetServices<IJobHandler>().Select(handler => handler.Type).ShouldBe(["test.first", "test.second"]);
    }

    [Fact]
    public void JobFailedException_DefaultsToTheUnexpectedMessage() =>
        new JobFailedException().MessageKey.ShouldBe("ui.kernel.job.error.unexpected");

    [Fact]
    public void Retention_IsAtLeastOneDay()
    {
        new JobOptions { RetentionDays = 0 }.Retention.ShouldBe(TimeSpan.FromDays(1));
        new JobOptions().Retention.ShouldBe(TimeSpan.FromDays(7));
    }
}
