using Platform.Identity;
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
builder.Services.AddPlatformIdentity(builder.Configuration, builder.Environment);
builder.Services.AddAppModules(builder.Configuration, modules);
builder.Services.AddKernelMetadata();

var app = builder.Build();

app.UsePlatformRequestLogging();
app.UseKernelWeb();
// 认证在租户上下文之前：租户只来自应用层校验过的令牌（方案 §3.2）
app.UseAuthentication();
app.UseTenantContext();
app.UseAuthorization();
app.MapHealthChecks("/health").ExemptFromTenantIsolation("健康检查不访问租户数据");
app.MapKernelOpenApi();
app.MapPlatformIdentity();
app.MapKernelMetadata();
app.MapAppModules();

await app.RunAsync();

public partial class Program;
