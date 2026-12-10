using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Modularity;

namespace Platform.Host.IntegrationTests;

public class HostStartupTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Health_WhenHostStarts_ReturnsOk()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/health", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public void Startup_DiscoversBusinessModulesFromProjectReferences()
    {
        var catalog = factory.Services.GetRequiredService<AppModuleCatalog>();

        catalog.Modules.Select(module => module.Code).ShouldContain("basedata");
    }
}
