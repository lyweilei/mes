using Platform.Kernel.Data;
using Platform.Kernel.Modularity;
using Platform.Kernel.MultiTenancy;

var builder = WebApplication.CreateBuilder(args);

var modules = AppModuleCatalog.FromDependencyContext();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHealthChecks();
builder.Services.AddKernelData(builder.Configuration);
builder.Services.AddAppModules(builder.Configuration, modules);

var app = builder.Build();

// 认证（BE-006）接入后，UseAuthentication() 放在 UseTenantContext() 之前：租户只来自校验过的令牌
app.UseTenantContext();

app.MapHealthChecks("/health").ExemptFromTenantIsolation("健康检查不访问租户数据");
app.MapAppModules();

await app.RunAsync();

/// <summary>供集成测试的 <c>WebApplicationFactory</c> 引用。</summary>
public partial class Program;
