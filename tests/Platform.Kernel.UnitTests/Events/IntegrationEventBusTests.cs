using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Kernel.Events;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.UnitTests.Events;

public sealed class IntegrationEventBusTests
{
    [Fact]
    public async Task Publish_HandlerRunsInTenantContextOfPublisher()
    {
        var tenant = Guid.CreateVersion7();
        var user = Guid.CreateVersion7();
        await using var provider = Build();
        var seen = provider.GetRequiredService<Recorder>();

        await using (var scope = provider.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ITenantContextInitializer>().Initialize(tenant, user);
            await scope.ServiceProvider.GetRequiredService<IIntegrationEventPublisher>().PublishAsync(new SampleIntegrationEvent("a"), CancellationToken.None);
        }

        var call = seen.Calls.ShouldHaveSingleItem();
        call.TenantId.ShouldBe(tenant);
        call.UserId.ShouldBe(user);
        call.Name.ShouldBe("a");
    }

    [Fact]
    public async Task Publish_WithoutTenantContext_Throws()
    {
        await using var provider = Build();
        await using var scope = provider.CreateAsyncScope();

        await Should.ThrowAsync<InvalidOperationException>(() =>
            scope.ServiceProvider.GetRequiredService<IIntegrationEventPublisher>().PublishAsync(new SampleIntegrationEvent("a"), CancellationToken.None));
    }

    [Fact]
    public async Task PublishFor_UsesGivenTenant_WithoutRequestContext()
    {
        var tenant = Guid.CreateVersion7();
        await using var provider = Build();
        await using var scope = provider.CreateAsyncScope();

        await scope.ServiceProvider.GetRequiredService<IIntegrationEventPublisher>().PublishForAsync(tenant, null, new SampleIntegrationEvent("job"), CancellationToken.None);

        var call = provider.GetRequiredService<Recorder>().Calls.ShouldHaveSingleItem();
        call.TenantId.ShouldBe(tenant);
        call.UserId.ShouldBeNull();
    }

    [Fact]
    public async Task Publish_ConcurrentTenants_NeverSeeEachOthersContext()
    {
        await using var provider = Build();
        var tenants = Enumerable.Range(0, 20).Select(_ => Guid.CreateVersion7()).ToList();

        await Task.WhenAll(tenants.Select(async tenant =>
        {
            await using var scope = provider.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ITenantContextInitializer>().Initialize(tenant, null);
            await scope.ServiceProvider.GetRequiredService<IIntegrationEventPublisher>().PublishAsync(new SampleIntegrationEvent(tenant.ToString()), CancellationToken.None);
        }));

        var calls = provider.GetRequiredService<Recorder>().Calls;
        calls.Count.ShouldBe(tenants.Count);
        calls.ShouldAllBe(call => call.Name == call.TenantId.ToString());
    }

    [Fact]
    public async Task Publish_EachHandlerGetsItsOwnScope_AndItsOwnCopyOfTheEvent()
    {
        await using var provider = Build(secondHandler: true);

        await using (var scope = provider.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ITenantContextInitializer>().Initialize(Guid.CreateVersion7(), null);
            await scope.ServiceProvider.GetRequiredService<IIntegrationEventPublisher>().PublishAsync(new SampleIntegrationEvent("x"), CancellationToken.None);
        }

        var calls = provider.GetRequiredService<Recorder>().Calls;
        calls.Count.ShouldBe(2);
        calls[0].ScopeMarker.ShouldNotBe(calls[1].ScopeMarker);
        ReferenceEquals(calls[0].Event, calls[1].Event).ShouldBeFalse();
    }

    [Fact]
    public async Task Publish_FailingConsumer_DoesNotStopOthersOrThePublisher()
    {
        await using var provider = Build(failingFirst: true);

        await using var scope = provider.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextInitializer>().Initialize(Guid.CreateVersion7(), null);
        await scope.ServiceProvider.GetRequiredService<IIntegrationEventPublisher>().PublishAsync(new SampleIntegrationEvent("x"), CancellationToken.None);

        provider.GetRequiredService<Recorder>().Calls.ShouldHaveSingleItem();
    }

    [Fact]
    public void Envelope_Headers_CarryTenantAndUser()
    {
        var tenant = Guid.CreateVersion7();
        var user = Guid.CreateVersion7();

        var headers = new IntegrationEventEnvelope(Guid.CreateVersion7(), "T", tenant, user, DateTimeOffset.UnixEpoch, "{}").Headers;

        headers[IntegrationEventEnvelope.TenantHeader].ShouldBe(tenant.ToString());
        headers[IntegrationEventEnvelope.UserHeader].ShouldBe(user.ToString());
        new IntegrationEventEnvelope(Guid.CreateVersion7(), "T", tenant, null, DateTimeOffset.UnixEpoch, "{}").Headers.ShouldNotContainKey(IntegrationEventEnvelope.UserHeader);
    }

    private static ServiceProvider Build(bool secondHandler = false, bool failingFirst = false)
    {
        var services = new ServiceCollection();
        services.AddSingleton(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<Recorder>();
        services.AddIntegrationEvents();
        if (failingFirst)
        {
            services.AddIntegrationEventConsumer<SampleIntegrationEvent, FailingConsumer>();
        }

        services.AddIntegrationEventConsumer<SampleIntegrationEvent, RecordingConsumer>();
        if (secondHandler)
        {
            services.AddIntegrationEventConsumer<SampleIntegrationEvent, SecondRecordingConsumer>();
        }

        return services.BuildServiceProvider();
    }

    public sealed record SampleIntegrationEvent(string Name) : IIntegrationEvent;

    public sealed record Delivery(Guid TenantId, Guid? UserId, string Name, SampleIntegrationEvent Event, Guid ScopeMarker);

    public sealed class Recorder
    {
        private readonly List<Delivery> _calls = [];

        public IReadOnlyList<Delivery> Calls
        {
            get
            {
                lock (_calls)
                {
                    return [.. _calls];
                }
            }
        }

        public void Add(Delivery call)
        {
            lock (_calls)
            {
                _calls.Add(call);
            }
        }
    }

    public class RecordingConsumer(ITenantContext tenant, Recorder recorder) : IIntegrationEventConsumer<SampleIntegrationEvent>
    {
        private readonly Guid _scopeMarker = Guid.CreateVersion7();

        public Task ConsumeAsync(SampleIntegrationEvent integrationEvent, CancellationToken cancellationToken)
        {
            recorder.Add(new Delivery(tenant.TenantId!.Value, tenant.UserId, integrationEvent.Name, integrationEvent, _scopeMarker));
            return Task.CompletedTask;
        }
    }

    public sealed class SecondRecordingConsumer(ITenantContext tenant, Recorder recorder) : RecordingConsumer(tenant, recorder);

    public sealed class FailingConsumer : IIntegrationEventConsumer<SampleIntegrationEvent>
    {
        public Task ConsumeAsync(SampleIntegrationEvent integrationEvent, CancellationToken cancellationToken) => throw new InvalidOperationException("boom");
    }
}
