using Platform.Kernel.Modularity;

var builder = WebApplication.CreateBuilder(args);

var modules = AppModuleCatalog.FromDependencyContext();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHealthChecks();
builder.Services.AddAppModules(builder.Configuration, modules);

var app = builder.Build();

app.MapHealthChecks("/health");
app.MapAppModules();

await app.RunAsync();

/// <summary>供集成测试的 <c>WebApplicationFactory</c> 引用。</summary>
public partial class Program;
