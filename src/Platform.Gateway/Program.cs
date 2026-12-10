using Platform.Gateway;
using Platform.Kernel.Web;
using Platform.Observability;

var builder = WebApplication.CreateBuilder(args);

builder.AddPlatformObservability("mes-gateway");
builder.Services.AddHealthChecks();
builder.Services.AddKernelProblemDetails();
builder.Services.AddGatewayAuthentication(builder.Configuration);
builder.Services.AddGatewayRateLimiting(builder.Configuration);
builder.Services
    .AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

var app = builder.Build();

app.UsePlatformRequestLogging();
// 网关自身产生的错误（401、429、宿主不可达 502……）同样返回统一 ProblemDetails；宿主的响应原样透传
app.UseKernelWeb();
// 最先剥离外部带来的身份 / 转发头，之后的任何环节都看不到它们（方案 §3.2）
app.UseMiddleware<UntrustedHeaderStrippingMiddleware>();
// 认证在限流之前：限流按令牌中的租户 / 用户分区；授权在限流之后：无效令牌的请求也按 IP 计数
app.UseAuthentication();
app.UseMiddleware<IssuerUnavailableMiddleware>();
app.UseRateLimiter();
app.UseAuthorization();
app.MapHealthChecks("/health").AllowAnonymous().DisableRateLimiting();
app.MapReverseProxy();

await app.RunAsync();

public partial class Program;
