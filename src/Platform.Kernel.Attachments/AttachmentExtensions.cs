using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Kernel.Attachments.Persistence;
using Platform.Kernel.Data;
using Platform.Kernel.Modularity;
using Platform.Kernel.Web;

namespace Platform.Kernel.Attachments;

/// <summary>附件的装配（BE-109）。</summary>
public static class AttachmentExtensions
{
    /// <summary>
    /// 注册附件上下文（<c>kernel</c> schema）、<see cref="IAttachmentService"/> 与对象存储（配置节 <c>Storage</c>）。
    /// 宿主在 <c>AddKernelData</c> 与 <c>AddAppModules</c> 之后调用一次；对象存储在第一次真正使用时才要求配置齐全。
    /// </summary>
    public static IServiceCollection AddKernelAttachments(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton(TimeProvider.System);
        services.Configure<StorageOptions>(configuration.GetSection(StorageOptions.SectionName));
        services.AddTenantDbContext<AttachmentDbContext>(AttachmentDbContext.SchemaName);
        services.TryAddSingleton(provider => new AttachmentCatalog(provider.GetRequiredService<AppModuleCatalog>()));
        services.TryAddSingleton<IObjectStorage, S3ObjectStorage>();
        services.TryAddScoped<AttachmentService>();
        services.TryAddScoped<IAttachmentService>(provider => provider.GetRequiredService<AttachmentService>());
        services.TryAddScoped<IAttachmentExportSource, AttachmentExportSource>();
        services.TryAddScoped<IAttachmentContentReader, AttachmentContentReader>();
        return services;
    }

    /// <summary>映射附件接口：<c>/api/kernel/attachments/…</c>。</summary>
    public static IEndpointRouteBuilder MapKernelAttachments(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var attachments = endpoints.MapGroup("/api/kernel/attachments").WithTags("kernel").RequireAuthorization();

        attachments.MapPost("/uploads", async (RequestUploadRequest request, AttachmentService service, CancellationToken cancellationToken) =>
                (await service.RequestUploadAsync(request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("RequestAttachmentUpload")
            .WithSummary("申请上传：校验类型与大小，返回预签名直传地址与附件 ID")
            .Produces<UploadTicketDto>();

        attachments.MapPost("/{id:guid}/complete", async (Guid id, AttachmentService service, CancellationToken cancellationToken) =>
                (await service.CompleteAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("CompleteAttachmentUpload")
            .WithSummary("确认上传完成：核对对象存储里的文件大小；通过后附件 ID 才能写进单据")
            .Produces<AttachmentDto>();

        attachments.MapGet("/{id:guid}", async (Guid id, AttachmentService service, CancellationToken cancellationToken) =>
                (await service.GetAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("GetAttachment")
            .WithSummary("附件元信息")
            .Produces<AttachmentDto>();

        attachments.MapGet("/{id:guid}/download-url", async (Guid id, bool? inline, AttachmentService service, CancellationToken cancellationToken) =>
                (await service.GetDownloadUrlAsync(id, inline == true, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("GetAttachmentDownloadUrl")
            .WithSummary("短时效下载地址（5 分钟）；inline=true 且是图片时可直接预览")
            .Produces<DownloadUrlDto>();

        attachments.MapDelete("/{id:guid}", async (Guid id, AttachmentService service, CancellationToken cancellationToken) =>
                (await service.DeleteAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("DeleteAttachment")
            .WithSummary("删除附件（申请人本人）")
            .Produces(StatusCodes.Status204NoContent);

        return endpoints;
    }
}
