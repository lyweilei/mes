using System.Reflection;
using Platform.Identity;
using Platform.Identity.Operators;
using Platform.Kernel.Approval;
using Platform.Kernel.Attachments;
using Platform.Kernel.AuditLog;
using Platform.Kernel.Data;
using Platform.Kernel.Events;
using Platform.Kernel.Formula;
using Platform.Kernel.Idempotency;
using Platform.Kernel.ImportExport;
using Platform.Kernel.ImportExport.Import;
using Platform.Kernel.Jobs;
using Platform.Kernel.Metadata;
using Platform.Kernel.Modularity;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Notifications;
using Platform.Kernel.Numbering;
using Platform.Kernel.Permissions;
using Platform.Kernel.Printing;
using Platform.Kernel.TenantExport;
using Platform.Kernel.Web;
using Platform.Kernel.Workflow;
using Platform.Observability;
using Platform.TenantManagement;

// 构建时生成 OpenAPI 文档（FE-003）：dotnet-getdocument 只构建主机、不启动、不处理请求。
// 它默认按生产环境构建，会触发生产环境的启动检查（如短信发送器），因此改用专门的环境名
var isGeneratingOpenApi = string.Equals(Assembly.GetEntryAssembly()?.GetName().Name, "GetDocument.Insider", StringComparison.Ordinal);
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    EnvironmentName = isGeneratingOpenApi ? "OpenApiGeneration" : null,
});
var modules = AppModuleCatalog.FromDependencyContext();

builder.AddPlatformObservability("mes-host");
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHealthChecks();
builder.Services.AddKernelWeb();
builder.Services.AddIntegrationEvents();
builder.Services.AddGatewayForwardedHeaders(builder.Configuration);
builder.Services.AddKernelData(builder.Configuration);
builder.Services.AddPlatformIdentity(builder.Configuration, builder.Environment);
builder.Services.AddTenantManagement(builder.Configuration);
builder.Services.AddAppModules(builder.Configuration, modules);
builder.Services.AddKernelMetadata();
builder.Services.AddKernelPermissions();
builder.Services.AddKernelNumbering();
builder.Services.AddKernelFormula();
builder.Services.AddKernelWorkflow();
builder.Services.AddKernelNotifications();
builder.Services.AddKernelApproval();
builder.Services.AddKernelAttachments(builder.Configuration);
builder.Services.AddKernelAuditLog();
builder.Services.AddKernelIdempotency();
builder.Services.AddKernelListExport(builder.Configuration);
builder.Services.AddKernelJobs(builder.Configuration, builder.Environment);
builder.Services.AddKernelPrinting(builder.Configuration);
builder.Services.AddKernelImport(builder.Configuration);
builder.Services.AddKernelTenantExport();
// 记录服务的内核依赖横跨编号、字段权限、附件、动态列表等多个内核能力，只在全部装配完的宿主里注册（元数据内核单独装配时没有这些依赖）
builder.Services.AddScoped<Platform.Kernel.Records.RecordServiceDependencies>();

var app = builder.Build();

// 客户端 IP 取自受信网关转发的 X-Forwarded-For（验证码按 IP 限流依赖它，ADR 0008 #19）
app.UseGatewayForwardedHeaders();
app.UsePlatformRequestLogging();
app.UseKernelWeb();
// 认证在租户上下文之前：租户只来自应用层校验过的令牌（方案 §3.2）
app.UseAuthentication();
// 运营令牌只能访问 /ops-api（PRD F-A08：运营账号无权访问租户业务数据）
app.UseOperatorBoundary();
app.UseTenantContext();
app.UseAuthorization();
// 幂等在租户上下文之后：幂等键按租户 + 用户隔离（ADR 0018）
app.UseKernelIdempotency();
app.MapHealthChecks("/health").ExemptFromTenantIsolation("健康检查不访问租户数据");
app.MapKernelOpenApi();
app.MapPlatformIdentity();
app.MapPlatformOperators();
app.MapTenantManagement();
app.MapKernelMetadata();
app.MapKernelPermissions();
app.MapKernelNumbering();
app.MapKernelNotifications();
app.MapKernelApproval();
app.MapKernelAttachments();
app.MapKernelAuditLog();
app.MapKernelJobs();
app.MapKernelPrinting();
app.MapKernelImport();
app.MapKernelTenantExport();
app.MapAppModules((group, module) => group.RequireModuleEnabled(module.Code));

await app.RunAsync();

public partial class Program;
