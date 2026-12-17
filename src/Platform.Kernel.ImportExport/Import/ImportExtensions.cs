using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Kernel.Jobs;
using Platform.Kernel.Modularity;
using Platform.Kernel.Web;

namespace Platform.Kernel.ImportExport.Import;

/// <summary>导入内核的装配（BE-303，ADR 0071）。</summary>
public static class ImportExtensions
{
    /// <summary>
    /// 注册导入：可导入对象目录、导入用例与后台导入任务处理器。
    /// 宿主在 <c>AddKernelMetadata</c>、<c>AddKernelPermissions</c>、<c>AddKernelAttachments</c>、<c>AddAppModules</c>、<c>AddKernelJobs</c> 之后调用一次。
    /// </summary>
    public static IServiceCollection AddKernelImport(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<ImportExportOptions>()
            .Bind(configuration.GetSection(ImportExportOptions.SectionName))
            .Validate(options => TimeZoneInfo.TryFindSystemTimeZoneById(options.TimeZone, out _), "ImportExport:TimeZone 不是有效的时区")
            .Validate(options => options.ImportMaxRows >= 1, "ImportExport:ImportMaxRows 至少为 1")
            .Validate(options => options.ImportMaxFileBytes >= 1024, "ImportExport:ImportMaxFileBytes 至少为 1024")
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(_ => LocaleResources.LoadEmbedded());
        services.TryAddSingleton(provider => new ImportCatalog(provider.GetRequiredService<AppModuleCatalog>()));
        services.TryAddScoped<ImportService>();
        services.AddJobHandler<ImportJobHandler>();
        return services;
    }

    /// <summary>映射导入接口：<c>/api/kernel/imports/…</c>。</summary>
    public static IEndpointRouteBuilder MapKernelImport(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGroup("/api/kernel").WithTags("kernel").MapImport();
        return endpoints;
    }
}
