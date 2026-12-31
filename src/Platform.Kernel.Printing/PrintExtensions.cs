using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Kernel.ConfigPackages;
using Platform.Kernel.Data;
using Platform.Kernel.Jobs;
using Platform.Kernel.Modularity;
using Platform.Kernel.Printing.Persistence;
using Platform.Kernel.Web;

namespace Platform.Kernel.Printing;

/// <summary>打印内核的装配（BE-302）。</summary>
public static class PrintExtensions
{
    /// <summary>
    /// 注册打印：模板上下文（<c>kernel</c> schema）、渲染器、用例与后台打印任务处理器。
    /// 宿主在 <c>AddKernelData</c>、<c>AddAppModules</c> 与 <c>AddKernelJobs</c> 之后调用一次。
    /// </summary>
    public static IServiceCollection AddKernelPrinting(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<PrintOptions>()
            .Bind(configuration.GetSection(PrintOptions.SectionName))
            .Validate(options => options.SyncMaxRecords >= 1, "Printing:SyncMaxRecords 至少为 1")
            .Validate(options => options.AsyncMaxRecords >= options.SyncMaxRecords, "Printing:AsyncMaxRecords 不能小于 SyncMaxRecords")
            .Validate(options => TimeZoneInfo.TryFindSystemTimeZoneById(options.TimeZone, out _), "Printing:TimeZone 不是有效的时区")
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(_ => LocaleResources.LoadEmbedded());
        services.AddTenantDbContext<PrintDbContext>(PrintDbContext.SchemaName);
        services.TryAddSingleton(provider => new PrintCatalog(provider.GetRequiredService<AppModuleCatalog>()));
        services.TryAddSingleton<PrintPdfRenderer>();
        services.TryAddSingleton<PrintPdfRendererV2>();
        services.TryAddSingleton<PrintImageFetcher>();
        services.TryAddScoped<IPrintSystemInfoProvider, NullPrintSystemInfoProvider>();
        services.TryAddScoped<PrintRenderPreparer>();
        services.TryAddScoped<PrintAccess>();
        services.TryAddScoped<PrintTemplateService>();
        services.TryAddScoped<IPrintTemplateProvisioning, PrintTemplateProvisioning>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IConfigPackageSection, PrintConfigSection>());
        services.TryAddScoped<PrintService>();
        services.AddJobHandler<PrintJobHandler>();
        return services;
    }

    /// <summary>映射打印接口：<c>/api/kernel/print/…</c>。</summary>
    public static IEndpointRouteBuilder MapKernelPrinting(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGroup("/api/kernel").WithTags("kernel").MapPrint();
        return endpoints;
    }
}
