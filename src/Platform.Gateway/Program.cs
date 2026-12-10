using Platform.Kernel.Web;
using Platform.Observability;

var builder = WebApplication.CreateBuilder(args);

builder.AddPlatformObservability("mes-gateway");
builder.Services.AddHealthChecks();
builder.Services.AddKernelProblemDetails();
builder.Services
    .AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

var app = builder.Build();

app.UsePlatformRequestLogging();
// 网关自身产生的错误（如宿主不可达 502）同样返回统一 ProblemDetails；宿主的响应原样透传
app.UseKernelWeb();
app.MapHealthChecks("/health");
app.MapReverseProxy();

await app.RunAsync();
