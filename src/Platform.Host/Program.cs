using Platform.Kernel.Data;
using Platform.Kernel.Metadata;
using Platform.Kernel.Modularity;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Web;
using Platform.Observability;

var builder = WebApplication.CreateBuilder(args);
var modules = AppModuleCatalog.FromDependencyContext();

builder.AddPlatformObservability("mes-host");
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHealthChecks();
builder.Services.AddKernelWeb();
builder.Services.AddKernelData(builder.Configuration);
builder.Services.AddAppModules(builder.Configuration, modules);
builder.Services.AddKernelMetadata();

var app = builder.Build();

app.UsePlatformRequestLogging();
app.UseKernelWeb();
// 认证（BE-006）接入后，UseAuthentication() 放在 UseTenantContext() 之前：租户只来自校验过的令牌
app.UseTenantContext();
app.MapHealthChecks("/health").ExemptFromTenantIsolation("健康检查不访问租户数据");
app.MapKernelOpenApi();
app.MapKernelMetadata();
app.MapAppModules();

await app.RunAsync();

public partial class Program;
